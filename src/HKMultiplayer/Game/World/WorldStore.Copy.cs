using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Copias de un mundo entre PC (ver <see cref="WorldCopyPacket"/>): armar la que se envía a los invitados y guardar la que
/// llega. Ambas se llaman desde otro hilo: solo archivos y datos, nada de Unity (la carpeta se guarda antes en
/// <see cref="Root"/>).
/// </summary>
public static partial class WorldStore {
    /// <summary>
    /// La copia de un mundo para enviarla: su ficha, su partida tal como está guardada y los personajes de <c>players/</c>
    /// con el resumen de su clave en lugar de la clave. Null si no se pudo leer la partida.
    /// </summary>
    /// <param name="withBase">También la partida de la que salió la rama de este PC (para juntarla en otro).</param>
    internal static WorldCopyPacket BuildCopy(CoopWorldInfo info, bool withBase = false) {
        if (LastWriteFailed(info.Id)) {
            return null;
        }

        var dir = Path.Combine(Root, info.Id);
        var world = ReadWorldText(dir);
        if (world == null) {
            return null;
        }

        var packet = new WorldCopyPacket {
            Uid = info.Uid,
            Name = WorldCopyPacket.CleanText(info.Name, WorldCopyPacket.MaxNameLength),
            Mode = (int) info.Mode,
            PlayTime = info.PlayTime,
            Area = info.Area ?? string.Empty,
            LastSaved = info.LastSaved,
            Revision = info.Revision,
            Clock = WorldClock.Copy(info.Clock),
            OwnerKeyHash = info.OwnerKeyHash,
            OwnerName = info.OwnerName ?? string.Empty,
            WorldJson = world,
            ModsText = ModData.ReadSharedText(info.Id)
        };
        if (withBase && ReadBase(info) is { } origin) {
            packet.BaseJson = origin;
            packet.BaseClock = WorldClock.Copy(info.BaseClock);
        }

        var players = Path.Combine(dir, PlayersFolder);
        if (!Directory.Exists(players)) {
            return packet;
        }

        // Los más recientes si hubiera más de los que caben; el guardado con la clave gana al guardado con su resumen
        var files = new DirectoryInfo(players).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        var raw = files.Where(f => WorldSync.IsValidKey(Path.GetFileNameWithoutExtension(f.Name)));
        var hashed = files.Where(f => WorldCopyPacket.IsHashedName(Path.GetFileNameWithoutExtension(f.Name)));
        foreach (var file in raw.Concat(hashed)) {
            if (packet.Players.Count >= WorldCopyPacket.MaxPlayers) {
                break;
            }

            var name = Path.GetFileNameWithoutExtension(file.Name);
            var hashName = WorldSync.IsValidKey(name) ? WorldCopyPacket.HashedName(KeyHash(name)) : name;
            if (file.Length > WorldCopyPacket.MaxCharacterChars || packet.Players.ContainsKey(hashName)) {
                continue;
            }

            try {
                packet.Players[hashName] = JObject.Parse(SafeFile.ReadAllText(file.FullName));
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                Log.Warn($"Copia del mundo: no se pudo leer un personaje ({Short(name)}): {e.Message}");
            }
        }

        return packet;
    }

    /// <summary>La partida del mundo en texto: el último guardado o, si no es legible, su copia anterior.</summary>
    private static string ReadWorldText(string dir) {
        var path = Path.Combine(dir, WorldFile);
        foreach (var candidate in new[] { path, path + ".bak" }) {
            try {
                if (!File.Exists(candidate)) {
                    continue;
                }

                var text = SafeFile.ReadAllText(candidate);
                var trimmed = text.Trim();
                // Un guardado cortado a medias no acaba en llave: se pasa a la copia anterior
                if (trimmed.Length > 1 && trimmed[0] == '{' && trimmed[trimmed.Length - 1] == '}') {
                    return text;
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Log.Warn($"Copia del mundo: no se pudo leer {Path.GetFileName(candidate)}: {e.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// Guarda en este PC una copia recibida: cambia el mundo <paramref name="existing"/> (el mismo identificador, y lo que
    /// llega ya contiene todo lo suyo) o crea uno nuevo. La ficha conserva su nombre y su código de partida, y el personaje
    /// de este PC es el más jugado de los dos. Devuelve la ficha, o null si no hay sitio para uno nuevo o algo falló (lo de
    /// antes se queda).
    /// </summary>
    /// <param name="worldText">La partida ya comprobada y escrita con los ajustes del guardado normal.</param>
    /// <param name="fallbackName">Nombre del mundo nuevo si la copia no trae uno.</param>
    /// <param name="backup">Hacer antes una copia de seguridad <see cref="BackupKind.BeforeCopy"/>.</param>
    internal static CoopWorldInfo ApplyCopy(WorldCopyPacket packet, string worldText, string hostName,
        CoopWorldInfo existing, string fallbackName, bool backup) {
        var info = existing;
        if (info == null) {
            info = Create(string.IsNullOrWhiteSpace(packet.Name) ? fallbackName : packet.Name, (CoopWorldMode) packet.Mode);
            if (info == null) {
                return null;
            }
        } else if (backup && HasSave(Path.Combine(Root, info.Id)) && Backup(info.Id, BackupKind.BeforeCopy) == null) {
            Log.Warn($"Copia del mundo: no se pudo hacer la copia de seguridad de {info.Name}; no se cambia");
            return null;
        }

        try {
            var mine = OwnKeyHash();
            if (existing != null && packet.OwnerKeyHash != mine) {
                KeepOwnCharacter(packet, existing, mine);
            }

            // Primero los personajes: si el juego se cierra a mitad, la partida de antes sigue entera con su ficha
            Directory.CreateDirectory(Path.Combine(Path.Combine(Root, info.Id), PlayersFolder));
            foreach (var pair in packet.Players) {
                SaveHashedCharacter(info.Id, pair.Key.Substring(WorldCopyPacket.HashedPrefix.Length), pair.Value);
                DropTwin(info.Id, pair.Key);
            }

            if (packet.ModsText != null) {
                ModData.WriteSharedText(info.Id, packet.ModsText);
            }

            info.PlayTime = packet.PlayTime;
            info.Area = packet.Area;
            info.LastSaved = packet.LastSaved;
            info.Mode = (CoopWorldMode) packet.Mode;
            info.Revision = packet.Revision;
            info.Clock = WorldClock.Copy(packet.Clock);
            info.BaseClock = info.Clock;
            info.OwnerKeyHash = packet.OwnerKeyHash;
            info.OwnerName = packet.OwnerName;
            // Un mundo que ya era de este PC no pasa a llamarse copia de otro
            if (existing == null || existing.CopyFrom != null) {
                info.CopyFrom = WorldCopyPacket.CleanText(hostName, WorldCopyPacket.MaxNameLength);
            }

            info.Uid = packet.Uid;
            // Solo se entra en partidas de la misma versión del juego (NetConstants.ProtocolVersion)
            info.GameVersion = GameBuild.Current;
            info.Lost = false;
            info.IsNew = false;
            CommitWorld(info, worldText);
            return info;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Error($"Copia del mundo: no se pudo guardar ({e.Message})");
            if (existing == null) {
                try {
                    Delete(info.Id);
                } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) {
                    Log.Warn($"Copia del mundo: no se pudo quitar el mundo a medias: {cleanup.Message}");
                }
            }

            return null;
        }
    }

    /// <summary>
    /// El personaje de este PC en una copia que va a sustituir a la suya: se queda el más jugado entre el que trae, el que
    /// estaba en <c>players/</c> y, si el mundo era suyo, el que va dentro de su partida.
    /// </summary>
    private static void KeepOwnCharacter(WorldCopyPacket packet, CoopWorldInfo existing, string mine) {
        var name = WorldCopyPacket.HashedName(mine);
        packet.Players.TryGetValue(name, out var best);
        best = WorldMerge.MostPlayed(best, LoadCharacterByHash(existing.Id, mine, out _));
        if (existing.OwnerKeyHash == mine && Load(existing.Id) is { } data) {
            var inside = CharacterData.Extract(data.playerData, data.sceneData);
            CharacterData.SetSavedName(inside, OwnName());
            CharacterData.SetFoundItems(inside, ModData.ReadOwnerItems(existing.Id));
            best = WorldMerge.MostPlayed(best, inside);
        }

        if (best != null) {
            packet.Players[name] = best;
        }
    }

    // =====================================================================================================
    // La base de la rama
    // =====================================================================================================

    /// <summary>La partida de la que salió la rama de este PC. No es <c>.json</c>: no entra en las copias de seguridad.</summary>
    private const string BaseFile = "base.snapshot";

    /// <summary>
    /// Antes de que este PC juegue como anfitrión un mundo que llegó como copia: se aparta la partida tal como llegó. Al
    /// juntar después las dos ramas, con ella se sabe qué cambió cada uno (<see cref="WorldMerge"/>).
    /// </summary>
    internal static void KeepBase(CoopWorldInfo info) {
        if (info.BaseClock == null || !WorldClock.Same(info.BaseClock, info.Clock)) {
            return;
        }

        var dir = Path.Combine(Root, info.Id);
        var text = ReadWorldText(dir);
        if (text != null) {
            SafeFile.Write(Path.Combine(dir, BaseFile), text);
            Log.Info($"Mundo {info.Name}: apartada la partida de la que sale la rama de este PC");
        }
    }

    /// <summary>La base de la rama de este PC, en texto; null si no la tiene (no llegó como copia o aún no la jugó).</summary>
    internal static string ReadBase(CoopWorldInfo info) {
        if (info.BaseClock == null || WorldClock.Same(info.BaseClock, info.Clock)) {
            return null;
        }

        var path = Path.Combine(Path.Combine(Root, info.Id), BaseFile);
        try {
            return File.Exists(path) ? SafeFile.ReadAllText(path) : null;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"Mundo {info.Name}: no se pudo leer la base de su rama: {e.Message}");
            return null;
        }
    }

    // =====================================================================================================
    // Partida y ficha a la vez
    // =====================================================================================================

    /// <summary>Existe mientras se guardan juntas la partida y la ficha (no es <c>.json</c>: no entra en las copias).</summary>
    private const string CommitFile = "commit.pending";

    private static readonly HashSet<string> Committing = new(StringComparer.Ordinal);

    private sealed class PendingCommit {
        public string Hash;
        public CoopWorldInfo Info;
    }

    /// <summary>
    /// Guarda una partida que cambia de dueño junto con su ficha. Son dos archivos: si el juego se cerraba entre uno y otro,
    /// la ficha decía que el personaje de dentro era de otro jugador, y al abrirla se mezclaban. Antes se deja escrito lo
    /// que se va a hacer; <see cref="RecoverCommit"/> lo termina o lo descarta.
    /// </summary>
    private static void CommitWorld(CoopWorldInfo info, string worldText) {
        var dir = Path.Combine(Root, info.Id);
        var pending = Path.Combine(dir, CommitFile);
        lock (Committing) {
            Committing.Add(info.Id);
        }

        try {
            SafeFile.Write(pending, JsonConvert.SerializeObject(new PendingCommit { Hash = HashOf(worldText), Info = info }));
            SafeFile.Write(Path.Combine(dir, WorldFile), worldText);
            WriteInfo(info);
            DeleteFiles(pending);
        } finally {
            lock (Committing) {
                Committing.Remove(info.Id);
            }
        }
    }

    /// <summary>Un cierre de golpe a mitad de <see cref="CommitWorld"/>: si la partida nueva llegó a escribirse, falta su ficha.</summary>
    private static void RecoverCommit(string id) {
        var dir = Path.Combine(Root, id);
        var pending = Path.Combine(dir, CommitFile);
        if (!File.Exists(pending)) {
            return;
        }

        lock (Committing) {
            if (Committing.Contains(id)) {
                return;
            }
        }

        try {
            var commit = JsonConvert.DeserializeObject<PendingCommit>(SafeFile.ReadAllText(pending));
            var text = ReadWorldText(dir);
            if (commit?.Info != null && text != null && HashOf(text) == commit.Hash) {
                commit.Info.Id = id;
                WriteInfo(commit.Info);
                Log.Warn($"Mundo {id}: el juego se cerró mientras se guardaba; se terminó de guardar su ficha");
            } else {
                Log.Warn($"Mundo {id}: el juego se cerró antes de guardar la partida nueva; se queda la de antes");
            }

            DeleteFiles(pending);
        } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
            Log.Warn($"Mundo {id}: no se pudo revisar un guardado a medias: {e.Message}");
        }
    }

    private static string HashOf(string text) {
        using var sha = System.Security.Cryptography.SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    // =====================================================================================================
    // Un trabajo a la vez sobre los mundos
    // =====================================================================================================

    private static readonly object QueueLock = new();
    private static Task _background = Task.FromResult(true);

    /// <summary>
    /// Hace en otro hilo un trabajo con los archivos de un mundo (armar, recibir o juntar una copia), de uno en uno y en
    /// orden: dos a la vez sobre el mismo mundo se pisaban.
    /// </summary>
    internal static Task<T> InBackground<T>(Func<T> work) {
        // La carpeta se calcula en el hilo del juego antes de que otro la use
        _ = Root;
        lock (QueueLock) {
            var task = _background.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.None,
                TaskScheduler.Default);
            _background = task;
            return task;
        }
    }

    /// <summary>
    /// Mundos cuyo último guardado no llegó al disco. Su ficha en memoria ya cuenta ese guardado y el archivo no lo tiene:
    /// una copia hecha entonces diría traer lo que no trae, y al juntarla se perdería. Hasta el siguiente guardado bueno no se
    /// envía ni se junta nada con ese archivo.
    /// </summary>
    private static readonly HashSet<string> FailedWrites = new(StringComparer.Ordinal);

    internal static bool LastWriteFailed(string id) {
        lock (FailedWrites) {
            return FailedWrites.Contains(id);
        }
    }

    /// <summary>
    /// Escribe un guardado en otro hilo, en orden con los demás trabajos de los mundos: una copia pedida después ya lee este.
    /// </summary>
    private static void WriteLater(string id, string name, Func<string> worldText, string infoText) => InBackground(() => {
        var dir = Path.Combine(Root, id);
        try {
            SafeFile.Write(Path.Combine(dir, WorldFile), worldText());
            SafeFile.Write(Path.Combine(dir, InfoFile), infoText);
            lock (FailedWrites) {
                FailedWrites.Remove(id);
            }

            Log.Info($"Mundo coop guardado: {name}");
            return true;
        } catch (Exception e) {
            lock (FailedWrites) {
                FailedWrites.Add(id);
            }

            Log.Error($"Error al guardar el mundo coop {name}: {e.Message}. Se vuelve a intentar en el próximo guardado");
            return false;
        }
    });

    /// <summary>Espera a que lo guardado esté en el disco. Llamar al salir de un mundo y al cerrar el juego.</summary>
    internal static void FlushWrites() {
        Task pending;
        lock (QueueLock) {
            pending = _background;
        }

        try {
            if (!pending.Wait(SettleMilliseconds)) {
                Log.Error($"El guardado lleva más de {SettleMilliseconds / 1000} s escribiéndose: se sigue sin esperar más");
            }
        } catch (AggregateException) {
            // El fallo ya lo cuenta quien pidió el trabajo
        }
    }

    private const int SettleMilliseconds = 10_000;

    /// <summary>
    /// Espera a que acaben los trabajos pendientes con los mundos y vuelve a leer la ficha, que pudo cambiar desde que se
    /// mostró en el menú. Llamar antes de abrir, restaurar o borrar un mundo. False si no acaban a tiempo.
    /// </summary>
    internal static bool Settle(CoopWorldInfo info) {
        Task pending;
        lock (QueueLock) {
            pending = _background;
        }

        try {
            if (!pending.Wait(SettleMilliseconds)) {
                Log.Error($"Mundo {info.Name}: una copia lleva más de {SettleMilliseconds / 1000} s guardándose; no se toca");
                return false;
            }
        } catch (AggregateException) {
            // El fallo ya lo cuenta quien pidió el trabajo
        }

        if (ReadInfo(info.Id) is { } stored) {
            info.PlayTime = stored.PlayTime;
            info.Area = stored.Area;
            info.LastSaved = stored.LastSaved;
            info.Mode = stored.Mode;
            info.Lost = stored.Lost;
            info.Uid = stored.Uid;
            info.Revision = stored.Revision;
            info.Clock = stored.Clock;
            info.BaseClock = stored.BaseClock;
            info.OwnerKeyHash = stored.OwnerKeyHash;
            info.OwnerName = stored.OwnerName;
            info.CopyFrom = stored.CopyFrom;
            info.GameVersion = stored.GameVersion;
            info.IsNew = stored.IsNew;
        }

        return true;
    }

    /// <summary>La partida guardada de un mundo en texto (el último guardado o su copia anterior); null si no se puede leer.</summary>
    internal static string ReadWorldTextFor(string worldId) => ReadWorldText(Path.Combine(Root, worldId));

    /// <summary>
    /// El personaje de un jugador por el resumen de su clave: el guardado con la clave (<paramref name="rawKey"/> es esa
    /// clave) o, si no, con el resumen. Null si no hay.
    /// </summary>
    internal static JObject LoadCharacterByHash(string worldId, string hash, out string rawKey) {
        rawKey = null;
        var players = Path.Combine(Path.Combine(Root, worldId), PlayersFolder);
        if (Directory.Exists(players)) {
            foreach (var file in Directory.GetFiles(players, "*.json")) {
                var name = Path.GetFileNameWithoutExtension(file);
                if (WorldSync.IsValidKey(name) && KeyHash(name) == hash) {
                    rawKey = name;
                    return LoadCharacter(worldId, name);
                }
            }
        }

        return ReadCharacterFile(HashedCharacterPath(worldId, hash), hash);
    }

    /// <summary>Guarda un personaje donde ya estaba (con su clave si el mundo la tiene, con el resumen si no).</summary>
    internal static void SaveCharacterByHash(string worldId, string hash, string rawKey, JObject character) {
        if (rawKey != null) {
            SaveCharacter(worldId, rawKey, character);
        } else {
            SaveHashedCharacter(worldId, hash, character);
        }
    }
}
