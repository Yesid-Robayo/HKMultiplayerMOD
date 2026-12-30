using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HKMultiplayer.Game.Features;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Juntar las ramas de un mundo cuando el anfitrión y un invitado se reencuentran. Al entrar, el invitado dice qué mundos
/// tiene (en <see cref="Identify"/>); si uno es el que el anfitrión abre, este le dice qué guardados contiene el suyo
/// (<see cref="WorldClock"/>). Casi siempre lo del invitado es solo una copia más vieja: contesta que no trae nada y recibe
/// el mundo. Si jugó su copia sin el anfitrión, la manda, y antes de enviarle el mundo se junta lo que hizo cada uno
/// (<see cref="WorldMerge"/>): el progreso pasa a la partida en marcha, y de cada personaje se queda el más jugado. Si la
/// copia no llega a tiempo, se sigue sin ella: el invitado conserva la suya y se junta la próxima vez.
/// </summary>
internal sealed partial class WorldSync {
    /// <summary>
    /// El host pide a un invitado lo que tenga de un mundo (host → invitado): el identificador y qué guardados tiene ya.
    /// </summary>
    public const MessageType WorldRequest = (MessageType) 147;

    /// <summary>La copia de un invitado para el host (invitado → host); un solo byte es «no trae nada nuevo / no puedo».</summary>
    private const byte LargeGuestCopy = 6;

    /// <summary>Lo más que espera el host la copia del invitado antes de enviarle el mundo de todos modos.</summary>
    private const float MergeWaitSeconds = 20f;

    /// <summary>Cuánto del fotograma se gasta aplicando lo juntado a la partida en marcha.</summary>
    private const double ApplyBudgetMs = 2.0;

    /// <summary>Cuándo y con quién se juntó por última vez (para la orden de prueba <c>worldcopy status</c>).</summary>
    public static string LastMergeSummary { get; private set; } = "nunca";

    private enum MergeStage { Requested, Received, Processing, Saving, Applying }

    private sealed class MergeWait {
        public SessionPlayer Target;
        public string Key;
        public string Uid;
        public float Deadline;
        public MergeStage Stage;

        /// <summary>La copia recibida, hasta que se guarda la partida del host y se compara.</summary>
        public byte[] Data;
        public Task<MergeOutcome> Task;
        public Task<bool> SaveTask;
        public PlanApplier Applier;
    }

    private sealed class MergeOutcome {
        public MergePlan Plan;
        public Dictionary<string, long> GuestClock;
        public string Winner;

        /// <summary>Personajes que hay que guardar: resumen de la clave, la clave si el host la conoce, y el personaje.</summary>
        public readonly List<(string Hash, string RawKey, JObject Character)> Characters = new();

        /// <summary>Lo encontrado en la rama del invitado en un mundo de ItemChanger; null si no lo es.</summary>
        public (List<string> Items, List<string> Transitions)? Found;
    }

    /// <summary>Mundos que dijo tener cada invitado al identificarse (identificador y revisión).</summary>
    private readonly Dictionary<ushort, List<KeyValuePair<string, long>>> _guestWorlds = new();

    private readonly Dictionary<ushort, MergeWait> _merges = new();
    private readonly List<ushort> _mergeIds = new();

    /// <summary>
    /// Veces que el host puede preguntar por un mundo en una conexión: lo hace una vez cada vez que abre el suyo, y cada
    /// respuesta lee y comprime una partida entera.
    /// </summary>
    private const int MaxRequests = 8;

    private int _requests;

    private void MergeAttach() {
        _guestWorlds.Clear();
        _merges.Clear();
        _requests = 0;
        _requestTask = null;
        _session.On(WorldRequest, OnWorldRequest);
    }

    private void MergeDetach() {
        _session?.On(WorldRequest, null);
        _guestWorlds.Clear();
        _merges.Clear();
    }

    private void MergeLeft(ushort id) {
        _guestWorlds.Remove(id);
        _merges.Remove(id);
    }

    /// <summary>Mundos de este PC para decírselos al host al unirse (en el hilo del juego: lee solo las fichas, unos pocos KB).</summary>
    private static List<KeyValuePair<string, long>> LocalWorlds() {
        var list = new List<KeyValuePair<string, long>>();
        try {
            foreach (var world in WorldStore.List()) {
                if (WorldCopyPacket.IsHash(world.Uid) && list.Count < WorldMerge.MaxListedWorlds) {
                    list.Add(new KeyValuePair<string, long>(world.Uid, world.Revision));
                }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"No se pudo leer la lista de mundos para el host: {e.Message}");
        }

        return list;
    }

    /// <summary>
    /// Envía el mundo a un invitado que acaba de entrar. Si ese invitado tiene una copia del mismo mundo (otra rama), antes
    /// se la pide y la junta; si no, se envía directamente.
    /// </summary>
    private void SendOrMerge(SessionPlayer target, CoopWorldInfo world, string key) {
        if (!string.IsNullOrEmpty(world.Uid) && _guestWorlds.TryGetValue(target.Id, out var listed) &&
            listed.Any(w => w.Key == world.Uid)) {
            if (_merges.Count > 0) {
                // De uno en uno: dos invitados pueden traer la misma rama, y a la vez se sumaría dos veces
                _awaitingWorld.Add(target.Id);
                return;
            }

            var writer = _session.BeginTo(target, WorldRequest);
            writer.WriteString(world.Uid);
            // También lo que ya se juntó en la partida en marcha y aún no se ha guardado
            WorldClock.Write(writer, WorldClock.Union(world.Clock, world.MergedClock));
            _session.EndTo();
            _merges[target.Id] = new MergeWait {
                Target = target, Key = key, Uid = world.Uid, Deadline = UnityEngine.Time.unscaledTime + MergeWaitSeconds,
                Stage = MergeStage.Requested
            };
            Log.Info($"{target.Name} tiene una copia de este mundo: se le pregunta si trae algo jugado aparte");
            return;
        }

        SendWorld(target, world, key);
    }

    /// <summary>Cierra la espera de un invitado y le envía el mundo (con lo que se pudo juntar).</summary>
    private void FinishMerge(MergeWait wait) {
        _merges.Remove(wait.Target.Id);
        var world = CoopSaves.ActiveWorld;
        if (world == null || !CoopSaves.IsHostWorld || !HostPlaying()) {
            // El host dejó de estar listo (volvió al menú): como si acabara de llegar
            _awaitingWorld.Add(wait.Target.Id);
            return;
        }

        SendWorld(wait.Target, world, wait.Key);
        _worldSentAt = UnityEngine.Time.unscaledTime;
        _saveSoon = true;
    }

    // =====================================================================================================
    // Invitado: contestar a la petición
    // =====================================================================================================

    private Task<byte[]> _requestTask;

    private void OnWorldRequest(SessionPlayer from, PacketReader reader) {
        if (_session == null || _session.IsHost || from.Id != GameSession.HostPlayerId) {
            return;
        }

        var uid = reader.ReadString(64);
        if (!WorldCopyPacket.IsHash(uid)) {
            return;
        }

        // Este es el mundo del host: su personaje se guarda también en la copia local en cada guardado
        _hostWorldUid = uid;
        if (_requestTask != null || ++_requests > MaxRequests) {
            return;
        }

        var hostClock = WorldClock.Read(reader);
        if (hostClock == null) {
            Log.Warn("El host preguntó por un mundo con datos no válidos: se contesta que no trae nada");
        }

        // En otro hilo: leer los archivos del mundo, armar el mensaje y comprimirlo
        _requestTask = WorldStore.InBackground(() => {
            var local = WorldStore.List().FirstOrDefault(w => w.Uid == uid);
            if (local == null || local.IsNew || hostClock == null) {
                return null;
            }

            if (WorldClock.Includes(hostClock, local.Clock)) {
                Log.Info($"El mundo del host ya contiene todo lo de la copia de este PC ({local.Name}): no hay nada que juntar");
                return null;
            }

            Log.Info($"Este PC jugó {local.Name} por su lado: se manda su copia al host para juntarla");
            return WorldStore.BuildCopy(local, withBase: true)?.Pack();
        });
    }

    private void UpdateRequestAnswer() {
        var task = _requestTask;
        if (task == null || !task.IsCompleted) {
            return;
        }

        _requestTask = null;
        byte[] data = null;
        if (task.IsFaulted) {
            Log.Warn($"No se pudo armar la copia pedida por el host: {task.Exception?.GetBaseException().Message}");
        } else {
            data = task.Result;
        }

        if (_session == null || _session.IsHost) {
            return;
        }

        if (data == null || data.Length > WorldCopyPacket.MaxCompressedBytes) {
            // Un solo byte: «no la tengo» (el host sigue sin esperar)
            _session.SendLargeToHost(LargeGuestCopy, new byte[1]);
            return;
        }

        _session.SendLargeToHost(LargeGuestCopy, data);
        Log.Info($"Copia del mundo enviada al host ({data.Length / 1024} KB)");
    }

    // =====================================================================================================
    // Host: recibir la copia del invitado y juntarla
    // =====================================================================================================

    private void ReceiveGuestCopy(SessionPlayer from, byte[] data) {
        if (from == null || _session == null || !_session.IsHost || !_merges.TryGetValue(from.Id, out var wait) ||
            wait.Stage != MergeStage.Requested) {
            Log.Warn("Llegó una copia de un invitado que el host no pidió: se ignora");
            return;
        }

        var world = CoopSaves.ActiveWorld;
        if (data == null || data.Length < 16 || data.Length > WorldCopyPacket.MaxCompressedBytes || world == null ||
            !CoopSaves.IsHostWorld) {
            Log.Info($"{from.Name} no trae nada nuevo de este mundo");
            FinishMerge(wait);
            return;
        }

        wait.Data = data;
        wait.Stage = MergeStage.Received;
        wait.Deadline = UnityEngine.Time.unscaledTime + MergeWaitSeconds;
    }

    /// <summary>
    /// Guarda la partida del host y empieza a comparar. Se compara con lo guardado: sin este guardado, lo que el host hizo o
    /// juntó desde el último no contaba como suyo y se sumaba otra vez (en pausa o en un banco no hay guardado automático).
    /// </summary>
    private void StartProcessing(MergeWait wait, float now) {
        var world = CoopSaves.ActiveWorld;
        if (world == null || !CoopSaves.IsHostWorld) {
            FinishMerge(wait);
            return;
        }

        if (!CanSaveNow()) {
            // En un Panteón no se guarda hasta el final: no se hace esperar al invitado
            if (now > wait.Deadline || BossSequenceController.IsInSequence) {
                Log.Warn($"{wait.Target.Name}: ahora no se puede guardar el mundo: se le envía sin juntar su copia (se juntará la próxima vez)");
                FinishMerge(wait);
            }

            return;
        }

        // Lo que hay en el disco antes de guardar: si la copia ya lo contiene, de ahí salieron las dos ramas
        var worldId = world.Id;
        var savedClock = WorldClock.Copy(world.Clock);
        var saved = WorldStore.InBackground(() => WorldStore.LastWriteFailed(worldId) ? null : WorldStore.ReadWorldTextFor(worldId));
        var revision = world.Revision;
        Log.Info("Se guarda el mundo antes de juntar la copia del invitado");
        SaveWorldNow(now);
        if (world.Revision == revision) {
            Log.Warn($"{wait.Target.Name}: el mundo no se pudo guardar: se le envía sin juntar su copia");
            FinishMerge(wait);
            return;
        }

        var data = wait.Data;
        wait.Data = null;
        wait.Stage = MergeStage.Processing;
        wait.Deadline = now + MergeWaitSeconds;
        // Los datos de la ficha se copian aquí, en el hilo del juego: el otro hilo no toca el objeto del mundo
        var host = new CoopWorldInfo { Id = world.Id, Uid = wait.Uid, Clock = WorldClock.Union(world.Clock, world.MergedClock), BaseClock = world.BaseClock };
        var hostHash = WorldStore.OwnKeyHash();
        var rules = SharedProgress.MergeRulesFor(HostSettings.Current.SharedMap);
        var key = wait.Key;
        var name = wait.Target.Name;
        wait.Task = WorldStore.InBackground(() => MergeGuestCopy(data, host, saved.Result, savedClock, key, name, hostHash, rules));
    }

    /// <summary>
    /// En otro hilo: comprobar la copia y calcular qué trae de nuevo y qué personajes hay que guardar. No escribe nada: si
    /// tarda demasiado se sigue sin ella, y nada quedó a medias.
    /// </summary>
    private static MergeOutcome MergeGuestCopy(byte[] data, CoopWorldInfo host, string savedText,
        Dictionary<string, long> savedClock, string key, string guestName, string hostHash, MergeRules rules) {
        var packet = WorldCopyPacket.Unpack(data, MaxWorldChars, SanitizeCopyCharacter);
        if (packet.Uid != host.Uid) {
            throw new InvalidDataException("la copia es de otro mundo");
        }

        var mods = packet.ModsText == null ? null : ModWorldData.ParseReceived(packet.ModsText, ModData.IsAddon);

        var guest = JsonConvert.DeserializeObject<SaveGameData>(packet.WorldJson, WorldStore.NetworkSettings);
        if (guest?.playerData == null || guest.sceneData == null) {
            throw new InvalidDataException("la partida del invitado no se puede leer");
        }

        if (WorldStore.LastWriteFailed(host.Id)) {
            throw new IOException("el último guardado del host no llegó al disco");
        }

        var hostText = WorldStore.ReadWorldTextFor(host.Id) ?? throw new IOException("no se pudo leer el mundo del host");
        var own = JObject.Parse(hostText);
        var origin = OriginOf(host, savedText, savedClock, packet, out var exact);
        var plan = WorldMerge.Plan(own, JObject.Parse(packet.WorldJson), origin, rules, exact);
        var outcome = new MergeOutcome { Plan = plan, GuestClock = packet.Clock };
        if (mods != null) {
            outcome.Found = mods.Found();
        }


        // El personaje del invitado: dentro de su partida si era suyo, o guardado con el resumen de su clave
        var guestHash = WorldStore.KeyHash(key);
        JObject theirs;
        if (packet.OwnerKeyHash == guestHash) {
            theirs = CharacterData.Extract(guest.playerData, guest.sceneData);
            CharacterData.SetSavedName(theirs, guestName);
            CharacterData.SetFoundItems(theirs, mods?.OwnerItems);
        } else {
            packet.Players.TryGetValue(WorldCopyPacket.HashedName(guestHash), out theirs);
        }

        var known = WorldStore.LoadCharacter(host.Id, key);
        var best = WorldMerge.MostPlayed(known, theirs);
        if (best != null && best != known) {
            outcome.Characters.Add((guestHash, key, best));
            outcome.Winner = "el del invitado (más jugado)";
        } else {
            outcome.Winner = known != null ? "el del host (más jugado o igual)" : "ninguno";
        }

        // Personajes de terceros que solo la copia tiene. Uno que el host ya tiene no se cambia aunque el de la copia diga
        // más tiempo jugado: lo manda otro PC y podría pisar el personaje de un tercero con uno inventado. Nada se pierde,
        // porque cada jugador trae su propio personaje (el más jugado) cuando entra. El del host está en la partida en marcha
        var candidates = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var pair in packet.Players) {
            candidates[pair.Key.Substring(WorldCopyPacket.HashedPrefix.Length)] = pair.Value;
        }

        if (packet.OwnerKeyHash != null) {
            var ownerCharacter = CharacterData.Extract(guest.playerData, guest.sceneData);
            CharacterData.SetSavedName(ownerCharacter, packet.OwnerName);
            CharacterData.SetFoundItems(ownerCharacter, mods?.OwnerItems);
            candidates[packet.OwnerKeyHash] = WorldMerge.MostPlayed(
                candidates.TryGetValue(packet.OwnerKeyHash, out var listed) ? listed : null, ownerCharacter);
        }

        candidates.Remove(guestHash);
        candidates.Remove(hostHash);
        foreach (var pair in candidates) {
            if (WorldStore.LoadCharacterByHash(host.Id, pair.Key, out var rawKey) == null) {
                outcome.Characters.Add((pair.Key, rawKey, pair.Value));
            }
        }

        return outcome;
    }

    /// <summary>
    /// La partida de la que salieron las dos ramas: la que tenía guardada el host si la del invitado la contiene entera, o la
    /// que apartó uno de los dos al empezar su rama, siempre que el otro también la contenga. La más nueva de ellas, o null
    /// si no hay ninguna.
    /// </summary>
    /// <param name="exact">Si es justo donde se separaron (nada de lo de una rama estaba ya en la otra).</param>
    private static JObject OriginOf(CoopWorldInfo host, string savedText, Dictionary<string, long> savedClock,
        WorldCopyPacket packet, out bool exact) {
        string text = null;
        Dictionary<string, long> clock = null;
        if (savedText != null && savedClock != null && WorldClock.Includes(packet.Clock, savedClock)) {
            text = savedText;
            clock = savedClock;
        }

        if (packet.BaseJson != null && WorldClock.Includes(host.Clock, packet.BaseClock) &&
            (clock == null || WorldClock.Includes(packet.BaseClock, clock))) {
            text = packet.BaseJson;
            clock = packet.BaseClock;
        }

        if (host.BaseClock != null && WorldClock.Includes(packet.Clock, host.BaseClock) &&
            (clock == null || WorldClock.Includes(host.BaseClock, clock)) && WorldStore.ReadBase(host) is { } hostBase) {
            text = hostBase;
            clock = host.BaseClock;
        }

        exact = text != null && WorldClock.IsMeet(clock, host.Clock, packet.Clock);
        return text == null ? null : JObject.Parse(text);
    }

    private void UpdateMerges() {
        UpdateRequestAnswer();
        if (_merges.Count == 0 || _session == null || !_session.IsHost) {
            return;
        }

        var now = UnityEngine.Time.unscaledTime;
        _mergeIds.Clear();
        _mergeIds.AddRange(_merges.Keys);
        foreach (var id in _mergeIds) {
            if (!_merges.TryGetValue(id, out var wait)) {
                continue;
            }

            switch (wait.Stage) {
                case MergeStage.Received:
                    StartProcessing(wait, now);
                    break;
                case MergeStage.Requested:
                case MergeStage.Processing:
                    if (wait.Stage == MergeStage.Processing && wait.Task.IsCompleted) {
                        StartSaving(wait);
                    } else if (now > wait.Deadline) {
                        Log.Warn($"{wait.Target.Name}: la copia del mundo no llegó a tiempo ({MergeWaitSeconds:0} s): " +
                                 "se le envía el mundo sin juntarla");
                        FinishMerge(wait);
                    }

                    break;
                case MergeStage.Saving:
                    if (wait.SaveTask.IsCompleted) {
                        StartApplying(wait);
                    }

                    break;
                case MergeStage.Applying:
                    if (wait.Applier.Step(ApplyBudgetMs)) {
                        FinishApplying(wait);
                    }

                    break;
            }
        }
    }

    /// <summary>Con el plan hecho: en otro hilo, copia de seguridad del mundo y personajes que cambian.</summary>
    private void StartSaving(MergeWait wait) {
        var world = CoopSaves.ActiveWorld;
        if (wait.Task.IsFaulted || world == null || !CoopSaves.IsHostWorld) {
            Log.Warn($"La copia del mundo de {wait.Target.Name} no se pudo juntar ({wait.Task.Exception?.GetBaseException().Message}): se sigue sin ella");
            FinishMerge(wait);
            return;
        }

        var outcome = wait.Task.Result;
        var worldId = world.Id;
        Log.Info($"Copia del mundo de {wait.Target.Name}: {outcome.Plan.Count} cambios del mundo, " +
                 $"{outcome.Characters.Count} personaje(s); su personaje: {outcome.Winner}");
        wait.Stage = MergeStage.Saving;
        wait.SaveTask = WorldStore.InBackground(() => {
            if ((outcome.Plan.Count > 0 || outcome.Characters.Count > 0) &&
                WorldStore.Backup(worldId, BackupKind.BeforeCopy) == null) {
                throw new IOException("no se pudo hacer la copia de seguridad previa");
            }

            foreach (var (hash, rawKey, character) in outcome.Characters) {
                WorldStore.SaveCharacterByHash(worldId, hash, rawKey, character);
            }

            return true;
        });
    }

    /// <summary>Lo encontrado en la rama de un invitado que se está juntando (<see cref="ItemChangerSync.Merge"/>).</summary>
    public Action<List<string>, List<string>> FoundItems;

    private void StartApplying(MergeWait wait) {
        if (wait.SaveTask.IsFaulted) {
            Log.Warn($"La copia del mundo de {wait.Target.Name} no se pudo juntar ({wait.SaveTask.Exception?.GetBaseException().Message}): se sigue sin ella");
            FinishMerge(wait);
            return;
        }

        if (wait.Task.Result.Found is { } found) {
            FoundItems?.Invoke(found.Items, found.Transitions);
        }

        wait.Applier = new PlanApplier(wait.Task.Result.Plan);
        wait.Stage = MergeStage.Applying;
    }

    private void FinishApplying(MergeWait wait) {
        var world = CoopSaves.ActiveWorld;
        var outcome = wait.Task.Result;
        var plan = outcome.Plan;
        if (world != null && wait.Applier.Done) {
            // El siguiente guardado ya contiene las dos ramas: la copia que vuelve al invitado sustituye a la suya
            world.MergedClock = WorldClock.Union(world.MergedClock, outcome.GuestClock);
        }

        LastMergeSummary = $"{DateTime.Now:HH:mm:ss} con {wait.Target.Name}: {plan.Count} cambios, personaje {outcome.Winner}";
        Log.Info($"Mundo juntado con la copia de {wait.Target.Name} ({plan.Count} cambios aplicados en {wait.Applier.Frames} " +
                 $"fotogramas, el peor de {wait.Applier.WorstMs:0.0} ms). Lo que ya está cargado en la sala puede no verse hasta recargarla");
        if (plan.Count > 0 && HostSettings.Current.ShowNotices) {
            Notice.Show(Lang.F("{0} traía progreso de este mundo jugado sin ti: se juntó.",
                "{0} brought progress from this world played without you: it was merged.", wait.Target.Name), 8f);
        }

        FinishMerge(wait);
    }

    /// <summary>
    /// Aplica un <see cref="MergePlan"/> a la partida en marcha (<c>PlayerData.instance</c> y <c>SceneData.instance</c>), un
    /// poco en cada fotograma. Cada dato se comprueba contra el valor de ahora, que pudo avanzar mientras tanto.
    /// <see cref="SharedProgress"/> ve los cambios en su siguiente comparación y los envía a los demás. Lo que ya estaba
    /// cargado en la sala actual puede no verse hasta recargarla.
    /// <para>
    /// Los objetos de las salas se buscan por un índice propio: <c>SceneData.SaveMyState</c> recorre la lista entera (miles
    /// de objetos) por cada uno.
    /// </para>
    /// </summary>
    private sealed class PlanApplier {
        private readonly MergePlan _plan;
        private readonly SceneData _scenes = SceneData.instance;
        private readonly Dictionary<string, int> _bools = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _ints = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _rocks = new(StringComparer.Ordinal);
        private int _boolsRead;
        private int _intsRead;
        private int _rocksRead;
        private int _position;
        private static readonly Dictionary<string, FieldInfo> Fields = new(StringComparer.Ordinal);

        /// <summary>Se aplicó todo (false: la partida cambió a mitad, al volver al menú).</summary>
        public bool Done { get; private set; }

        public int Frames { get; private set; }
        public double WorstMs { get; private set; }

        public PlanApplier(MergePlan plan) {
            _plan = plan;
        }

        private static FieldInfo Field(string name) {
            if (!Fields.TryGetValue(name, out var field)) {
                field = typeof(PlayerData).GetField(name, BindingFlags.Public | BindingFlags.Instance);
                Fields[name] = field;
            }

            return field;
        }

        /// <summary>Aplica cambios hasta gastar el tiempo dado; true cuando no queda ninguno.</summary>
        public bool Step(double budgetMs) {
            var clock = Stopwatch.StartNew();
            Frames++;
            var finished = StepUntil(clock, budgetMs);
            WorstMs = Math.Max(WorstMs, clock.Elapsed.TotalMilliseconds);
            return finished;
        }

        private bool StepUntil(Stopwatch clock, double budgetMs) {
            var playerData = PlayerData.instance;
            if (playerData == null || _scenes == null || SceneData.instance != _scenes) {
                return true;
            }

            if (_plan.Count == 0) {
                Done = true;
                return true;
            }

            // Lo que la sala guarde mientras tanto se añade al final de las listas: se lee en el fotograma siguiente
            while (_boolsRead < _scenes.persistentBoolItems.Count) {
                var item = _scenes.persistentBoolItems[_boolsRead];
                Index(_bools, item.sceneName, item.id, _boolsRead++);
                if (clock.Elapsed.TotalMilliseconds > budgetMs) {
                    return false;
                }
            }

            while (_intsRead < _scenes.persistentIntItems.Count) {
                var item = _scenes.persistentIntItems[_intsRead];
                Index(_ints, item.sceneName, item.id, _intsRead++);
                if (clock.Elapsed.TotalMilliseconds > budgetMs) {
                    return false;
                }
            }

            while (_rocksRead < _scenes.geoRocks.Count) {
                var item = _scenes.geoRocks[_rocksRead];
                Index(_rocks, item.sceneName, item.id, _rocksRead++);
                if (clock.Elapsed.TotalMilliseconds > budgetMs) {
                    return false;
                }
            }

            while (_position < _plan.Count) {
                ApplyOne(_position++, playerData);
                if (clock.Elapsed.TotalMilliseconds > budgetMs) {
                    return false;
                }
            }

            if (_plan.JournalChanged) {
                playerData.CountJournalEntries();
            }

            Done = true;
            return true;
        }

        /// <summary>El primero gana, como cuando lo busca el juego.</summary>
        private static void Index(Dictionary<string, int> index, string scene, string id, int position) {
            if (scene == null || id == null) {
                return;
            }

            var key = WorldMerge.Key(scene, id);
            if (!index.ContainsKey(key)) {
                index[key] = position;
            }
        }

        private void ApplyOne(int index, PlayerData playerData) {
            if (index < _plan.Bools.Count) {
                var pair = _plan.Bools[index];
                var field = Field(pair.Key);
                if (field != null && field.FieldType == typeof(bool)) {
                    field.SetValue(playerData, pair.Value);
                }

                return;
            }

            index -= _plan.Bools.Count;
            if (index < _plan.Ints.Count) {
                var change = _plan.Ints[index];
                var field = Field(change.Name);
                if (field != null && field.FieldType == typeof(int)) {
                    field.SetValue(playerData, change.Resolve((int) field.GetValue(playerData)));
                }

                return;
            }

            index -= _plan.Ints.Count;
            if (index < _plan.ListAdds.Count) {
                var pair = _plan.ListAdds[index];
                if (Field(pair.Key)?.GetValue(playerData) is List<string> list && !list.Contains(pair.Value)) {
                    list.Add(pair.Value);
                }

                return;
            }

            index -= _plan.ListAdds.Count;
            if (index < _plan.SceneBools.Count) {
                var (scene, id) = (_plan.SceneBools[index].Key, _plan.SceneBools[index].Value);
                var items = _scenes.persistentBoolItems;
                if (_bools.TryGetValue(WorldMerge.Key(scene, id), out var at)) {
                    items[at].activated = true;
                    items[at].semiPersistent = false;
                } else {
                    at = items.Count;
                    items.Add(new PersistentBoolData { sceneName = scene, id = id, activated = true, semiPersistent = false });
                }

                SharedProgress.NoteMerged(items[at]);

                return;
            }

            index -= _plan.SceneBools.Count;
            if (index < _plan.SceneInts.Count) {
                var (scene, id, value) = _plan.SceneInts[index];
                var items = _scenes.persistentIntItems;
                if (_ints.TryGetValue(WorldMerge.Key(scene, id), out var at)) {
                    items[at].value = value;
                } else {
                    at = items.Count;
                    items.Add(new PersistentIntData { sceneName = scene, id = id, value = value, semiPersistent = false });
                }

                SharedProgress.NoteMerged(items[at]);

                return;
            }

            index -= _plan.SceneInts.Count;
            var rock = _plan.GeoRocks[index];
            var rocks = _scenes.geoRocks;
            if (_rocks.TryGetValue(WorldMerge.Key(rock.Scene, rock.Id), out var place)) {
                rocks[place].hitsLeft = Math.Min(rocks[place].hitsLeft, rock.Hits);
            } else {
                place = rocks.Count;
                rocks.Add(new GeoRockData { sceneName = rock.Scene, id = rock.Id, hitsLeft = rock.Hits });
            }

            SharedProgress.NoteMerged(rocks[place]);
        }
    }
}
