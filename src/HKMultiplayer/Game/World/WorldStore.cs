using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HKMultiplayer.Util;
using Modding;
using Modding.Patches;
using Newtonsoft.Json;
using UnityEngine;
using HKMultiplayer.UI;

namespace HKMultiplayer.Game.World;

/// <summary>Datos de un mundo coop para listarlo sin cargarlo.</summary>
public sealed class CoopWorldInfo {
    /// <summary>Nombre de la carpeta (único, sin caracteres raros).</summary>
    [JsonIgnore]
    public string Id { get; set; }

    /// <summary>Nombre que eligió el host.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Tiempo jugado del host, en segundos.</summary>
    public float PlayTime { get; set; }

    /// <summary>Zona del último guardado (nombre interno del mapa).</summary>
    public string Area { get; set; } = string.Empty;

    /// <summary>Cuándo se guardó por última vez (UTC).</summary>
    public DateTime LastSaved { get; set; }

    /// <summary>
    /// Código de la partida de este mundo: se crea la primera vez que se abre y es siempre el mismo, para que los
    /// compañeros no tengan que volver a escribirlo (el menú lo recuerda en «Partidas recientes»). Solo está en este PC.
    /// </summary>
    public string RoomCode { get; set; } = string.Empty;

    /// <summary>Modo del mundo: <see cref="CoopWorldMode.Classic"/>, Alma de Acero o Buscador de Dioses.</summary>
    public CoopWorldMode Mode { get; set; }

    /// <summary>
    /// Mundo de Alma de Acero en el que cayeron todos a la vez: se perdió, como la partida de ese modo jugando solo. No se
    /// puede volver a hostear; solo borrar.
    /// </summary>
    public bool Lost { get; set; }

    /// <summary>
    /// Identificador del mundo, el mismo en todos los PC que tienen una copia suya (32 caracteres hexadecimales al azar).
    /// Los mundos de antes de la 0.61.0 no lo tienen: se les pone la primera vez que se abren como host.
    /// </summary>
    public string Uid { get; set; }

    /// <summary>Cuántas veces se guardó el mundo en este PC (para el registro y para saber si cambió desde el último envío).</summary>
    public long Revision { get; set; }

    /// <summary>
    /// Qué guardados contiene, por PC: con él se sabe si otra copia del mismo mundo es solo más vieja o se jugó aparte (ver
    /// <see cref="WorldClock"/>). Nunca se cambia por dentro: cada guardado pone uno nuevo, y así otro hilo puede leerlo.
    /// </summary>
    public Dictionary<string, long> Clock { get; set; }

    /// <summary>
    /// Los guardados que contenía el mundo cuando llegó como copia. La primera vez que este PC lo hostea se aparta esa
    /// partida (<see cref="WorldStore.KeepBase"/>): es de donde sale su rama.
    /// </summary>
    public Dictionary<string, long> BaseClock { get; set; }

    /// <summary>
    /// Guardados de otra rama ya juntada en la partida en marcha: pasan a <see cref="Clock"/> en el siguiente guardado, no
    /// antes (si el juego se cerrara entre medias, la ficha diría que tiene algo que no llegó a guardarse).
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, long> MergedClock { get; set; }

    /// <summary>
    /// Resumen de la clave de quien tiene su personaje dentro de la partida del mundo (<see cref="WorldStore.KeyHash"/>);
    /// null en los mundos de antes: lo toma el primero que los abra.
    /// </summary>
    public string OwnerKeyHash { get; set; }

    /// <summary>Nombre de ese jugador, para la lista del menú y las copias de seguridad.</summary>
    public string OwnerName { get; set; }

    /// <summary>
    /// Nombre del anfitrión del que llegó este mundo como copia; null si no es una copia. Desaparece cuando este PC lo
    /// hostea.
    /// </summary>
    public string CopyFrom { get; set; }

    /// <summary>
    /// Versión de Hollow Knight con la que se guardó por última vez; null en los mundos de antes de la 0.64.0 (ver
    /// <see cref="GameBuild"/>).
    /// </summary>
    public string GameVersion { get; set; }

    /// <summary>Si aún no se ha guardado nunca (mundo recién creado: se empieza partida nueva).</summary>
    [JsonIgnore]
    public bool IsNew { get; set; }
}

/// <summary>Por qué se hizo una copia de seguridad (va al final de su nombre de carpeta).</summary>
public enum BackupKind {
    /// <summary>Al abrir el mundo (cada sesión).</summary>
    Session,

    /// <summary>Un personaje llegó con menos progreso del que tenía guardado: lo de antes queda aquí.</summary>
    Rescue,

    /// <summary>El estado justo antes de restaurar otra copia, para poder deshacerlo.</summary>
    BeforeRestore,

    /// <summary>El estado justo antes de pasar el personaje de la partida a <c>players/</c> y entrar con el de quien abre.</summary>
    BeforeTakeover,

    /// <summary>El estado justo antes de cambiar el mundo por una copia más nueva recibida de un anfitrión.</summary>
    BeforeCopy
}

/// <summary>Una copia de seguridad de un mundo, para la lista del menú.</summary>
public sealed class BackupInfo {
    /// <summary>Nombre de su carpeta dentro de <c>Copias/</c>.</summary>
    public string Name { get; set; }

    /// <summary>Cuándo se hizo (hora de este PC).</summary>
    public DateTime Date { get; set; }

    public BackupKind Kind { get; set; }

    /// <summary>Tiempo jugado del host en esa copia, en segundos.</summary>
    public float HostPlayTime { get; set; }

    /// <summary>Cuántos personajes de invitados hay en la copia.</summary>
    public int Characters { get; set; }
}

/// <summary>Un personaje de un mundo o de una copia, con lo que lleva.</summary>
internal sealed class SavedCharacter {
    /// <summary>El host: su personaje es la partida del mundo.</summary>
    public bool IsHost { get; set; }

    /// <summary>Clave del invitado (nombre de su archivo); null para el host.</summary>
    public string Key { get; set; }

    /// <summary>Nombre con el que jugó la última vez (vacío en los guardados antes de la 0.53.0).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Cuándo se guardó (hora de este PC); no aplica al host.</summary>
    public DateTime LastSaved { get; set; }

    public CharacterSummary Summary { get; set; }
}

/// <summary>Modo de juego de un mundo coop, como los de una partida nueva del juego.</summary>
public enum CoopWorldMode {
    Classic = 0,

    /// <summary>Alma de Acero: si caen todos a la vez, el mundo se pierde.</summary>
    SteelSoul = 1,

    /// <summary>Buscador de Dioses: solo Dios Hogar, con todo el equipo desde el principio.</summary>
    Godseeker = 2
}

/// <summary>
/// Mundos coop guardados en el PC del host, aparte de las 4 partidas normales del juego (que nunca se tocan):
/// <c>&lt;datos del juego&gt;/HKMultiplayer/Mundos/&lt;id&gt;/</c> con <c>info.json</c> (para la lista) y
/// <c>world.json</c> (la partida completa: datos del jugador y de las salas, en el mismo formato que el juego). Cada
/// guardado deja el anterior como <c>world.json.bak</c>.
/// </summary>
public static partial class WorldStore {
    /// <summary>Máximo de mundos coop (como las ranuras del juego) de cada versión del juego (<see cref="GameBuild"/>).</summary>
    public const int MaxWorlds = 4;

    private const string InfoFile = "info.json";
    private const string WorldFile = "world.json";

    /// <summary>
    /// Marca que deja el instalador en un mundo que restauró, con el <c>Clock</c> del que había (ver
    /// <see cref="ApplyRestored"/>). No va en las copias de seguridad.
    /// </summary>
    private const string RestoredFile = "restored.json";

    /// <summary>
    /// Carpeta de los mundos. Se guarda la primera vez (siempre en el hilo del juego): Unity solo deja leer
    /// <c>persistentDataPath</c> ahí, y los hilos de las copias del mundo también la necesitan.
    /// </summary>
    public static string Root => _root ??= Path.Combine(Path.Combine(Application.persistentDataPath, "HKMultiplayer"), "Mundos");

    private static string _root;

    /// <summary>Ajustes de JSON iguales a los del guardado del juego con la Modding API.</summary>
    internal static readonly JsonSerializerSettings SaveSettings = new() {
        ContractResolver = ShouldSerializeContractResolver.Instance,
        TypeNameHandling = TypeNameHandling.Auto,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Converters = JsonConverterTypes.ConverterTypes
    };

    /// <summary>
    /// Para lo que llega de otro PC (el mundo del host, el personaje de un invitado): sin nombres de tipo, que con
    /// <c>TypeNameHandling.Auto</c> dejarían a quien envía elegir qué clase se crea al leerlo. <c>PlayerData</c> y
    /// <c>SceneData</c> no tienen miembros polimórficos, así que se leen igual.
    /// </summary>
    internal static readonly JsonSerializerSettings NetworkSettings = new() {
        ContractResolver = ShouldSerializeContractResolver.Instance,
        TypeNameHandling = TypeNameHandling.None,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Converters = JsonConverterTypes.ConverterTypes
    };

    public static List<CoopWorldInfo> List() {
        var worlds = new List<CoopWorldInfo>();
        if (!Directory.Exists(Root)) {
            return worlds;
        }

        foreach (var dir in Directory.GetDirectories(Root)) {
            var info = ReadInfo(Path.GetFileName(dir));
            if (info != null) {
                worlds.Add(info);
            }
        }

        return worlds.OrderByDescending(w => w.LastSaved).ToList();
    }

    /// <summary>Mundos cuyo problema ya se escribió en el registro: la lista se vuelve a leer cada vez que se abre el menú.</summary>
    private static readonly HashSet<string> Reported = new();

    public static CoopWorldInfo ReadInfo(string id) {
        var dir = Path.Combine(Root, id);
        RecoverCommit(id);
        var path = Path.Combine(dir, InfoFile);
        foreach (var candidate in SafeFile.Candidates(path)) {
            try {
                if (!File.Exists(candidate)) {
                    continue;
                }

                // Un archivo vacío da null: tras un apagón puede quedar así
                var info = JsonConvert.DeserializeObject<CoopWorldInfo>(SafeFile.ReadAllText(candidate));
                if (info == null) {
                    ReportOnce(id, $"La ficha del mundo {id} ({Path.GetFileName(candidate)}) está vacía");
                    continue;
                }

                if (candidate != path) {
                    ReportOnce(id, $"La ficha del mundo {id} estaba dañada: se usa {Path.GetFileName(candidate)}");
                }

                info.Id = id;
                info.IsNew = !HasSave(dir);
                ApplyRestored(info);
                return info;
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                ReportOnce(id, $"No se pudo leer la ficha del mundo {id} ({Path.GetFileName(candidate)}): {e.Message}");
            }
        }

        var rebuilt = RebuildInfo(id);
        if (rebuilt != null) {
            ApplyRestored(rebuilt);
        }

        return rebuilt;
    }

    private static readonly object RestoredLock = new();

    /// <summary>
    /// El mundo se restauró desde el instalador (<see cref="RestoredFile"/>): como al restaurar desde el menú
    /// (<see cref="RestoreWorld"/>), cuenta como un guardado más que incluye los que tenía el mundo que había. Así la copia
    /// de un invitado no se toma por más nueva y no deshace lo restaurado. La marca se borra después de guardar la ficha.
    /// </summary>
    private static void ApplyRestored(CoopWorldInfo info) {
        var path = Path.Combine(Path.Combine(Root, info.Id), RestoredFile);
        lock (RestoredLock) {
            if (!File.Exists(path)) {
                return;
            }

            Dictionary<string, long> previous = null;
            try {
                previous = WorldClock.FromJson(Newtonsoft.Json.Linq.JObject.Parse(SafeFile.ReadAllText(path))["Clock"]);
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                Log.Warn($"Mundo {info.Id}: no se pudo leer la marca de restaurado: {e.Message}");
            }

            info.Clock = WorldClock.Tick(WorldClock.Union(info.Clock, previous), OwnKeyHash());
            info.Revision++;
            try {
                WriteInfo(info);
                File.Delete(path);
                Log.Info($"Mundo {info.Name}: restaurado desde el instalador");
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Log.Warn($"Mundo {info.Id}: no se pudo guardar que se restauró: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Rehace la ficha de un mundo que tiene partida pero cuya ficha falta o no se puede leer, para que no desaparezca de
    /// la lista (issue #19: un corte de luz dejó <c>info.json</c> inservible y el mundo dejó de salir). El código de la
    /// partida no se puede recuperar: se crea uno nuevo al abrirlo.
    /// </summary>
    private static CoopWorldInfo RebuildInfo(string id) {
        var dir = Path.Combine(Root, id);
        if (!HasSave(dir)) {
            return null;
        }

        var data = Load(id);
        if (data == null) {
            ReportOnce(id, $"El mundo {id} no tiene ficha ni partida legible: no se muestra");
            return null;
        }

        var lastSaved = SafeFile.Candidates(Path.Combine(dir, WorldFile)).Where(File.Exists)
            .Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.UtcNow).Max();
        var info = new CoopWorldInfo {
            Id = id,
            Name = id,
            PlayTime = data.playerData.playTime,
            Area = data.playerData.mapZone.ToString(),
            LastSaved = lastSaved,
            GameVersion = GameBuild.FromSave(data.playerData.version)
        };

        try {
            WriteInfo(info);
            Log.Warn($"Ficha del mundo {id} rehecha a partir de su partida");
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            ReportOnce(id, $"Ficha del mundo {id} rehecha, pero no se pudo guardar: {e.Message}");
        }

        return info;
    }

    /// <summary>Si el mundo ya se guardó alguna vez (el último guardado o su copia).</summary>
    private static bool HasSave(string dir) => SafeFile.Candidates(Path.Combine(dir, WorldFile)).Any(File.Exists);

    private static void ReportOnce(string id, string message) {
        if (Reported.Add(id + "|" + message)) {
            Log.Warn(message);
        }
    }

    /// <summary>Borra un mundo y sus copias de este PC.</summary>
    /// <summary>
    /// Lee una de las 4 ranuras normales del juego (sin tocarla) como lo hace el juego al cargarla: cifrada o no, y luego
    /// JSON. Llama a <paramref name="done"/> en el hilo del juego con la partida, o null si la ranura está vacía o no se lee.
    /// </summary>
    public static void ReadSlot(int slot, Action<SaveGameData> done) {
        if (Platform.Current == null || !Platform.IsSaveSlotIndexValid(slot)) {
            done(null);
            return;
        }

        Platform.Current.ReadSaveSlot(slot, bytes => {
            SaveGameData data = null;
            try {
                if (bytes != null && bytes.Length > 0) {
                    string text;
                    try {
                        var formatter = new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter();
                        text = StringEncrypt.DecryptData((string) formatter.Deserialize(new MemoryStream(bytes)));
                    } catch (Exception e) when (e is not OutOfMemoryException) {
                        // Sin cifrar (el juego también guarda así según la plataforma)
                        text = Encoding.UTF8.GetString(bytes);
                    }

                    data = JsonConvert.DeserializeObject<SaveGameData>(text, SaveSettings);
                }
            } catch (Exception e) when (e is JsonException or FormatException or IOException or ArgumentException) {
                Log.Warn($"No se pudo leer la partida de la ranura {slot}: {e.Message}");
                data = null;
            }

            CoreLoop.InvokeNext(() => done(data));
        });
    }

    /// <summary>
    /// Crea un mundo como copia de una partida del juego: su progreso y el personaje del host. La partida original no se
    /// toca (lo jugado en coop no vuelve a ella). El modo sale de la partida (Alma de Acero, Buscador de Dioses). Null si
    /// ya hay el máximo de mundos.
    /// </summary>
    public static CoopWorldInfo CreateFromSave(string name, SaveGameData data, int slot) {
        var pd = data.playerData;
        var mode = pd.bossRushMode ? CoopWorldMode.Godseeker
            : pd.permadeathMode == 1 ? CoopWorldMode.SteelSoul
            : CoopWorldMode.Classic;
        var info = Create(name, mode);
        if (info == null) {
            return null;
        }

        Save(info, data);
        ModData.CopySlot(slot, info.Id);
        Log.Info($"Mundo coop {info.Name} creado desde una partida ({mode}, {pd.playTime / 3600f:0.0} h)");
        return info;
    }

    /// <summary>Carpeta de las copias de seguridad dentro de la del mundo.</summary>
    public const string BackupFolder = "Copias";

    /// <summary>Carpeta de los personajes de los invitados dentro de la del mundo (y de cada copia).</summary>
    private const string PlayersFolder = "players";

    private const string DateFormat = "yyyy-MM-dd_HH-mm-ss";

    /// <summary>
    /// Copia de seguridad del mundo: sus archivos (mundo, datos, ajustes y personajes) en
    /// <c>Copias/&lt;fecha y hora&gt;[_tipo]/</c> dentro de su carpeta. Se hace al abrirlo (cada sesión), antes de guardar
    /// un personaje que llega con menos progreso (<see cref="BackupKind.Rescue"/>) y antes de restaurar otra copia. Se
    /// vuelve a una desde el menú (<see cref="RestoreWorld"/>, <see cref="RestoreCharacter"/>). Un fallo no impide seguir.
    /// Devuelve el nombre de la copia, o null si no se hizo.
    /// </summary>
    public static string Backup(string id, BackupKind kind = BackupKind.Session) {
        // De una en una: se hacen desde el hilo del juego y desde el de las copias, y cada una borra las que sobran
        lock (BackupLock) {
            return BackupLocked(id, kind);
        }
    }

    private static readonly object BackupLock = new();

    private static string BackupLocked(string id, BackupKind kind) {
        try {
            var dir = Path.Combine(Root, id);
            if (!HasSave(dir)) {
                return null;
            }

            var backups = Path.Combine(dir, BackupFolder);
            var name = DateTime.Now.ToString(DateFormat) + Suffix(kind);
            var target = Path.Combine(backups, name);
            // Dos en el mismo segundo (un rescate justo al abrir): la segunda lleva número
            for (var i = 2; Directory.Exists(target); i++) {
                target = Path.Combine(backups, $"{name}-{i}");
            }

            Directory.CreateDirectory(target);
            // La partida y la ficha, por su nombre: a mitad de un guardado en otro hilo la lista podía no traerlas
            foreach (var file in Directory.GetFiles(dir, "*.json").Select(Path.GetFileName).Union(new[] { WorldFile, InfoFile })
                         .Where(file => file != RestoredFile)) {
                SafeFile.Copy(Path.Combine(dir, file), Path.Combine(target, file));
            }

            // Un cierre de golpe a mitad de un guardado pudo dejar solo la partida anterior
            if (!File.Exists(Path.Combine(target, WorldFile))) {
                SafeFile.Copy(Path.Combine(dir, WorldFile + ".bak"), Path.Combine(target, WorldFile));
            }

            var players = Path.Combine(dir, PlayersFolder);
            if (Directory.Exists(players)) {
                var playersTarget = Path.Combine(target, PlayersFolder);
                Directory.CreateDirectory(playersTarget);
                foreach (var file in Directory.GetFiles(players, "*.json")) {
                    SafeFile.Copy(file, Path.Combine(playersTarget, Path.GetFileName(file)));
                }
            }

            PruneBackups(backups);
            Log.Info($"Copia de seguridad del mundo en {BackupFolder}/{Path.GetFileName(target)}");
            return Path.GetFileName(target);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"No se pudo hacer la copia de seguridad del mundo: {e.Message}");
            return null;
        }
    }

    private static string Suffix(BackupKind kind) => kind switch {
        BackupKind.Rescue => "_rescue",
        BackupKind.BeforeRestore => "_before-restore",
        BackupKind.BeforeTakeover => "_before-takeover",
        BackupKind.BeforeCopy => "_before-copy",
        _ => string.Empty
    };

    private static BackupKind KindOf(string name) =>
        name.Contains("_rescue") ? BackupKind.Rescue
        : name.Contains("_before-restore") ? BackupKind.BeforeRestore
        : name.Contains("_before-takeover") ? BackupKind.BeforeTakeover
        : name.Contains("_before-copy") ? BackupKind.BeforeCopy
        : BackupKind.Session;

    /// <summary>
    /// Cupo de las copias especiales: rescate y antes de restaurar comparten el suyo (como siempre) y las de tomar el mundo
    /// y de recibir una copia tienen cada una el suyo, para que no se echen unas a otras.
    /// </summary>
    private static string SpecialGroup(string name) => KindOf(name) switch {
        BackupKind.BeforeTakeover => "takeover",
        BackupKind.BeforeCopy => "copy",
        _ => "restore"
    };

    /// <summary>Borra las copias que ya no hacen falta (ver <see cref="BackupRetention"/>).</summary>
    private static void PruneBackups(string backups) {
        var names = Directory.GetDirectories(backups).Select(Path.GetFileName).ToList();
        var keep = BackupRetention.Keep(names, n => KindOf(n) == BackupKind.Session, SpecialGroup);
        foreach (var name in names.Where(n => !keep.Contains(n))) {
            Directory.Delete(Path.Combine(backups, name), true);
        }
    }

    /// <summary>Copias de un mundo, de la más nueva a la más vieja (sin leer sus partidas: solo la ficha).</summary>
    public static List<BackupInfo> ListBackups(string id) {
        var list = new List<BackupInfo>();
        var backups = Path.Combine(Path.Combine(Root, id), BackupFolder);
        if (!Directory.Exists(backups)) {
            return list;
        }

        foreach (var dir in Directory.GetDirectories(backups).OrderByDescending(d => d, StringComparer.Ordinal)) {
            var name = Path.GetFileName(dir);
            if (name.Length < DateFormat.Length || !DateTime.TryParseExact(name.Substring(0, DateFormat.Length), DateFormat,
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) {
                continue;
            }

            if (!File.Exists(Path.Combine(dir, WorldFile))) {
                continue;
            }

            var backup = new BackupInfo { Name = name, Date = date, Kind = KindOf(name) };
            try {
                var info = JsonConvert.DeserializeObject<CoopWorldInfo>(SafeFile.ReadAllText(Path.Combine(dir, InfoFile)));
                backup.HostPlayTime = info?.PlayTime ?? 0f;
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                // Sin ficha: se ve igual, sin el tiempo
            }

            var players = Path.Combine(dir, PlayersFolder);
            backup.Characters = Directory.Exists(players) ? Directory.GetFiles(players, "*.json").Length : 0;
            list.Add(backup);
        }

        return list;
    }

    /// <summary>
    /// Quién hay en una copia (o en el mundo tal como está, con <paramref name="backup"/> null) y qué lleva cada uno: el
    /// host (la partida del mundo) y cada personaje de <c>players/</c>. Lee las partidas: solo al abrir una copia.
    /// </summary>
    internal static List<SavedCharacter> ReadCharacters(string id, string backup) {
        var list = new List<SavedCharacter>();
        var dir = FolderOf(id, backup);
        if (dir == null) {
            return list;
        }

        foreach (var candidate in SafeFile.Candidates(Path.Combine(dir, WorldFile))) {
            try {
                if (!File.Exists(candidate)) {
                    continue;
                }

                var world = Newtonsoft.Json.Linq.JObject.Parse(SafeFile.ReadAllText(candidate));
                list.Add(new SavedCharacter {
                    IsHost = true,
                    Summary = CharacterSummary.From(world["playerData"] as Newtonsoft.Json.Linq.JObject)
                });
                break;
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                Log.Warn($"No se pudo leer la partida de la copia {backup ?? "actual"} del mundo {id}: {e.Message}");
            }
        }

        var players = Path.Combine(dir, PlayersFolder);
        if (!Directory.Exists(players)) {
            return list;
        }

        foreach (var file in Directory.GetFiles(players, "*.json").OrderBy(f => f, StringComparer.Ordinal)) {
            // El nombre del archivo es la clave del invitado o, en una copia de otro anfitrión, el resumen de su clave
            var key = Path.GetFileNameWithoutExtension(file);
            if (!WorldSync.IsValidKey(key) && !WorldCopyPacket.IsHashedName(key)) {
                continue;
            }

            try {
                var character = Newtonsoft.Json.Linq.JObject.Parse(SafeFile.ReadAllText(file));
                list.Add(new SavedCharacter {
                    Key = key,
                    Name = CharacterData.SavedName(character),
                    LastSaved = File.GetLastWriteTime(file),
                    Summary = CharacterSummary.From(character)
                });
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                Log.Warn($"No se pudo leer un personaje de la copia {backup ?? "actual"} del mundo {id}: {e.Message}");
            }
        }

        return list;
    }

    /// <summary>Carpeta del mundo o de una de sus copias (null si el nombre de la copia no es uno de los suyos).</summary>
    private static string FolderOf(string id, string backup) {
        var dir = Path.Combine(Root, id);
        if (backup == null) {
            return dir;
        }

        // Solo nombres de la lista: nunca una ruta que salga de la carpeta de copias
        var backups = Path.Combine(dir, BackupFolder);
        if (!Directory.Exists(backups) ||
            !Directory.GetDirectories(backups).Select(Path.GetFileName).Contains(backup, StringComparer.Ordinal)) {
            return null;
        }

        return Path.Combine(backups, backup);
    }

    /// <summary>
    /// Vuelve el mundo entero a una copia: la partida (el host y todo lo compartido), sus datos y ajustes, y los personajes
    /// que había entonces. Los personajes que llegaron después se quedan como están. Antes se copia el estado actual
    /// (<see cref="BackupKind.BeforeRestore"/>), para poder deshacerlo. Solo desde el menú, sin el mundo abierto.
    /// </summary>
    /// <param name="undo">
    /// El mod vuelve atrás algo que no salió bien: la ficha conserva los guardados que se le pasan. Si lo restaura el
    /// jugador, cuenta como un guardado más: las copias de otros PC pasan a ser más viejas y no deshacen lo restaurado.
    /// </param>
    public static bool RestoreWorld(CoopWorldInfo info, string backup, bool undo = false) {
        var source = FolderOf(info.Id, backup);
        if (source == null || !File.Exists(Path.Combine(source, WorldFile))) {
            return false;
        }

        try {
            var previous = Backup(info.Id, BackupKind.BeforeRestore);
            var dir = Path.Combine(Root, info.Id);
            // Quién tiene su personaje dentro de esa partida: puede no ser el de ahora si la copia es de antes de cambiar de
            // anfitrión (sin apuntar, de antes de la 0.61.0: era de quien la abre en este PC)
            var stored = ReadBackupInfo(source);
            if (info.OwnerKeyHash != null && info.OwnerKeyHash != stored?.OwnerKeyHash) {
                KeepOwnerCharacter(info);
            }

            info.OwnerKeyHash = stored?.OwnerKeyHash;
            info.OwnerName = stored?.OwnerName;
            // La partida vuelve a ser la de entonces, con la versión del juego en la que se guardó
            info.GameVersion = stored?.GameVersion;
            var worldText = SafeFile.ReadAllText(Path.Combine(source, WorldFile));
            foreach (var file in Directory.GetFiles(source, "*.json")) {
                var fileName = Path.GetFileName(file);
                // La ficha y la partida van juntas abajo: la ficha conserva el nombre, el código y el modo de ahora
                if (fileName != InfoFile && fileName != WorldFile && fileName != RestoredFile) {
                    SafeFile.Write(Path.Combine(dir, fileName), SafeFile.ReadAllText(file));
                }
            }

            var players = Path.Combine(source, PlayersFolder);
            if (Directory.Exists(players)) {
                var target = Path.Combine(dir, PlayersFolder);
                Directory.CreateDirectory(target);
                foreach (var file in Directory.GetFiles(players, "*.json")) {
                    SafeFile.Write(Path.Combine(target, Path.GetFileName(file)), SafeFile.ReadAllText(file));
                    DropTwin(info.Id, Path.GetFileNameWithoutExtension(file));
                }
            }

            // Un personaje de más tarde de quien vuelve a estar dentro de la partida lo sustituiría al abrirla
            var owner = info.OwnerKeyHash ?? OwnKeyHash();
            if (LoadCharacterByHash(info.Id, owner, out var ownerKey) != null &&
                !File.Exists(Path.Combine(players, WorldCopyPacket.HashedName(owner) + ".json")) &&
                (ownerKey == null || !File.Exists(Path.Combine(players, ownerKey + ".json")))) {
                DeleteFiles(HashedCharacterPath(info.Id, owner));
                if (ownerKey != null) {
                    DeleteFiles(CharacterPath(info.Id, ownerKey));
                }
            }

            info.PlayTime = stored?.PlayTime ?? info.PlayTime;
            info.Area = stored?.Area ?? info.Area;
            info.LastSaved = DateTime.UtcNow;
            info.IsNew = false;
            info.Revision++;
            if (!undo) {
                info.Clock = WorldClock.Tick(info.Clock, OwnKeyHash());
            }

            CommitWorld(info, worldText);
            Log.Info($"Mundo {info.Name} restaurado a la copia {backup} (lo de antes, en {previous ?? "ninguna copia"})");
            return true;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Error($"No se pudo restaurar el mundo {info.Name} a la copia {backup}: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Se acaba de escribir un personaje con ese nombre de archivo (la clave o el resumen de la clave): si el mismo jugador
    /// tenía otro guardado de la otra forma, sobra, y podría ganarle al leerlo.
    /// </summary>
    private static void DropTwin(string worldId, string name) {
        if (WorldSync.IsValidKey(name)) {
            DeleteFiles(HashedCharacterPath(worldId, KeyHash(name)));
            return;
        }

        foreach (var file in Directory.GetFiles(Path.Combine(Path.Combine(Root, worldId), PlayersFolder), "*.json")) {
            var other = Path.GetFileNameWithoutExtension(file);
            if (WorldSync.IsValidKey(other) && WorldCopyPacket.HashedName(KeyHash(other)) == name) {
                DeleteFiles(file);
            }
        }
    }

    private static CoopWorldInfo ReadBackupInfo(string folder) {
        try {
            var path = Path.Combine(folder, InfoFile);
            return File.Exists(path) ? JsonConvert.DeserializeObject<CoopWorldInfo>(SafeFile.ReadAllText(path)) : null;
        } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
            Log.Warn($"No se pudo leer la ficha de la copia {Path.GetFileName(folder)}: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Deja en <c>players/</c> el personaje que va dentro de la partida, antes de cambiarla por otra que lleva dentro el de
    /// otro jugador: si no, el suyo se perdería.
    /// </summary>
    private static void KeepOwnerCharacter(CoopWorldInfo info) {
        var data = Load(info.Id);
        if (data == null) {
            return;
        }

        var character = CharacterData.Extract(data.playerData, data.sceneData);
        CharacterData.SetSavedName(character, info.OwnerName);
        CharacterData.SetFoundItems(character, ModData.ReadOwnerItems(info.Id));
        var known = LoadCharacterByHash(info.Id, info.OwnerKeyHash, out var rawKey);
        if (WorldMerge.MostPlayed(known, character) == character) {
            SaveCharacterByHash(info.Id, info.OwnerKeyHash, rawKey, character);
        }
    }

    /// <summary>
    /// Vuelve un solo personaje (de un invitado) a como estaba en una copia; el mundo y los demás no se tocan. Antes se
    /// copia el estado actual, para poder deshacerlo. Solo desde el menú, sin el mundo abierto.
    /// </summary>
    public static bool RestoreCharacter(CoopWorldInfo info, string backup, string playerKey) {
        var source = FolderOf(info.Id, backup);
        if (source == null || !WorldSync.IsValidKey(playerKey) && !WorldCopyPacket.IsHashedName(playerKey)) {
            return false;
        }

        var file = Path.Combine(Path.Combine(source, PlayersFolder), playerKey + ".json");
        if (!File.Exists(file)) {
            return false;
        }

        try {
            var undo = Backup(info.Id, BackupKind.BeforeRestore);
            var path = CharacterPath(info.Id, playerKey);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            SafeFile.Write(path, SafeFile.ReadAllText(file));
            DropTwin(info.Id, playerKey);
            Log.Info($"Personaje {Short(playerKey)} del mundo {info.Name} restaurado a la copia {backup} " +
                     $"(lo de antes, en {undo ?? "ninguna copia"})");
            return true;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Error($"No se pudo restaurar el personaje {Short(playerKey)} a la copia {backup}: {e.Message}");
            return false;
        }
    }

    /// <summary>Principio de la clave de un personaje: para el registro, sin la clave entera.</summary>
    public static string Short(string playerKey) =>
        string.IsNullOrEmpty(playerKey) ? "?" : playerKey.Substring(0, Math.Min(6, playerKey.Length));

    public static void Delete(string id) {
        var dir = Path.Combine(Root, id);
        if (Directory.Exists(dir)) {
            Directory.Delete(dir, true);
            Log.Info($"Mundo coop borrado: {id}");
        }
    }

    /// <summary>Crea un mundo vacío (se empezará con partida nueva). Null si ya hay el máximo.</summary>
    public static CoopWorldInfo Create(string name, CoopWorldMode mode = CoopWorldMode.Classic) {
        if (List().Count(GameBuild.CanOpen) >= MaxWorlds) {
            Log.Warn($"No se crea el mundo: ya hay {MaxWorlds}");
            return null;
        }

        name = (name ?? string.Empty).Trim();
        if (name.Length == 0) {
            name = Lang.T("Mundo coop", "Coop world");
        }

        if (name.Length > 40) {
            name = name.Substring(0, 40);
        }

        var baseId = new string(name.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        // Nombres que Windows reserva para dispositivos (CON, NUL, COM1...): una copia que llega de otro PC los traería como nombre
        if (baseId.Length == 0 || IsReservedFolderName(baseId)) {
            baseId = baseId.Length == 0 ? "mundo" : baseId + "-mundo";
        }

        var id = baseId;
        for (var i = 2; Directory.Exists(Path.Combine(Root, id)); i++) {
            id = $"{baseId}-{i}";
        }

        Directory.CreateDirectory(Path.Combine(Root, id));
        var info = new CoopWorldInfo {
            Id = id, Name = name, LastSaved = DateTime.UtcNow, IsNew = true, Mode = mode, Uid = WorldSync.NewKey(),
            OwnerKeyHash = OwnKeyHash(), OwnerName = OwnName()
        };
        WriteInfo(info);
        return info;
    }

    private static bool IsReservedFolderName(string name) {
        var upper = name.ToUpperInvariant();
        return upper is "CON" or "PRN" or "AUX" or "NUL" ||
               upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)) &&
               upper[3] is >= '0' and <= '9';
    }

    /// <summary>Lee la partida de un mundo (null si es nuevo o no se pudo leer).</summary>
    public static SaveGameData Load(string id) {
        var path = Path.Combine(Path.Combine(Root, id), WorldFile);
        foreach (var candidate in SafeFile.Candidates(path)) {
            if (!File.Exists(candidate)) {
                continue;
            }

            try {
                var data = JsonConvert.DeserializeObject<SaveGameData>(SafeFile.ReadAllText(candidate), SaveSettings);
                if (data?.playerData != null && data.sceneData != null) {
                    if (candidate != path) {
                        Log.Warn($"El mundo {id} estaba dañado: se cargó {Path.GetFileName(candidate)}");
                    }

                    return data;
                }

                Log.Warn($"El guardado {Path.GetFileName(candidate)} del mundo {id} está vacío");
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                Log.Warn($"No se pudo leer {Path.GetFileName(candidate)} del mundo {id}: {e.Message}");
            }
        }

        return null;
    }

    /// <summary>Guarda la partida de un mundo (el guardado anterior queda como copia).</summary>
    /// <param name="ownerChanged">
    /// El personaje de dentro pasa a ser de otro jugador: la partida y la ficha se guardan como una sola cosa (ver
    /// <see cref="CommitWorld"/>).
    /// </param>
    /// <param name="background">
    /// La partida se copia y se pasa a texto y a archivos en otro hilo, detrás de lo que ya haya en la cola (ver <see cref="WriteLater"/>): jugando, el
    /// disco paraba el juego en cada guardado. Quien abre, cambia o cierra un mundo espera antes a que acabe.
    /// </param>
    public static void Save(CoopWorldInfo info, SaveGameData data, bool ownerChanged = false, bool background = false) {
        var dir = Path.Combine(Root, info.Id);
        Directory.CreateDirectory(dir);
        var later = background && !ownerChanged;
        var step = Util.FrameCost.Now;
        var snapshot = later ? SaveSnapshot.Take(data.playerData, data.sceneData) : null;
        step = Util.FrameCost.Step("copiar la partida", step);
        var text = later ? null : ToText(data);
        if (!ownerChanged && !background) {
            SafeFile.Write(Path.Combine(dir, WorldFile), text);
        }

        info.PlayTime = data.playerData.playTime;
        info.Area = data.playerData.mapZone.ToString();
        info.LastSaved = DateTime.UtcNow;
        info.GameVersion = GameBuild.Current;
        info.IsNew = false;
        info.Revision++;
        info.Clock = WorldClock.Tick(WorldClock.Union(info.Clock, info.MergedClock), OwnKeyHash());
        info.MergedClock = null;
        // Alma de Acero: el juego guarda la muerte de verdad con permadeathMode = 2 antes de llevar a su pantalla final
        if (data.playerData.permadeathMode == 2 && !info.Lost) {
            info.Lost = true;
            Log.Info($"Mundo de Alma de Acero perdido: {info.Name}");
        }

        if (ownerChanged) {
            CommitWorld(info, text);
        } else if (background) {
            // La ficha, ya en texto: el otro hilo no toca el objeto del mundo
            WriteLater(info.Id, info.Name, () => ToText(snapshot), InfoText(info));
            Util.FrameCost.Step("ficha del mundo", step);
        } else {
            WriteInfo(info);
        }
    }

    /// <summary>
    /// Pasa por todo el camino de guardar con una partida vacía que se tira: la primera vez se miran por dentro cientos de
    /// campos, y ese primer guardado paraba el juego unos 13 ms. Llamar en otro hilo.
    /// </summary>
    internal static void Prewarm() {
        var playerData = (PlayerData) Activator.CreateInstance(typeof(PlayerData), true);
        var sceneData = (SceneData) Activator.CreateInstance(typeof(SceneData), true);
        ToText(SaveSnapshot.Take(playerData, sceneData));
        var clock = WorldClock.Tick(new Dictionary<string, long>(), OwnKeyHash());
        InfoText(new CoopWorldInfo { Id = "x", Name = "x", Clock = clock, BaseClock = clock });
        WorldSync.Compress(CharacterData.Extract(playerData, sceneData).ToString(Formatting.None));
        CharacterData.CreateNew(playerData);
    }

    /// <summary>La partida como se guarda en el disco y como viaja a quien entra.</summary>
    internal static string ToText(SaveGameData data) => JsonConvert.SerializeObject(data, Formatting.None, SaveSettings);

    /// <summary>
    /// Resumen de una clave de jugador (ver <see cref="WorldCopyPacket.KeyHash"/>): el nombre con el que viaja su personaje
    /// en una copia del mundo, sin la clave.
    /// </summary>
    public static string KeyHash(string key) => WorldCopyPacket.KeyHash(key);

    /// <summary>Resumen de la clave de este PC.</summary>
    public static string OwnKeyHash() => KeyHash(HKMultiplayerMod.Settings.PlayerKey ?? string.Empty);

    /// <summary>Nombre de este jugador, limpio, para la ficha de los mundos.</summary>
    public static string OwnName() => WorldCopyPacket.CleanText(HKMultiplayerMod.Settings.PlayerName, WorldCopyPacket.MaxNameLength);

    /// <summary>
    /// Personaje guardado de un jugador en este mundo (null si es la primera vez): el de su clave o, si el mundo llegó como
    /// copia de otro anfitrión, el guardado con el resumen de su clave.
    /// </summary>
    public static Newtonsoft.Json.Linq.JObject LoadCharacter(string worldId, string playerKey) =>
        ReadCharacterFile(CharacterPath(worldId, playerKey), playerKey) ??
        ReadCharacterFile(HashedCharacterPath(worldId, KeyHash(playerKey)), playerKey);

    private static Newtonsoft.Json.Linq.JObject ReadCharacterFile(string path, string playerKey) {
        // El anterior (.bak) si el último no está o no se puede leer: el juego pudo cerrarse justo al guardarlo
        foreach (var candidate in SafeFile.Candidates(path)) {
            try {
                if (File.Exists(candidate)) {
                    var character = Newtonsoft.Json.Linq.JObject.Parse(SafeFile.ReadAllText(candidate));
                    if (candidate != path) {
                        Log.Warn($"El personaje {Short(playerKey)} estaba dañado o faltaba: se cargó {Path.GetFileName(candidate)}");
                    }

                    return character;
                }
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                Log.Warn($"No se pudo leer el personaje {Short(playerKey)} ({Path.GetFileName(candidate)}): {e.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// Como el mundo: se escribe aparte y el anterior queda como <c>.bak</c>. Antes se borraba el anterior y luego se
    /// movía el nuevo: si el juego se cerraba entre medias, el invitado se quedaba sin personaje y empezaba uno nuevo. Si
    /// había uno guardado con el resumen de su clave (mundo recibido como copia), se borra: este es el más nuevo.
    /// </summary>
    public static void SaveCharacter(string worldId, string playerKey, Newtonsoft.Json.Linq.JObject character) {
        var path = CharacterPath(worldId, playerKey);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.Write(path, character.ToString(Formatting.None));
        DeleteFiles(HashedCharacterPath(worldId, KeyHash(playerKey)));
    }

    /// <summary>Guarda un personaje con el resumen de la clave de su dueño (<c>players/h-&lt;hash&gt;.json</c>).</summary>
    public static void SaveHashedCharacter(string worldId, string hash, Newtonsoft.Json.Linq.JObject character) {
        var path = HashedCharacterPath(worldId, hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.Write(path, character.ToString(Formatting.None));
    }

    /// <summary>Borra el personaje de un jugador del mundo, tanto el guardado con su clave como con su resumen.</summary>
    public static void DeleteCharacter(string worldId, string playerKey) {
        DeleteFiles(CharacterPath(worldId, playerKey));
        DeleteFiles(HashedCharacterPath(worldId, KeyHash(playerKey)));
    }

    /// <summary>Borra un archivo guardado con <see cref="SafeFile"/> junto con su copia y su temporal.</summary>
    private static void DeleteFiles(string path) {
        foreach (var candidate in SafeFile.Candidates(path)) {
            if (File.Exists(candidate)) {
                File.Delete(candidate);
            }
        }
    }

    /// <summary>Cuántos personajes hay guardados en un mundo (0 si no se puede leer la carpeta).</summary>
    public static int CharacterCount(string worldId) {
        try {
            var players = Path.Combine(Path.Combine(Root, worldId), "players");
            return Directory.Exists(players) ? Directory.GetFiles(players, "*.json").Length : 0;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return 0;
        }
    }

    /// <summary>La clave ya viene validada (solo hexadecimal): no puede salirse de la carpeta del mundo.</summary>
    private static string CharacterPath(string worldId, string playerKey) =>
        Path.Combine(Path.Combine(Path.Combine(Root, worldId), PlayersFolder), playerKey + ".json");

    private static string HashedCharacterPath(string worldId, string hash) =>
        Path.Combine(Path.Combine(Path.Combine(Root, worldId), PlayersFolder), WorldCopyPacket.HashedName(hash) + ".json");

    /// <summary>Guarda los datos de la lista del mundo (p. ej. su código nuevo) sin tocar la partida.</summary>
    public static void UpdateInfo(CoopWorldInfo info) => WriteInfo(info);

    /// <summary>Como la partida, con copia: antes se escribía encima y un apagón la dejaba vacía (issue #19).</summary>
    private static void WriteInfo(CoopWorldInfo info) {
        SafeFile.Write(Path.Combine(Path.Combine(Root, info.Id), InfoFile), InfoText(info));
    }

    private static string InfoText(CoopWorldInfo info) => JsonConvert.SerializeObject(info, Formatting.Indented);
}
