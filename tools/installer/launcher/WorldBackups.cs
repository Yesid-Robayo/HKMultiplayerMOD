using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using static HKMultiplayer.Setup.Lang;

namespace HKMultiplayer.Setup;

/// <summary>Por qué se hizo una copia de los mundos (va al final de su nombre de carpeta).</summary>
internal enum BackupOrigin {
    /// <summary>La pidió el jugador: no se borra nunca sola.</summary>
    Manual,

    /// <summary>Al instalar o actualizar.</summary>
    Auto,

    /// <summary>Lo que había justo antes de restaurar otra copia.</summary>
    BeforeRestore
}

/// <summary>Un mundo coop, con lo que se enseña de él.</summary>
internal sealed class WorldSummary {
    /// <summary>Nombre de su carpeta.</summary>
    internal string Id;

    internal string Name;

    /// <summary>Tiempo jugado, en segundos.</summary>
    internal double PlayTime;

    /// <summary>Último guardado (hora de este PC); null si la ficha no se puede leer.</summary>
    internal DateTime? LastSaved;
}

/// <summary>Una copia de los mundos.</summary>
internal sealed class WorldBackup {
    /// <summary>Nombre de su carpeta.</summary>
    internal string Name;

    /// <summary>Cuándo se hizo (hora de este PC).</summary>
    internal DateTime Date;

    internal BackupOrigin Origin;
    internal List<WorldSummary> Worlds;
}

/// <summary>Cómo acabó una restauración.</summary>
internal sealed class RestoreResult {
    internal readonly List<string> Restored = new();

    /// <summary>Mundos que no se pudieron restaurar (se quedan como estaban), con el motivo.</summary>
    internal readonly List<string> Failed = new();

    /// <summary>Copia hecha antes de restaurar; null si no había ningún mundo.</summary>
    internal string PreviousBackup;
}

/// <summary>
/// Copias de los mundos coop y su restauración. Los mundos están en &lt;datos del juego&gt;\HKMultiplayer\Mundos y las copias,
/// al lado, en &lt;datos del juego&gt;\HKMultiplayer\Copias de mundos\&lt;fecha y hora&gt;[_tipo]\&lt;mundo&gt;\, como carpetas
/// normales. Cada mundo se copia entero menos su subcarpeta Copias (las copias que hace el propio mod). Una copia solo
/// aparece cuando está completa y comprobada, y nunca se siguen enlaces simbólicos ni puntos de unión.
/// </summary>
internal sealed class WorldBackups {
    /// <summary>Máximo de mundos coop, el mismo que en el mod.</summary>
    internal const int MaxWorlds = 4;

    /// <summary>Cuántas copias automáticas y de antes de restaurar se guardan (de cada tipo).</summary>
    private const int KeptBackups = 5;

    private const string InfoFile = "info.json";
    private const string WorldFile = "world.json";

    /// <summary>Copias propias del mod dentro de cada mundo.</summary>
    private const string ModBackupFolder = "Copias";

    /// <summary>Marca para el mod: este mundo se restauró desde el instalador.</summary>
    private const string RestoredFile = "restored.json";

    private const string DateFormat = "yyyy-MM-dd_HH-mm-ss";
    private const string TempSuffix = ".tmp";
    private const string NewSuffix = ".nuevo";
    private const string OldSuffix = ".anterior";

    private static readonly Regex BackupName = new(@"^(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})(_auto|_antes-de-restaurar)?\z");

    private readonly IOutput _output;
    private readonly string _worlds;

    /// <summary>Carpeta temporal de la restauración: fuera de Mundos, para que el mod no la tome por un mundo.</summary>
    private readonly string _staging;

    internal WorldBackups(string dataDir, IOutput output) {
        _output = output;
        var root = Path.Combine(dataDir, GameFiles.ModName);
        _worlds = Path.Combine(root, "Mundos");
        _staging = Path.Combine(root, "Restaurando");
        BackupsRoot = Path.Combine(root, "Copias de mundos");
    }

    /// <summary>Carpeta de las copias.</summary>
    internal string BackupsRoot { get; }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Carpeta de datos de Hollow Knight de este usuario (en AppData\LocalLow).</summary>
    internal static string DefaultDataDir() {
        var localLow = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16");
        var result = SHGetKnownFolderPath(ref localLow, 0, IntPtr.Zero, out var pointer);
        try {
            if (result != 0) {
                throw new SetupException(L("Windows no dio la carpeta de datos del juego.", "Windows did not give the game data folder."));
            }

            return Path.Combine(Marshal.PtrToStringUni(pointer)!, @"Team Cherry\Hollow Knight");
        } finally {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    /// <summary>
    /// Los datos son del usuario y no de una carpeta del juego: no puede haber ningún Hollow Knight abierto, venga de donde
    /// venga.
    /// </summary>
    private static void AssertNoGameRunning() {
        var processes = Process.GetProcessesByName("hollow_knight");
        foreach (var process in processes) {
            process.Dispose();
        }

        if (processes.Length > 0) {
            throw new SetupException(L("Hollow Knight está abierto. Ciérralo y vuelve a intentarlo.",
                "Hollow Knight is running. Close it and try again."));
        }
    }

    /// <summary>Mensaje de un error con los mundos para el jugador.</summary>
    internal static string ErrorText(Exception error) {
        if (error is IOException && (error.HResult & 0xFFFF) is 32 or 33) {
            return L($"Un archivo de los mundos está en uso. ({error.Message})", $"A world file is in use. ({error.Message})");
        }

        return error.Message;
    }

    // =====================================================================================================
    // Listas
    // =====================================================================================================

    internal List<WorldSummary> ListWorlds() => ReadWorlds(_worlds);

    /// <summary>Las copias completas, de la más nueva a la más vieja.</summary>
    internal List<WorldBackup> ListBackups() {
        var backups = new List<WorldBackup>();
        foreach (var dir in Folders(BackupsRoot)) {
            var name = Path.GetFileName(dir);
            var match = BackupName.Match(name);
            if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value, DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date)) {
                continue;
            }

            var worlds = ReadWorlds(dir);
            if (worlds.Count > 0) {
                backups.Add(new WorldBackup { Name = name, Date = date, Origin = OriginOf(match.Groups[2].Value), Worlds = worlds });
            }
        }

        return backups.OrderByDescending(backup => backup.Name, StringComparer.Ordinal).ToList();
    }

    private static List<WorldSummary> ReadWorlds(string root) =>
        Folders(root).Where(IsWorld).Select(ReadSummary)
            .OrderByDescending(world => world.LastSaved ?? DateTime.MinValue).ToList();

    /// <summary>Subcarpetas de verdad (los enlaces se saltan).</summary>
    private static IEnumerable<string> Folders(string root) =>
        Directory.Exists(root) ? Directory.GetDirectories(root).Where(dir => !IsLink(dir)) : Enumerable.Empty<string>();

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    /// <summary>El último guardado, su copia anterior y el temporal que pudo quedar (como los lee el mod).</summary>
    private static string[] Candidates(string path) => new[] { path, path + ".bak", path + TempSuffix };

    private static bool IsWorld(string dir) =>
        Candidates(Path.Combine(dir, InfoFile)).Concat(Candidates(Path.Combine(dir, WorldFile))).Any(File.Exists);

    private static Dictionary<string, object> ReadJson(string path) {
        try {
            return File.Exists(path)
                ? new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>
                : null;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
                                       InvalidOperationException) {
            return null;
        }
    }

    private static Dictionary<string, object> ReadInfo(string dir) =>
        Candidates(Path.Combine(dir, InfoFile)).Select(ReadJson).FirstOrDefault(info => info != null);

    private static WorldSummary ReadSummary(string dir) {
        var world = new WorldSummary { Id = Path.GetFileName(dir), Name = Path.GetFileName(dir) };
        var info = ReadInfo(dir);
        if (info == null) {
            return world;
        }

        if (info.TryGetValue("Name", out var name) && name is string text && text.Trim().Length > 0) {
            // En una línea: va en listas y preguntas
            world.Name = Regex.Replace(text, @"\p{C}+", " ").Trim();
        }

        if (info.TryGetValue("PlayTime", out var time) && time is int or long or decimal or double) {
            world.PlayTime = Convert.ToDouble(time, CultureInfo.InvariantCulture);
        }

        if (info.TryGetValue("LastSaved", out var saved) && saved is string date &&
            DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)) {
            world.LastSaved = parsed.ToLocalTime();
        }

        return world;
    }

    // =====================================================================================================
    // Hacer copias
    // =====================================================================================================

    /// <summary>Copia todos los mundos que hay. Devuelve el nombre de la copia, o null si no hay ningún mundo.</summary>
    internal string Backup(BackupOrigin origin) {
        AssertNoGameRunning();
        Recover();
        var name = CreateBackup(origin);
        if (name != null) {
            Prune(origin, name);
        }

        return name;
    }

    /// <summary>
    /// La copia de al instalar o actualizar: solo si hay mundos y alguno cambió desde la última copia, de cualquier tipo.
    /// Devuelve su nombre, o null si no hizo falta.
    /// </summary>
    internal string AutoBackup() {
        var worlds = ListWorlds();
        if (worlds.Count == 0) {
            return null;
        }

        var last = ListBackups().FirstOrDefault();
        if (last != null && worlds.All(world => SameContent(Path.Combine(_worlds, world.Id),
                Path.Combine(Path.Combine(BackupsRoot, last.Name), world.Id)))) {
            return null;
        }

        return Backup(BackupOrigin.Auto);
    }

    private static bool SameContent(string world, string copy) {
        if (!Directory.Exists(copy)) {
            return false;
        }

        var files = Files(world);
        return files.SetEquals(Files(copy)) &&
               files.All(file => SameFile(Path.Combine(world, file), Path.Combine(copy, file)));
    }

    private static bool SameFile(string a, string b) =>
        new FileInfo(a).Length == new FileInfo(b).Length && GameFiles.Sha256(a) == GameFiles.Sha256(b);

    /// <summary>Archivos de un mundo (rutas relativas), sin la subcarpeta Copias ni nada que haya tras un enlace.</summary>
    private static HashSet<string> Files(string world) {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Walk(world, string.Empty, files, null);
        return files;
    }

    private static void Walk(string root, string relative, ICollection<string> files, ICollection<string> folders) {
        var dir = Path.Combine(root, relative);
        foreach (var file in Directory.GetFiles(dir)) {
            if (!IsLink(file)) {
                files.Add(Path.Combine(relative, Path.GetFileName(file)));
            }
        }

        foreach (var child in Folders(dir)) {
            var name = Path.GetFileName(child);
            if (relative.Length == 0 && string.Equals(name, ModBackupFolder, StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            var path = Path.Combine(relative, name);
            folders?.Add(path);
            Walk(root, path, files, folders);
        }
    }

    /// <summary>Copia un mundo (sin su subcarpeta Copias) y comprueba cada archivo copiado.</summary>
    private static void CopyWorld(string source, string target) {
        var files = new List<string>();
        var folders = new List<string>();
        Walk(source, string.Empty, files, folders);
        Directory.CreateDirectory(target);
        foreach (var folder in folders) {
            Directory.CreateDirectory(Path.Combine(target, folder));
        }

        foreach (var file in files) {
            var from = Path.Combine(source, file);
            var to = Path.Combine(target, file);
            File.Copy(from, to, false);
            if (!SameFile(from, to)) {
                throw new SetupException(L($"No se copió bien: {file}", $"Not copied correctly: {file}"));
            }
        }
    }

    /// <summary>Se escribe en una carpeta .tmp y se renombra al final: una copia a medias nunca aparece en la lista.</summary>
    private string CreateBackup(BackupOrigin origin) {
        var worlds = ListWorlds();
        if (worlds.Count == 0) {
            return null;
        }

        // Dos en el mismo segundo: la segunda toma el siguiente, así el nombre sigue teniendo su formato y el orden. Nunca
        // uno anterior a la última: el de una copia recién borrada quedaría libre y la nueva pasaría por la más vieja
        var date = DateTime.Now;
        var last = ListBackups().FirstOrDefault()?.Date;
        if (last >= date.AddSeconds(-1) && last < date.AddMinutes(1)) {
            date = last.Value.AddSeconds(1);
        }

        while (IsTaken(date.ToString(DateFormat, CultureInfo.InvariantCulture))) {
            date = date.AddSeconds(1);
        }

        var name = date.ToString(DateFormat, CultureInfo.InvariantCulture) + Suffix(origin);
        var target = Path.Combine(BackupsRoot, name);
        var temp = target + TempSuffix;
        try {
            Directory.CreateDirectory(temp);
            foreach (var world in worlds) {
                CopyWorld(Path.Combine(_worlds, world.Id), Path.Combine(temp, world.Id));
            }

            MoveFolder(temp, target);
        } catch {
            TryDelete(temp);
            throw;
        }

        return name;
    }

    private bool IsTaken(string stamp) =>
        new[] { BackupOrigin.Manual, BackupOrigin.Auto, BackupOrigin.BeforeRestore }.Select(origin =>
            Path.Combine(BackupsRoot, stamp + Suffix(origin))).Any(path => GameFiles.Exists(path) || GameFiles.Exists(path + TempSuffix));

    private static string Suffix(BackupOrigin origin) => origin switch {
        BackupOrigin.Auto => "_auto",
        BackupOrigin.BeforeRestore => "_antes-de-restaurar",
        _ => string.Empty
    };

    private static BackupOrigin OriginOf(string suffix) => suffix switch {
        "_auto" => BackupOrigin.Auto,
        "_antes-de-restaurar" => BackupOrigin.BeforeRestore,
        _ => BackupOrigin.Manual
    };

    /// <summary>
    /// De las automáticas y las de antes de restaurar quedan las últimas; las hechas a mano no se borran. Solo se borran
    /// carpetas con el nombre exacto de una copia.
    /// </summary>
    private void Prune(BackupOrigin origin, string keep) {
        if (origin == BackupOrigin.Manual) {
            return;
        }

        var old = Folders(BackupsRoot).Select(Path.GetFileName)
            .Where(name => BackupName.Match(name) is { Success: true } match && match.Groups[2].Value == Suffix(origin))
            .OrderByDescending(name => name, StringComparer.Ordinal).Skip(KeptBackups);
        foreach (var name in old.Where(name => name != keep).ToList()) {
            TryDelete(Path.Combine(BackupsRoot, name));
        }
    }

    /// <summary>
    /// Renombra una carpeta. Recién escrita, Windows puede tenerla ocupada un momento (el antivirus o el indexador mirando
    /// sus archivos) y deniega el acceso: se reintenta un par de segundos antes de darlo por fallado.
    /// </summary>
    private static void MoveFolder(string from, string to) {
        for (var attempt = 1;; attempt++) {
            try {
                Directory.Move(from, to);
                return;
            } catch (Exception e) when (attempt < 20 && e is IOException or UnauthorizedAccessException) {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Borra una carpeta sin seguir enlaces: de un enlace solo se quita el enlace.</summary>
    private static void DeleteTree(string path) {
        if (!Directory.Exists(path)) {
            return;
        }

        if (!IsLink(path)) {
            foreach (var file in Directory.GetFiles(path)) {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            foreach (var child in Directory.GetDirectories(path)) {
                DeleteTree(child);
            }
        }

        Directory.Delete(path, false);
    }

    private void TryDelete(string path) {
        try {
            DeleteTree(path);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            _output.Write(LogKind.Warn, L($"No se pudo borrar {Path.GetFileName(path)}: {e.Message}",
                $"Could not delete {Path.GetFileName(path)}: {e.Message}"));
        }
    }

    // =====================================================================================================
    // Restaurar
    // =====================================================================================================

    /// <summary>
    /// Vuelve los mundos elegidos de una copia; los demás no se tocan. Antes se copia lo que hay. Cada mundo se prepara
    /// aparte y se cambia con un renombrado: si algo falla, ese mundo se queda como estaba.
    /// </summary>
    internal RestoreResult Restore(string backupName, ICollection<string> ids) {
        AssertNoGameRunning();
        Recover();
        // Solo nombres de las listas: nunca una ruta que venga de fuera
        var backup = ListBackups().FirstOrDefault(item => item.Name == backupName) ??
                     throw new SetupException(L($"No hay ninguna copia llamada '{backupName}'.",
                         $"There is no backup named '{backupName}'."));
        var selected = new List<WorldSummary>();
        foreach (var id in ids) {
            selected.Add(backup.Worlds.FirstOrDefault(world => string.Equals(world.Id, id, StringComparison.OrdinalIgnoreCase)) ??
                         throw new SetupException(L($"Esa copia no tiene el mundo '{id}'.", $"That backup has no world '{id}'.")));
        }

        if (selected.Count == 0) {
            throw new SetupException(L("No se marcó ningún mundo.", "No world was selected."));
        }

        var current = ListWorlds();
        var added = selected.Count(world => current.All(item => !string.Equals(item.Id, world.Id, StringComparison.OrdinalIgnoreCase)));
        if (added > 0 && current.Count + added > MaxWorlds) {
            throw new SetupException(L(
                $"El juego admite {MaxWorlds} mundos coop y quedarían {current.Count + added}. Borra alguno desde el menú Multijugador o restaura menos. No se cambió nada.",
                $"The game holds {MaxWorlds} coop worlds and there would be {current.Count + added}. Delete one in the Multiplayer menu or restore fewer. Nothing was changed."));
        }

        var result = new RestoreResult { PreviousBackup = CreateBackup(BackupOrigin.BeforeRestore) };
        var source = Path.Combine(BackupsRoot, backup.Name);
        foreach (var world in selected) {
            try {
                RestoreWorld(Path.Combine(source, world.Id), world.Id);
                result.Restored.Add(world.Name);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or SetupException) {
                result.Failed.Add($"{world.Name}: {ErrorText(e)}");
            }
        }

        // La copia recién usada no se borra aunque sea la más vieja
        if (result.PreviousBackup != null) {
            Prune(BackupOrigin.BeforeRestore, backup.Name);
        }

        RemoveEmptyStaging();
        return result;
    }

    private void RestoreWorld(string source, string id) {
        var target = Path.Combine(_worlds, id);
        var fresh = Path.Combine(_staging, id + NewSuffix);
        var old = Path.Combine(_staging, id + OldSuffix);
        var existed = Directory.Exists(target);
        if (existed && IsLink(target)) {
            throw new SetupException(L("la carpeta del mundo es un enlace y no se toca.",
                "the world folder is a link and is left alone."));
        }

        if (Directory.Exists(old)) {
            throw new SetupException(L($"quedó una restauración a medias en {old}.", $"a half-done restore is left in {old}."));
        }

        try {
            DeleteTree(fresh);
            Directory.CreateDirectory(_staging);
            CopyWorld(source, fresh);
            WriteMark(fresh, existed ? target : null);
            Directory.CreateDirectory(_worlds);
            if (existed) {
                MoveFolder(target, old);
            }

            var placed = false;
            try {
                MoveFolder(fresh, target);
                placed = true;
                // Las copias que hizo el mod de este mundo se quedan con él
                var kept = Path.Combine(old, ModBackupFolder);
                if (existed && Directory.Exists(kept)) {
                    MoveFolder(kept, Path.Combine(target, ModBackupFolder));
                }
            } catch {
                if (placed) {
                    MoveFolder(target, fresh);
                }

                if (existed) {
                    MoveFolder(old, target);
                }

                throw;
            }
        } catch {
            TryDelete(fresh);
            throw;
        }

        TryDelete(old);
    }

    /// <summary>
    /// La marca para el mod: el Clock que tenía el mundo que había, para que la copia de un invitado no se tome por más
    /// nueva que lo restaurado. Se suman las marcas que el mod aún no había aplicado (la del mundo que había y la que
    /// trajera la copia).
    /// </summary>
    private static void WriteMark(string fresh, string previous) {
        var clock = new Dictionary<string, long>(StringComparer.Ordinal);
        Merge(clock, ReadJson(Path.Combine(fresh, RestoredFile)));
        if (previous != null) {
            Merge(clock, ReadInfo(previous));
            Merge(clock, ReadJson(Path.Combine(previous, RestoredFile)));
        }

        File.WriteAllText(Path.Combine(fresh, RestoredFile),
            new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "Clock", clock } }), new UTF8Encoding(false));
    }

    private static void Merge(Dictionary<string, long> clock, Dictionary<string, object> json) {
        if (json == null || !json.TryGetValue("Clock", out var value) || value is not Dictionary<string, object> entries) {
            return;
        }

        foreach (var entry in entries) {
            if (entry.Value is int or long) {
                var count = Convert.ToInt64(entry.Value, CultureInfo.InvariantCulture);
                if (!clock.TryGetValue(entry.Key, out var known) || known < count) {
                    clock[entry.Key] = count;
                }
            }
        }
    }

    /// <summary>
    /// Una restauración cortada de golpe (se cerró el instalador o se fue la luz) deja el mundo de antes en la carpeta
    /// temporal: vuelve a su sitio si no llegó el nuevo, o se termina de cambiar. Nunca con el juego abierto.
    /// </summary>
    internal void Recover() {
        AssertNoGameRunning();
        // Una copia que se cortó a medias no sirve y no sale en la lista
        foreach (var dir in Folders(BackupsRoot).Where(dir => dir.EndsWith(TempSuffix, StringComparison.Ordinal)).ToList()) {
            var copy = Path.GetFileName(dir);
            if (BackupName.IsMatch(copy.Substring(0, copy.Length - TempSuffix.Length))) {
                TryDelete(dir);
            }
        }

        foreach (var old in Folders(_staging).Where(dir => dir.EndsWith(OldSuffix, StringComparison.Ordinal)).ToList()) {
            var name = Path.GetFileName(old);
            var id = name.Substring(0, name.Length - OldSuffix.Length);
            var target = Path.Combine(_worlds, id);
            try {
                if (!Directory.Exists(target)) {
                    Directory.CreateDirectory(_worlds);
                    MoveFolder(old, target);
                    _output.Write(LogKind.Warn, L($"Una restauración se quedó a medias: el mundo {id} vuelve como estaba.",
                        $"A restore was interrupted: the world {id} is back as it was."));
                    continue;
                }

                var kept = Path.Combine(old, ModBackupFolder);
                var keptTarget = Path.Combine(target, ModBackupFolder);
                if (Directory.Exists(kept) && !Directory.Exists(keptTarget)) {
                    MoveFolder(kept, keptTarget);
                }

                if (!Directory.Exists(kept)) {
                    DeleteTree(old);
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                _output.Write(LogKind.Warn, L($"No se pudo terminar una restauración a medias del mundo {id}: {e.Message}",
                    $"Could not finish an interrupted restore of the world {id}: {e.Message}"));
            }
        }

        RemoveEmptyStaging();
    }

    private void RemoveEmptyStaging() {
        try {
            if (Directory.Exists(_staging) && !Directory.EnumerateFileSystemEntries(_staging).Any()) {
                Directory.Delete(_staging);
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
        }
    }
}
