using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HKMultiplayer.Game.Features;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// La copia del mundo para los invitados: mientras juegan, el anfitrión envía a cada uno su mundo (partida y personajes, con
/// el resumen de cada clave en lugar de la clave) por la cola de baja prioridad, y cada invitado la guarda como un mundo
/// más de su lista, para hostearlo si el anfitrión no está (ver <see cref="WorldCopyPacket"/> y
/// <see cref="WorldOwnership"/>). Armar, comprimir, descomprimir, comprobar y escribir van en otro hilo.
/// </summary>
internal sealed partial class WorldSync {
    /// <summary>Tipo de la transferencia grande con la copia (host → invitado); 1, 2 y 3 son el mundo, el personaje y las skins.</summary>
    private const byte LargeWorldCopy = 4;

    /// <summary>Como mucho una copia cada tanto a cada invitado, y solo si el mundo se guardó desde la anterior.</summary>
    private const float CopyIntervalSeconds = 120f;

    /// <summary>Tras recibir el mundo, el invitado espera esto antes de la primera copia: ya tiene bastante con entrar.</summary>
    private const float CopyFirstDelaySeconds = 10f;

    /// <summary>Cada cuánto se mira si algún invitado toca recibir la copia (barato: unos pocos números).</summary>
    private const float CopyCheckSeconds = 5f;

    // =====================================================================================================
    // Host: enviar
    // =====================================================================================================

    private sealed class CopyTarget {
        /// <summary>Revisión del mundo que se le envió la última vez (-1: ninguna).</summary>
        public long SentRevision = -1;

        public float LastSent;
    }

    /// <summary>Invitados que ya recibieron el mundo y están jugando.</summary>
    private readonly Dictionary<ushort, CopyTarget> _copyTargets = new();

    private sealed class CopyJob {
        public long Revision;
        public List<ushort> Targets;
        public Task<byte[]> Task;
    }

    private CopyJob _copyJob;
    private float _nextCopyCheck;

    /// <summary>Ya se avisó en el registro de que la copia no cabe en un mensaje (una vez por sesión).</summary>
    private bool _copyTooBigReported;

    private void CopyAttach() {
        _copyTargets.Clear();
        _copyJob = null;
        _nextCopyCheck = 0f;
        _copyTooBigReported = false;
        _copyReceive = null;
        _copyPending = null;
        _copyNoRoomNoticed = false;
        _copyFirstNoticed = false;
        _copyBackedUp.Clear();
        _hostWorldUid = null;
        _localCharacterTask = null;
        _localCharacterPending = null;
        CoopSaves.Saved += OnWorldSavedForCopy;
    }

    private void CopyDetach() {
        CoopSaves.Saved -= OnWorldSavedForCopy;
        _copyTargets.Clear();
        _copyJob = null;
        _copyPending = null;
        // El último personaje, si esperaba a que se escribiera el anterior: si no, se perdía al salir
        if (_localCharacterPending != null) {
            StartLocalCharacter(_localCharacterPending);
            _localCharacterPending = null;
        }
    }

    /// <summary>El host guardó el mundo: si algún invitado tiene una copia vieja, se revisa en el siguiente fotograma.</summary>
    private void OnWorldSavedForCopy(CoopWorldInfo world) => _nextCopyCheck = 0f;

    /// <summary>El invitado recibió el mundo: desde ahora le toca la copia.</summary>
    private void CopyTargetReady(SessionPlayer target) {
        _copyTargets[target.Id] = new CopyTarget { LastSent = UnityEngine.Time.unscaledTime - CopyIntervalSeconds + CopyFirstDelaySeconds };
        _nextCopyCheck = 0f;
    }

    private void CopyTargetLeft(ushort id) => _copyTargets.Remove(id);

    private void UpdateCopies() {
        FinishLocalCharacter();
        FinishCopyJob();
        FinishCopyReceive();
        if (_session == null || !_session.IsHost || _copyJob != null) {
            return;
        }

        var now = UnityEngine.Time.unscaledTime;
        if (now < _nextCopyCheck) {
            return;
        }

        _nextCopyCheck = now + CopyCheckSeconds;
        var world = CoopSaves.ActiveWorld;
        if (_copyTargets.Count == 0 || world == null || !CoopSaves.IsHostWorld || world.Lost || world.IsNew ||
            string.IsNullOrEmpty(world.Uid) || !HostSettings.Current.ShareWorldCopy) {
            return;
        }

        List<ushort> due = null;
        foreach (var pair in _copyTargets) {
            if (pair.Value.SentRevision != world.Revision && now - pair.Value.LastSent >= CopyIntervalSeconds) {
                (due ??= new List<ushort>()).Add(pair.Key);
            }
        }

        if (due == null) {
            return;
        }

        // Los datos de la ficha se copian aquí, en el hilo del juego: el otro hilo no toca el objeto del mundo
        var snapshot = new CoopWorldInfo {
            Id = world.Id, Name = world.Name, PlayTime = world.PlayTime, Area = world.Area, LastSaved = world.LastSaved,
            Mode = world.Mode, Uid = world.Uid, Revision = world.Revision, Clock = world.Clock, OwnerKeyHash = world.OwnerKeyHash,
            OwnerName = world.OwnerName
        };
        _copyJob = new CopyJob { Revision = world.Revision, Targets = due, Task = WorldStore.InBackground(() => BuildCopyData(snapshot)) };
    }

    /// <summary>En otro hilo: leer los archivos del mundo, armar el mensaje y comprimirlo.</summary>
    private static byte[] BuildCopyData(CoopWorldInfo snapshot) {
        var packet = WorldStore.BuildCopy(snapshot);
        return packet?.Pack();
    }

    private void FinishCopyJob() {
        var job = _copyJob;
        if (job == null || !job.Task.IsCompleted) {
            return;
        }

        _copyJob = null;
        var now = UnityEngine.Time.unscaledTime;
        byte[] data = null;
        if (job.Task.IsFaulted) {
            var e = job.Task.Exception?.GetBaseException();
            Log.Warn($"Copia del mundo: no se pudo armar ({e?.Message})");
        } else {
            data = job.Task.Result;
            if (data == null) {
                Log.Warn("Copia del mundo: no se pudo leer la partida guardada del mundo");
            } else if (data.Length > WorldCopyPacket.MaxCompressedBytes) {
                if (!_copyTooBigReported) {
                    _copyTooBigReported = true;
                    Log.Warn($"Copia del mundo: pesa {data.Length / 1024} KB y no cabe en el máximo de {WorldCopyPacket.MaxCompressedBytes / 1024} KB; no se envía");
                }

                data = null;
            }
        }

        foreach (var id in job.Targets) {
            if (!_copyTargets.TryGetValue(id, out var state) || !_session.TryGetPlayer(id, out var player)) {
                continue;
            }

            // Falle o no, hasta dentro de 2 minutos no se vuelve a intentar con él
            state.LastSent = now;
            if (data == null) {
                continue;
            }

            try {
                _session.SendLargeTo(player, LargeWorldCopy, data, lowPriority: true);
                state.SentRevision = job.Revision;
                Log.Info($"Copia del mundo enviada a {player.Name} (revisión {job.Revision}, {data.Length / 1024} KB)");
            } catch (ArgumentException e) {
                Log.Warn($"Copia del mundo: no se pudo enviar a {player.Name}: {e.Message}");
            }
        }
    }

    /// <summary>Para las órdenes de prueba: se envía ya la copia a todos los invitados, sin esperar los 2 minutos.</summary>
    internal void ForceCopyNow() {
        foreach (var target in _copyTargets.Values) {
            target.SentRevision = -1;
            target.LastSent = float.NegativeInfinity;
        }

        _nextCopyCheck = 0f;
    }

    // =====================================================================================================
    // Invitado: recibir y guardar
    // =====================================================================================================

    private enum CopyOutcome {
        /// <summary>Lo de este PC ya contiene todo lo que llegó: no se hace nada.</summary>
        UpToDate,

        /// <summary>Era un mundo nuevo: se guardó.</summary>
        Created,

        /// <summary>Sustituyó a la de este PC, que era solo más vieja.</summary>
        Updated,

        /// <summary>
        /// Este PC jugó el mundo por su lado y el anfitrión aún no lo ha juntado: no se toca, para no perderlo. Se junta en
        /// el PC del anfitrión la próxima vez que se entre.
        /// </summary>
        Diverged,

        /// <summary>No hay sitio para un mundo más.</summary>
        NoRoom,

        /// <summary>El mundo recibido es el que este PC tiene abierto: no se toca.</summary>
        Open,

        /// <summary>No se pudo guardar (el motivo ya está en el registro).</summary>
        Failed
    }

    private sealed class CopyResult {
        public CopyOutcome Outcome;
        public string Name;
        public long Revision;
        public long LocalRevision;
        public string HostName;
        public string Uid;
        public string WorldId;
    }

    private Task<CopyResult> _copyReceive;

    /// <summary>La última copia que llegó mientras se guardaba otra: se atiende después (la más nueva sustituye a la anterior).</summary>
    private byte[] _copyPending;

    private bool _copyNoRoomNoticed;
    private bool _copyFirstNoticed;

    /// <summary>Mundos que ya tienen su copia de seguridad de esta conexión: una por minuto echaba a las de otros días.</summary>
    private readonly HashSet<string> _copyBackedUp = new(StringComparer.Ordinal);

    private void ReceiveWorldCopy(SessionPlayer from, byte[] data) {
        // Solo la manda el host, y solo la guarda quien juega el mundo de otro
        if (_session == null || _session.IsHost || from != null && from.Id != GameSession.HostPlayerId) {
            return;
        }

        if (CoopSaves.ActiveWorld != null && CoopSaves.IsHostWorld) {
            Log.Warn("Copia del mundo recibida con un mundo propio abierto: se ignora");
            return;
        }

        if (data == null || data.Length == 0 || data.Length > WorldCopyPacket.MaxCompressedBytes) {
            Log.Warn("Copia del mundo recibida con un tamaño no válido: se ignora");
            return;
        }

        if (_copyReceive != null && !_copyReceive.IsCompleted) {
            _copyPending = data;
            return;
        }

        StartCopyReceive(data);
    }

    private void StartCopyReceive(byte[] data) {
        var hostName = _session.TryGetPlayer(GameSession.HostPlayerId, out var host) ? host.Name : string.Empty;
        var fallback = Lang.T("Mundo coop", "Coop world");
        // El mundo que este PC tenga abierto (el invitado no tiene ninguno propio): nunca se toca
        var openId = CoopSaves.ActiveWorld is { Id.Length: > 0 } open && CoopSaves.IsHostWorld ? open.Id : null;
        var backedUp = new HashSet<string>(_copyBackedUp, StringComparer.Ordinal);
        _copyReceive = WorldStore.InBackground(() => SaveCopy(data, hostName, fallback, openId, backedUp));
    }

    /// <summary>En otro hilo: descomprimir, comprobar y guardar la copia recibida.</summary>
    private static CopyResult SaveCopy(byte[] data, string hostName, string fallbackName, string openId,
        HashSet<string> backedUp) {
        var packet = WorldCopyPacket.Unpack(data, MaxWorldChars, SanitizeCopyCharacter);
        // La partida se lee con los ajustes de lo que llega de fuera y se vuelve a escribir con los del guardado normal: lo
        // que quede en el archivo es lo que entendió el juego, no el texto de quien lo envió
        var save = JsonConvert.DeserializeObject<SaveGameData>(packet.WorldJson, WorldStore.NetworkSettings);
        if (save?.playerData == null || save.sceneData == null) {
            throw new InvalidDataException("la partida del mundo no se puede leer");
        }

        packet.WorldJson = null;
        if (packet.ModsText != null) {
            packet.ModsText = ModWorldData.ParseReceived(packet.ModsText, ModData.IsAddon).ToText();
        }

        var result = new CopyResult { Name = packet.Name, Revision = packet.Revision, HostName = hostName, Uid = packet.Uid };
        var worlds = WorldStore.List();
        // Uno de otra versión del juego no se toca (no debería llegar: no se entra en sus partidas)
        var existing = worlds.FirstOrDefault(w => w.Uid == packet.Uid && GameBuild.CanOpen(w));
        if (existing != null) {
            result.LocalRevision = existing.Revision;
            result.Name = existing.Name;
            if (existing.Id == openId) {
                result.Outcome = CopyOutcome.Open;
                return result;
            }

            if (WorldClock.Includes(existing.Clock, packet.Clock)) {
                result.Outcome = CopyOutcome.UpToDate;
                return result;
            }

            if (!WorldClock.Includes(packet.Clock, existing.Clock)) {
                result.Outcome = CopyOutcome.Diverged;
                return result;
            }
        } else if (worlds.Count(GameBuild.CanOpen) >= WorldStore.MaxWorlds) {
            result.Outcome = CopyOutcome.NoRoom;
            return result;
        }

        var text = JsonConvert.SerializeObject(save, Formatting.None, WorldStore.SaveSettings);
        var info = WorldStore.ApplyCopy(packet, text, hostName, existing, fallbackName,
            backup: existing != null && !backedUp.Contains(existing.Id));
        result.Outcome = info == null ? CopyOutcome.Failed : existing == null ? CopyOutcome.Created : CopyOutcome.Updated;
        if (info != null) {
            result.Name = info.Name;
            result.WorldId = info.Id;
        }

        return result;
    }

    /// <summary>Un personaje recibido: solo los campos válidos, y el nombre (que <see cref="CharacterData.Sanitize"/> quita) recortado.</summary>
    private static JObject SanitizeCopyCharacter(JObject character) {
        var clean = CharacterData.Sanitize(character);
        CharacterData.SetSavedName(clean, CharacterData.SavedName(character));
        return clean;
    }

    private void FinishCopyReceive() {
        var task = _copyReceive;
        if (task == null || !task.IsCompleted) {
            return;
        }

        _copyReceive = null;
        if (task.IsFaulted) {
            var e = task.Exception?.GetBaseException();
            if (e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException) {
                Log.Warn($"Copia del mundo recibida: se descarta ({e.Message})");
            } else {
                Log.Error($"Copia del mundo recibida: error inesperado: {e}");
            }
        } else {
            ShowCopyResult(task.Result);
        }

        if (_copyPending != null && _session != null && !_session.IsHost) {
            var next = _copyPending;
            _copyPending = null;
            StartCopyReceive(next);
        }
    }

    private void ShowCopyResult(CopyResult result) {
        // Con la copia guardada (o ya al día) se sabe qué mundo de este PC es el del host: ahí va el personaje en cada guardado
        if (result.Outcome is not (CopyOutcome.NoRoom or CopyOutcome.Open or CopyOutcome.Failed) && result.Uid != null) {
            _hostWorldUid = result.Uid;
        }

        if (result.WorldId != null) {
            _copyBackedUp.Add(result.WorldId);
        }

        switch (result.Outcome) {
            case CopyOutcome.Diverged:
                Log.Info($"Copia del mundo {result.Name}: este PC lo jugó por su lado y aún no está junto; no se toca (se juntará la próxima vez que entres)");
                break;
            case CopyOutcome.UpToDate:
                Log.Info($"Copia del mundo {result.Name}: no trae nada nuevo (aquí la {result.LocalRevision}, llegó la {result.Revision})");
                break;
            case CopyOutcome.Open:
                Log.Warn($"Copia del mundo {result.Name}: es el mundo que está abierto en este PC, no se toca");
                break;
            case CopyOutcome.NoRoom:
                if (!_copyNoRoomNoticed) {
                    _copyNoRoomNoticed = true;
                    Log.Warn($"Copia del mundo {result.Name}: no queda sitio, ya hay {WorldStore.MaxWorlds} mundos");
                    if (HostSettings.Current.ShowNotices) {
                        Notice.Show(Lang.F("No queda sitio para la copia del mundo: hay {0}. Borra uno si quieres poder hostearlo.",
                            "There's no room for a copy of the world: you have {0}. Delete one if you want to be able to host it.",
                            WorldStore.MaxWorlds), 10f);
                    }
                }

                break;
            case CopyOutcome.Created:
            case CopyOutcome.Updated:
                Log.Info($"Copia del mundo {result.Name} guardada (revisión {result.Revision}, " +
                         $"{(result.Outcome == CopyOutcome.Created ? "mundo nuevo" : $"antes la {result.LocalRevision}")})");
                if (!_copyFirstNoticed) {
                    _copyFirstNoticed = true;
                    if (HostSettings.Current.ShowNotices) {
                        var host = string.IsNullOrEmpty(result.HostName) ? Lang.T("el anfitrión", "the host") : result.HostName;
                        Notice.Show(Lang.F("Se guardó una copia de este mundo: si {0} no está, puedes hostearlo tú.",
                            "A copy of this world was saved: if {0} isn't around, you can host it yourself.", host), 8f);
                    }
                }

                break;
            default:
                Log.Warn($"Copia del mundo {result.Name}: no se pudo guardar");
                break;
        }
    }

    // =====================================================================================================
    // Invitado: su personaje en su copia local
    // =====================================================================================================

    /// <summary>Identificador del mundo del host que este PC tiene como copia (null: aún no se sabe o no hay copia).</summary>
    private string _hostWorldUid;

    private Task<bool> _localCharacterTask;

    /// <summary>El último personaje que llegó mientras se escribía el anterior: solo importa el más nuevo.</summary>
    private JObject _localCharacterPending;

    private bool _localCharacterLogged;

    /// <summary>
    /// En cada guardado el invitado manda su personaje al host y también lo deja en su copia local del mundo, como
    /// <c>players/h-&lt;su resumen&gt;</c> (nunca con su clave en el nombre): así su copia siempre tiene su personaje más reciente,
    /// y al hostearla o juntarla con otra rama gana el más jugado. No toca nada más de la copia, ni su revisión. Se escribe en
    /// otro hilo.
    /// </summary>
    private void SaveCharacterLocally(JObject character) {
        if (string.IsNullOrEmpty(_hostWorldUid)) {
            return;
        }

        CharacterData.SetSavedName(character, WorldStore.OwnName());
        if (_localCharacterTask != null && !_localCharacterTask.IsCompleted) {
            _localCharacterPending = character;
            return;
        }

        StartLocalCharacter(character);
    }

    private void StartLocalCharacter(JObject character) {
        var uid = _hostWorldUid;
        var hash = WorldStore.OwnKeyHash();
        _localCharacterTask = WorldStore.InBackground(() => {
            var local = WorldStore.List().FirstOrDefault(w => w.Uid == uid);
            if (local == null) {
                return false;
            }

            WorldStore.SaveHashedCharacter(local.Id, hash, character);
            return true;
        });
    }

    private void FinishLocalCharacter() {
        var task = _localCharacterTask;
        if (task == null || !task.IsCompleted) {
            return;
        }

        _localCharacterTask = null;
        if (task.IsFaulted) {
            Log.Warn($"No se pudo guardar tu personaje en la copia local del mundo: {task.Exception?.GetBaseException().Message}");
        } else if (!task.Result) {
            Log.Warn("Tu personaje no se guardó en una copia local: este PC no tiene un mundo con el identificador del host");
        } else if (!_localCharacterLogged) {
            _localCharacterLogged = true;
            Log.Info("Tu personaje también se guarda en la copia local del mundo en cada guardado");
        }

        if (_localCharacterPending != null && _session != null && !_session.IsHost) {
            var next = _localCharacterPending;
            _localCharacterPending = null;
            StartLocalCharacter(next);
        }
    }
}
