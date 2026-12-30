using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// El mundo coop entre el host y los demás:
/// <list type="bullet">
/// <item>Al unirse, cada jugador dice su clave de personaje; el host le envía el mundo (su partida, comprimida) con el
/// personaje de ese jugador dentro, o uno nuevo si es la primera vez, y el jugador lo carga.</item>
/// <item>Los demás no guardan nada en su PC: en los bancos, al salir, cada 30 segundos y cuando el host va a cerrar
/// envían su personaje al host, que lo
/// guarda en el mundo (<c>players/&lt;clave&gt;.json</c>).</item>
/// <item>El host guarda el mundo solo cada 2 minutos (y cuando alguien entra o sale) en un momento tranquilo.</item>
/// </list>
/// </summary>
internal sealed partial class WorldSync {
    /// <summary>Clave de personaje del jugador (cliente → host).</summary>
    public const MessageType Identify = (MessageType) 40;

    /// <summary>El host va a cerrar o a salir del mundo: cada uno envía ya su personaje (host → todos).</summary>
    public const MessageType SaveNow = (MessageType) 60;

    private const byte LargeWorld = 1;
    private const byte LargeCharacter = 2;

    /// <summary>Tamaño máximo aceptado de un personaje recibido (comprimido).</summary>
    private const int MaxCharacterBytes = 256 * 1024;

    private const float HostAutosaveSeconds = 120f;

    /// <summary>Si el host se cae sin avisar, esto es lo más que pierde un invitado.</summary>
    private const float GuestAutosaveSeconds = 30f;

    private GameSession _session;
    private readonly Dictionary<ushort, string> _keys = new();

    /// <summary>Jugadores cuyo personaje espera el host antes de cerrar.</summary>
    private readonly HashSet<ushort> _awaitingSave = new();

    /// <summary>
    /// Personajes recibidos que se leen y guardan en otro hilo (descomprimir, leer el JSON, compararlo con el guardado y
    /// escribirlo costaba ~22 ms en un frame cada 30 s por invitado). Se terminan en orden de llegada.
    /// </summary>
    private readonly List<CharacterJob> _characterJobs = new();

    private sealed class CharacterJob {
        public ushort FromId;
        public string Name;
        public string WorldId;
        public string Key;
        public Task<CharacterResult> Task;
    }

    private sealed class CharacterResult {
        public JObject Character;
        public CharacterSummary Incoming;
        public CharacterSummary Before;
        public List<string> Losses;
        /// <summary>Ya escrito en el otro hilo (sin pérdidas; con pérdidas se escribe tras la copia de rescate).</summary>
        public bool Saved;
    }
    private float _nextAutosave;
    private bool _saveSoon;

    private readonly List<ushort> _staleKeys = new();

    /// <summary>Estado para el menú de unirse.</summary>
    public string JoinStatus { get; private set; } = string.Empty;

    static WorldSync() {
        MessageRoutes.Register(Identify, Route.Server, reliable: true);
        MessageRoutes.Register(SaveNow, Route.Everyone, reliable: true);
        MessageRoutes.Register(WorldRequest, Route.Server, reliable: true);
    }

    public static string NewKey() {
        var bytes = new byte[16];
        using (var random = RandomNumberGenerator.Create()) {
            random.GetBytes(bytes);
        }

        var text = new StringBuilder(32);
        foreach (var b in bytes) {
            text.Append(b.ToString("x2"));
        }

        return text.ToString();
    }

    /// <summary>Solo 32 caracteres hexadecimales: se usa en nombres de archivo, nada más puede entrar.</summary>
    public static bool IsValidKey(string key) {
        if (key == null || key.Length != 32) {
            return false;
        }

        foreach (var c in key) {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) {
                return false;
            }
        }

        return true;
    }

    public void Attach(GameSession session) {
        _session = session;
        _keys.Clear();
        _awaitingSave.Clear();
        _awaitingWorld.Clear();
        _worldSends.Clear();
        session.On(Identify, OnIdentify);
        session.On(SaveNow, OnSaveNow);
        session.LargeMessage += OnLarge;
        session.Connected += OnConnected;
        session.PlayerLeft += OnPlayerLeft;
        CoopSaves.GuestSaving += OnGuestSaving;
        CopyAttach();
        MergeAttach();
        _nextAutosave = Time.unscaledTime + (session.IsHost ? HostAutosaveSeconds : GuestAutosaveSeconds);
        JoinStatus = string.Empty;
    }

    public void Detach() {
        if (_session != null) {
            _session.On(Identify, null);
            _session.On(SaveNow, null);
            _session.LargeMessage -= OnLarge;
            _session.Connected -= OnConnected;
            _session.PlayerLeft -= OnPlayerLeft;
        }

        CoopSaves.GuestSaving -= OnGuestSaving;
        CopyDetach();
        MergeDetach();
        FinishCharacterJobs(wait: true);
        _worldReceive = null;
        _session = null;
        _keys.Clear();
        _awaitingSave.Clear();
        _awaitingWorld.Clear();
        _worldSends.Clear();
    }

    /// <summary>Si hay invitados jugando el mundo de este host cuyo personaje habría que recoger antes de cerrar.</summary>
    public bool HasGuestsToSave => _session != null && _session.IsHost && CoopSaves.IsHostWorld && _keys.Count > 0;

    /// <summary>
    /// El host pide a todos su personaje y espera a tenerlos (como mucho <paramref name="timeout"/> segundos): así nadie
    /// pierde lo hecho desde su último guardado cuando el host cierra la partida o sale del mundo.
    /// </summary>
    public IEnumerator CollectGuests(float timeout) {
        if (!HasGuestsToSave) {
            yield break;
        }

        _awaitingSave.Clear();
        foreach (var id in _keys.Keys) {
            _awaitingSave.Add(id);
        }

        _session.Begin(SaveNow);
        _session.End();
        Log.Info($"Recogiendo el personaje de {_awaitingSave.Count} jugador(es) antes de cerrar");
        var end = Time.unscaledTime + timeout;
        while (_session != null && _awaitingSave.Count > 0 && Time.unscaledTime < end) {
            yield return null;
        }

        if (_awaitingSave.Count > 0) {
            Log.Warn($"{_awaitingSave.Count} personaje(s) no llegaron a tiempo; se queda su último guardado");
        }

        _awaitingSave.Clear();
    }

    /// <summary>El host va a cerrar: se envía el personaje tal como está ahora (también lo de la sala actual).</summary>
    private void OnSaveNow(SessionPlayer from, PacketReader reader) {
        var gm = GameManager.instance;
        // En un Panteón con los amuletos atados, `equippedCharms` está vacío hasta que acaba: guardado así, el invitado
        // perdía todos sus amuletos equipados (se queda el último personaje guardado)
        if (_session == null || _session.IsHost || CoopSaves.ActiveWorld == null || CoopSaves.IsHostWorld ||
            gm == null || gm.playerData == null || Knight.Instance == null || BossSequenceController.IsInSequence) {
            return;
        }

        gm.SaveLevelState();
        OnGuestSaving(gm.playerData);
    }

    // =====================================================================================================
    // Cliente
    // =====================================================================================================

    private void OnConnected() {
        var writer = _session.Begin(Identify);
        writer.WriteString(HKMultiplayerMod.Settings.PlayerKey);
        // Los mundos que este PC tiene (para juntar la copia si es el que abre el host)
        WorldMerge.WriteList(writer, LocalWorlds());
        _session.End();
        JoinStatus = Lang.T("Conectado. Recibiendo el mundo del host...", "Connected. Receiving the host's world...");
    }

    /// <summary>
    /// El mundo del host llegó pero no se pudo cargar: la conexión ya no sirve (el host solo lo envía una vez por
    /// conexión) y seguir conectado solo estorbaba (el invitado contaba como "en pie" desde el menú).
    /// </summary>
    public event Action<string> WorldRejected;

    private void ReceiveWorld(byte[] data) {
        if (!CoopSaves.CanStart) {
            Log.Warn("Llegó el mundo del host pero no estamos en el menú principal: se ignora");
            WorldRejected?.Invoke(Lang.T("El mundo llegó fuera del menú principal", "The world arrived outside the main menu"));
            return;
        }

        // Leerlo va en otro hilo: paraba el menú unos 60 ms, y más con un mundo avanzado. Si llega otro antes, vale el último
        JoinStatus = Lang.T("Entrando en el mundo...", "Entering the world...");
        var size = data.Length;
        _worldReceive = Task.Run(() => {
            var text = Decompress(data, MaxWorldChars);
            var world = JsonConvert.DeserializeObject<SaveGameData>(text, WorldStore.NetworkSettings);
            if (world?.playerData == null || world.sceneData == null) {
                throw new InvalidDataException("le falta la partida o las salas");
            }

            var own = JObject.Parse(JsonConvert.SerializeObject(world.playerData, WorldStore.NetworkSettings));
            // El mundo y lo de los mods van en el mismo texto; lo segundo pasa por su filtro antes de dárselo a nadie
            var extra = JObject.Parse(text);
            var mods = new ModData.Pending { Items = extra[FoundItemsKey] as JArray ?? new JArray() };
            string problem = null;
            if (extra[ModsKey] is JValue { Type: JTokenType.String } sent) {
                problem = ModData.Missing(extra[RequiredModsKey] as JObject);
                if (problem == null) {
                    mods.Shared = ModWorldData.ParseReceived((string) sent, ModData.IsAddon);
                    ModData.Prepare(mods.Shared);
                }
            }

            return (world, mods, problem, $"Mundo del host recibido ({size / 1024} KB). Tu personaje: {CharacterSummary.From(own).ToLog()}");
        });
    }

    /// <summary>El mundo del host que se está leyendo, y lo que se apunta en el registro al acabar.</summary>
    private Task<(SaveGameData World, ModData.Pending Mods, string Problem, string Summary)> _worldReceive;

    /// <summary>Dónde van, dentro del mundo enviado, los datos de otros mods.</summary>
    private const string ModsKey = "hkmpMods";

    private const string RequiredModsKey = "hkmpRequiredMods";
    private const string FoundItemsKey = "hkmpFoundItems";

    /// <summary>Entra en el mundo recibido cuando ya está leído.</summary>
    private void FinishWorldReceive() {
        if (_worldReceive is not { IsCompleted: true } done) {
            return;
        }

        _worldReceive = null;
        if (done.IsFaulted) {
            Log.Error($"El mundo recibido no es válido: {done.Exception?.GetBaseException().Message}");
            JoinStatus = Lang.T("El mundo recibido no es válido", "The received world is not valid");
            WorldRejected?.Invoke(JoinStatus);
            return;
        }

        if (!CoopSaves.CanStart) {
            Log.Warn("El mundo del host se leyó fuera del menú principal: se ignora");
            WorldRejected?.Invoke(Lang.T("El mundo llegó fuera del menú principal", "The world arrived outside the main menu"));
            return;
        }

        if (done.Result.Problem != null) {
            JoinStatus = done.Result.Problem;
            WorldRejected?.Invoke(done.Result.Problem);
            return;
        }

        Log.Info(done.Result.Summary);
        CoopSaves.StartGuest(done.Result.World, done.Result.Mods);
    }

    /// <summary>El juego del cliente guardó (banco, salir, automático): se envía el personaje al host.</summary>
    private void OnGuestSaving(PlayerData playerData) {
        if (_session == null || _session.IsHost || !_session.IsActive) {
            return;
        }

        // Volviendo al menú el juego vacía la partida: enviada así, el host guardaba un personaje en blanco
        if (Util.Compat.IsQuitting) {
            Log.Warn("Volviendo al menú: el personaje ya se envió y no se envía otra vez");
            return;
        }

        // En un Panteón los amuletos atados dejan `equippedCharms` vacío: guardarlo ahora le quitaría los amuletos
        if (BossSequenceController.IsInSequence) {
            Log.Info("Dentro de un Panteón: el personaje no se envía al host");
            return;
        }

        var character = CharacterData.Extract(playerData, SceneData.instance);
        CharacterData.SetFoundItems(character, ItemChangerSync.ReceivedItems());
        var json = character.ToString(Formatting.None);
        _session.SendLargeToHost(LargeCharacter, Compress(json));
        Log.Info("Personaje enviado al host");
        SaveCharacterLocally(character);
    }

    // =====================================================================================================
    // Host
    // =====================================================================================================

    private void OnIdentify(SessionPlayer from, PacketReader reader) {
        var key = reader.ReadString(64);
        // Lista de mundos del invitado (un cliente de antes no la manda: vacía)
        var worlds = WorldMerge.ReadList(reader);
        if (!IsValidKey(key)) {
            Log.Warn($"{from.Name} envió una clave de personaje no válida");
            return;
        }

        // Uno por conexión: cada Identify hacía que el host armara y enviara el mundo entero en el hilo principal
        if (_keys.ContainsKey(from.Id)) {
            Log.Warn($"{from.Name} volvió a identificarse: se ignora");
            return;
        }

        // La misma clave en otra conexión es el mismo jugador reconectándose antes de que se corte la vieja: gana la
        // nueva (lo que guarde la vieja ya no cuenta). Si no, las dos guardaban el mismo personaje y se pisaban
        _staleKeys.Clear();
        foreach (var pair in _keys) {
            if (pair.Value == key) {
                _staleKeys.Add(pair.Key);
            }
        }

        foreach (var stale in _staleKeys) {
            Log.Warn($"La clave de {from.Name} ya la usaba el jugador {stale}: se queda la conexión nueva");
            _keys.Remove(stale);
            _awaitingSave.Remove(stale);
        }

        _keys[from.Id] = key;
        _guestWorlds[from.Id] = worlds;
        var world = CoopSaves.ActiveWorld;
        // Se le envía en el próximo frame en que el host esté jugando (ver SendAwaitingWorlds). Armado durante la carga, el
        // mundo salía con los datos a medio leer
        _awaitingWorld.Add(from.Id);
        if (world == null || !CoopSaves.IsHostWorld || !HostPlaying()) {
            Log.Info(world == null
                ? $"{from.Name} espera en la sala: recibirá el mundo cuando empiece la partida"
                : $"{from.Name} recibirá el mundo cuando termine de cargar");
        }
    }

    /// <summary>Invitados identificados que esperan el mundo (en la sala de espera o mientras el host lo carga).</summary>
    private readonly HashSet<ushort> _awaitingWorld = new();

    /// <summary>
    /// Si el host ya está en su mundo: con caballero y fuera de las transiciones de sala (con la pausa abierta o en una
    /// cinemática también vale: quien entra después no espera a que el host la cierre).
    /// </summary>
    private static bool HostPlaying() {
        var gm = GameManager.instance;
        return gm != null && Knight.Instance != null && !gm.IsInSceneTransition &&
               gm.gameState is GlobalEnums.GameState.PLAYING or GlobalEnums.GameState.PAUSED or GlobalEnums.GameState.CUTSCENE;
    }

    /// <summary>El host ya juega su mundo: los que esperaban en la sala (o llegaron durante la carga) lo reciben ahora.</summary>
    private void SendAwaitingWorlds() {
        if (_awaitingWorld.Count == 0 || _merges.Count > 0 || _session == null || !_session.IsHost) {
            return;
        }

        var world = CoopSaves.ActiveWorld;
        if (world == null || !CoopSaves.IsHostWorld || !HostPlaying()) {
            return;
        }

        // Uno por frame: copiar la partida para cada uno se nota si llegan varios a la vez
        ushort id = 0;
        foreach (var waiting in _awaitingWorld) {
            id = waiting;
            break;
        }

        _awaitingWorld.Remove(id);
        if (!_session.TryGetPlayer(id, out var target) || !_keys.TryGetValue(id, out var key)) {
            return;
        }

        SendOrMerge(target, world, key);
        _worldSentAt = Time.unscaledTime;
        _saveSoon = true;
    }

    /// <summary>Cuándo se copió la partida para alguien que entra: el guardado espera un poco, para no hacer las dos cosas a la vez.</summary>
    private float _worldSentAt = -1f;

    private const float SaveAfterSendSeconds = 0.25f;

    private void SendWorld(SessionPlayer target, CoopWorldInfo world, string key) {
        var gm = GameManager.instance;
        // Lo que hay en la sala actual pasa a los datos de las salas antes de copiarlos
        var step = FrameCost.Now;
        gm.SaveLevelState();
        step = FrameCost.Step("estado de la sala", step);
        var character = WorldStore.LoadCharacter(world.Id, key);
        var sharedMap = Features.HostSettings.Current.SharedMap;
        if (sharedMap && character != null) {
            // Lo que exploró con el mapa de cada uno pasa al del mundo (y de ahí a todos)
            var added = CharacterData.MergeMapInto(gm.playerData, character);
            if (added > 0) {
                Log.Info($"{added} salas del mapa de {target.Name} añadidas al mapa compartido");
            }
        }

        // Rescates y personajes que ya se fueron para él cuando eran de cada uno (hasta la 0.48.0) pasan al mundo
        var progress = CharacterData.MergeWorldProgressInto(gm.playerData, character);
        if (progress > 0) {
            Log.Info($"{progress} avances de personajes de {target.Name} pasados al mundo");
        }

        // Aquí solo se copia la partida; pasarla a texto, ponerle el personaje y comprimirla, en otro hilo: con un mundo avanzado
        // paraba el juego del host cada vez que entraba alguien. Lo que cambie mientras tanto le llega como a cualquiera que
        // aún está cargando (ver SharedProgress)
        step = FrameCost.Step("personaje del invitado", step);
        var snapshot = SaveSnapshot.Take(gm.playerData, gm.sceneData);
        // Lo que da el modo Buscador de Dioses pasa por los ganchos de otros mods, y esos solo valen en el hilo del juego
        var freshHere = gm.playerData.bossRushMode ? CharacterData.CreateNew(gm.playerData) : null;
        step = FrameCost.Step("copiar la partida", step);
        var mods = ModData.ForGuest();
        var required = ModData.RequiredMods();
        FrameCost.Step("datos de otros mods", step);
        _worldSends.Add(new WorldSend {
            Target = target, World = world, IsNew = character == null,
            Task = Task.Run(() => {
                var json = JObject.Parse(WorldStore.ToText(snapshot));
                var fresh = freshHere ?? CharacterData.CreateNew(snapshot.playerData);
                CharacterData.ApplyToWorld(json, character ?? fresh, fresh, sharedMap);
                if (mods != null) {
                    json[ModsKey] = mods();
                    json[RequiredModsKey] = required;
                    json[FoundItemsKey] = CharacterData.FoundItems(character) ?? new JArray();
                }

                return (Compress(json.ToString(Formatting.None)), CharacterSummary.From(character ?? fresh));
            })
        });
    }

    /// <summary>Un mundo que se está armando para un invitado.</summary>
    private sealed class WorldSend {
        public SessionPlayer Target;
        public CoopWorldInfo World;
        public bool IsNew;
        public Task<(byte[] Data, CharacterSummary Character)> Task;
    }

    private readonly List<WorldSend> _worldSends = new();

    /// <summary>Envía los mundos ya armados a quien siga conectado.</summary>
    private void FinishWorldSends() {
        for (var i = 0; i < _worldSends.Count; i++) {
            var send = _worldSends[i];
            if (!send.Task.IsCompleted) {
                continue;
            }

            _worldSends.RemoveAt(i--);
            if (_session == null || !_session.TryGetPlayer(send.Target.Id, out var target) || target != send.Target) {
                continue;
            }

            if (send.Task.IsFaulted) {
                Log.Error($"No se pudo armar el mundo para {target.Name}: {send.Task.Exception?.GetBaseException()}");
                continue;
            }

            if (CoopSaves.ActiveWorld != send.World) {
                // El host dejó ese mundo mientras se armaba: como si acabara de llegar
                _awaitingWorld.Add(target.Id);
                continue;
            }

            var (data, summary) = send.Task.Result;
            _session.SendLargeTo(target, LargeWorld, data);
            Log.Info($"Mundo enviado a {target.Name} ({data.Length / 1024} KB, personaje " +
                     $"{(send.IsNew ? "nuevo" : "guardado")}: {summary.ToLog()})");
            if (send.IsNew) {
                WarnNewCharacter(target, send.World);
            }

            CopyTargetReady(target);
        }
    }

    /// <summary>
    /// Alguien entra como personaje nuevo en un mundo que ya tiene personajes: suele ser un jugador de antes con otra
    /// clave (otro PC, el juego reinstalado o la carpeta de datos borrada), que empieza de cero sin saberlo (issue #33).
    /// Se avisa al host en pantalla y en el registro; su personaje anterior sigue guardado en el mundo.
    /// </summary>
    private static void WarnNewCharacter(SessionPlayer target, CoopWorldInfo world) {
        // El recién creado aún no está guardado: los que hay son de otros jugadores (o de él con otra clave)
        var saved = WorldStore.CharacterCount(world.Id);
        if (saved == 0) {
            return;
        }

        Log.Warn($"{target.Name} entra como personaje nuevo en un mundo con {saved} personaje(s) guardado(s): si ya jugaba " +
                 "aquí con otra clave (otro PC o el juego reinstalado), el anterior sigue en la carpeta players del mundo");
        Notice.Show(Lang.F("{0} entra como personaje nuevo. Si ya había jugado en este mundo desde otro PC o con el juego reinstalado, su personaje anterior sigue guardado.",
            "{0} joins as a new character. If they already played in this world from another PC or after reinstalling the game, their old character is still saved.",
            target.Name), 10f);
    }

    private void ReceiveCharacter(SessionPlayer from, byte[] data) {
        var world = CoopSaves.ActiveWorld;
        if (from == null || world == null || !CoopSaves.IsHostWorld || !_keys.TryGetValue(from.Id, out var key)) {
            return;
        }

        if (data.Length > MaxCharacterBytes) {
            Log.Warn($"Personaje de {from.Name} demasiado grande: se ignora");
            return;
        }

        var name = from.Name;
        var worldId = world.Id;
        _characterJobs.Add(new CharacterJob {
            FromId = from.Id,
            Name = name,
            WorldId = worldId,
            Key = key,
            Task = Task.Run(() => ReadCharacter(data, name, worldId, key))
        });
    }

    /// <summary>En otro hilo: solo datos y archivos, nada del juego.</summary>
    private static CharacterResult ReadCharacter(byte[] data, string name, string worldId, string key) {
        // Solo se guardan los campos de personaje conocidos y válidos
        var character = CharacterData.Sanitize(JObject.Parse(Decompress(data, MaxCharacterChars)));
        CharacterData.SetSavedName(character, name);
        var result = new CharacterResult { Character = character, Incoming = CharacterSummary.From(character) };
        var saved = WorldStore.LoadCharacter(worldId, key);
        if (saved != null) {
            result.Before = CharacterSummary.From(saved);
            result.Losses = CharacterSummary.Losses(result.Before, result.Incoming);
        }

        if (result.Losses == null || result.Losses.Count == 0) {
            WorldStore.SaveCharacter(worldId, key, character);
            result.Saved = true;
        }

        return result;
    }

    /// <summary>Termina en el hilo del juego los personajes ya leídos, en orden de llegada.</summary>
    private void FinishCharacterJobs(bool wait) {
        while (_characterJobs.Count > 0) {
            var job = _characterJobs[0];
            if (!job.Task.IsCompleted) {
                if (!wait) {
                    return;
                }

                // Al cerrar la sesión: no se pierde el último personaje que llegó
                try {
                    job.Task.Wait(TimeSpan.FromSeconds(5));
                } catch (AggregateException) {
                    // Se registra abajo
                }
            }

            _characterJobs.RemoveAt(0);
            FinishCharacter(job);
        }
    }

    /// <summary>
    /// Si el personaje que llega tiene menos de lo que no se pierde jugando (máscaras, vasijas, habilidades, amuletos,
    /// tiempo) que el guardado, antes de pisarlo se hace una copia de rescate del mundo con el anterior, y se avisa al
    /// host: desde «Copias» del menú se puede devolver. El nuevo se guarda igual: si de verdad jugó así, no se pierde lo
    /// que haga desde ahora.
    /// </summary>
    private void FinishCharacter(CharacterJob job) {
        if (!job.Task.IsCompleted) {
            Log.Warn($"El personaje de {job.Name} tardó demasiado en guardarse; se queda su último guardado");
            return;
        }

        if (job.Task.IsFaulted) {
            var e = job.Task.Exception?.GetBaseException();
            if (e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException) {
                Log.Warn($"No se pudo guardar el personaje de {job.Name}: {e.Message}");
            } else {
                Log.Error($"Error al guardar el personaje de {job.Name}: {e}");
            }

            return;
        }

        var result = job.Task.Result;
        try {
            if (!result.Saved) {
                // Con menos de lo que no se pierde jugando: antes de pisarlo, copia de rescate y aviso (en el hilo del
                // juego, que es quien guarda el mundo)
                var backup = WorldStore.Backup(job.WorldId, BackupKind.Rescue);
                Log.Warn($"El personaje de {job.Name} llegó con menos progreso que el guardado ({string.Join(", ", result.Losses)}). " +
                         $"Antes: {result.Before.ToLog()}. Ahora: {result.Incoming.ToLog()}. El anterior queda en la copia {backup ?? "(no se pudo hacer)"}");
                Notice.Show(Lang.F("{0} llegó con menos progreso del que tenía. Su personaje anterior queda guardado: en el menú, «Copias» del mundo.",
                    "{0} arrived with less progress than before. Their previous character is kept: in the menu, the world's \"Backups\".",
                    job.Name), 10f);
                WorldStore.SaveCharacter(job.WorldId, job.Key, result.Character);
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"No se pudo guardar el personaje de {job.Name}: {e.Message}");
            return;
        }

        _awaitingSave.Remove(job.FromId);
        Log.Info($"Personaje de {job.Name} guardado en el mundo ({result.Incoming.ToLog()})");
        // El mundo se guarda pronto si hace rato que no: los personajes se guardan cada 30 s y el mundo cada 2 min, y
        // si el host se cerraba de golpe, los invitados conservaban objetos cuyos datos del mundo volvían atrás
        if (CoopSaves.ActiveWorld?.Id == job.WorldId && Time.unscaledTime - _lastWorldSave > CharacterWorldGap) {
            _saveSoon = true;
        }
    }

    private void OnPlayerLeft(SessionPlayer player) {
        _keys.Remove(player.Id);
        _awaitingSave.Remove(player.Id);
        _awaitingWorld.Remove(player.Id);
        CopyTargetLeft(player.Id);
        MergeLeft(player.Id);
        if (_session != null && _session.IsHost) {
            _saveSoon = true;
        }
    }

    // =====================================================================================================
    // Común
    // =====================================================================================================

    private void OnLarge(SessionPlayer from, byte kind, byte[] data) {
        if (_session == null) {
            return;
        }

        if (!_session.IsHost && kind == LargeWorld) {
            ReceiveWorld(data);
        } else if (_session.IsHost && kind == LargeCharacter) {
            ReceiveCharacter(from, data);
        } else if (_session.IsHost && kind == LargeGuestCopy) {
            ReceiveGuestCopy(from, data);
        } else if (kind == LargeWorldCopy) {
            ReceiveWorldCopy(from, data);
        }
    }

    /// <summary>Guardado automático en un momento tranquilo (jugando y sin cambiar de sala).</summary>
    public void Update() {
        FinishWorldReceive();
        FinishCharacterJobs(wait: false);
        SendAwaitingWorlds();
        UpdateMerges();
        FinishWorldSends();
        UpdateCopies();
        // Un guardado pedido (llegó un personaje, se juntó una copia) no espera a que el host cierre la pausa o se levante
        if (_session == null || CoopSaves.ActiveWorld == null || !(_saveSoon && _session.IsHost ? CanSaveNow() : IsQuietMoment())) {
            return;
        }

        var now = Time.unscaledTime;
        if (now < _nextAutosave && !_saveSoon || now - _worldSentAt < SaveAfterSendSeconds) {
            return;
        }

        if (_session.IsHost || _session.IsActive) {
            Log.Info("Guardado automático");
        }

        SaveWorldNow(now);
    }

    private void SaveWorldNow(float now) {
        _saveSoon = false;
        _lastWorldSave = now;
        _nextAutosave = now + (_session.IsHost ? HostAutosaveSeconds : GuestAutosaveSeconds);
        if (_session.IsHost || _session.IsActive) {
            var step = FrameCost.Now;
            GameManager.instance.SaveGame();
            FrameCost.Step("guardar la partida", step);
        }
    }

    private float _lastWorldSave;

    /// <summary>Lo que puede ir el mundo por detrás de un personaje recibido.</summary>
    private const float CharacterWorldGap = 30f;

    /// <summary>
    /// Si la partida del host se puede guardar ahora: como <see cref="IsQuietMoment"/>, y también con la pausa abierta o
    /// sentado en un banco. En una escena, muerto, cambiando de sala o en un Panteón, no.
    /// </summary>
    private static bool CanSaveNow() {
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        return gm != null && hero != null && !gm.IsInSceneTransition && !hero.cState.dead &&
               !BossSequenceController.IsInSequence &&
               (gm.gameState == GlobalEnums.GameState.PAUSED || gm.gameState == GlobalEnums.GameState.PLAYING &&
                   (hero.acceptingInput || PlayerData.instance.atBench));
    }

    private static bool IsQuietMoment() {
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        return gm != null && hero != null && gm.gameState == GlobalEnums.GameState.PLAYING &&
               !gm.IsInSceneTransition && hero.acceptingInput && !hero.cState.dead && !BossSequenceController.IsInSequence;
    }

    internal static byte[] Compress(string text) {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress)) {
            gzip.Write(bytes, 0, bytes.Length);
        }

        return output.ToArray();
    }

    /// <summary>Límites al descomprimir: unos pocos KB comprimidos no pueden convertirse en gigas.</summary>
    private const int MaxWorldChars = 64 * 1024 * 1024;

    private const int MaxCharacterChars = 1024 * 1024;

    private static string Decompress(byte[] data, int maxChars) {
        using var input = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var reader = new StreamReader(input, Encoding.UTF8);
        var text = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0) {
            if (text.Length + read > maxChars) {
                throw new InvalidDataException("Datos demasiado grandes al descomprimir");
            }

            text.Append(buffer, 0, read);
        }

        return text.ToString();
    }
}
