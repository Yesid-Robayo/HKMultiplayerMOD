using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HKMultiplayer.Net;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using UnityEngine;
using UnityEngine.Networking;

namespace HKMultiplayer.Game;

/// <summary>
/// Actualizar desde el juego (botón de Multijugador): baja solo los archivos que cambiaron, del mod y de la Modding API,
/// no el paquete entero.
/// <list type="bullet">
/// <item>Cada versión publica un manifiesto por sistema (<c>HKMultiplayer-update-windows.json</c>...) con la versión, la
/// del juego para la que es, cada archivo publicado con su tamaño y su SHA-256, y dónde va cada archivo instalado; y su
/// firma Ed25519 (<c>.sig</c>). Solo se acepta firmado con la clave cuya parte pública va aquí: un archivo cambiado en la
/// descarga o colado en una versión no se instala.</item>
/// <item>Solo se cambian archivos <c>.dll</c>, <c>.pdb</c> y <c>.xml</c> de la carpeta <c>Managed</c> del juego (la Modding
/// API) y de la del mod; nada fuera de ellas ni de otros mods.</item>
/// <item>La compilación para Hollow Knight 1.5.78 tiene su propio manifiesto (<c>HKMultiplayer-update-windows-1.5.78.json</c>), que
/// solo lleva la carpeta del mod: la Modding API de ahí es de todos los mods del jugador y no se cambia.</item>
/// <item>Si la versión nueva es para otra versión de Hollow Knight, no se toca nada: se ofrece el instalador.</item>
/// <item>Nada se ejecuta: los archivos nuevos se dejan en su sitio (el actual se aparta con otro nombre, que el sistema deja
/// aunque esté cargado) y el juego los carga al abrirse otra vez. Lo apartado se borra en el siguiente arranque.</item>
/// <item>Si algo falla a mitad, o un antivirus se lleva un archivo descargado, se deshace todo y el juego sigue con la
/// versión que tenía.</item>
/// </list>
/// Nunca empieza solo: solo con el botón.
/// </summary>
internal static class Updater {
    public enum Stage {
        /// <summary>Sin empezar (o no hay nada que instalar desde el juego).</summary>
        Idle,

        Downloading,

        /// <summary>Instalada: se usa al volver a abrir el juego.</summary>
        Ready,

        /// <summary>Esa versión es para otra versión del juego: con el instalador.</summary>
        NeedsInstaller,

        Failed
    }

    /// <summary>Clave pública Ed25519 de las actualizaciones (la privada nunca sale del PC donde se firman las versiones).</summary>
    private const string PublicKey = "AuI0zUy2UEei98BwlgBSw6v0C49fR4Rnh3EsC4/duPw=";

    /// <summary>Archivo junto al mod con la revisión de la Modding API instalada (lo ponen el paquete y la actualización).</summary>
    public const string ApiMarker = "HKMultiplayer.api";

    /// <summary>La carpeta del mod, relativa a <c>Managed</c>, en las rutas del manifiesto.</summary>
    private const string ModPrefix = "Mods/HKMultiplayer/";

    /// <summary>Lo único que puede cambiar una actualización: ensamblados, sus símbolos y su documentación.</summary>
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".dll", ".pdb", ".xml" };

    private const int MaxManifestBytes = 256 * 1024;
    private const long MaxAssetBytes = 64L * 1024 * 1024;
    private const long MaxTotalBytes = 160L * 1024 * 1024;
    private const int MaxFiles = 128;
    private const int TimeoutSeconds = 120;

    /// <summary>Lo apartado al actualizar: <c>Assembly-CSharp.dll.hkmp-old-&lt;hora&gt;</c> (nadie carga esos nombres).</summary>
    private const string OldTag = ".hkmp-old-";

    private const string NewSuffix = ".hkmp-new";

    /// <summary>Lo que la versión nueva ya no usa (<c>Viejo.dll.hkmp-gone-&lt;hora&gt;</c>): al arrancar se borra siempre, no se
    /// devuelve aunque falte el original.</summary>
    private const string RetiredTag = ".hkmp-gone-";

    /// <summary>Lo que llevan en el nombre todos los archivos temporales del actualizador.</summary>
    private const string OwnMark = ".hkmp-";

    /// <summary>Lista de cambios del instalador de Windows (relativa a la carpeta del juego): lo que añade una actualización
    /// se apunta ahí para que desinstalar lo quite.</summary>
    private const string InstallerManifest = "HKMultiplayer-backup/manifest.txt";

    public static Stage Current { get; private set; } = Stage.Idle;

    /// <summary>De 0 a 1 mientras descarga.</summary>
    public static float Progress { get; private set; }

    /// <summary>Por qué falló (para el jugador), si falló.</summary>
    public static string Error { get; private set; }

    /// <summary>La versión que se está instalando o ya quedó instalada.</summary>
    public static string TargetVersion { get; private set; }

    public static event Action Changed;

    /// <summary>
    /// Nombre del sistema en los archivos publicados, con la versión del juego si no es la de siempre; null si no hay paquete
    /// para este sistema.
    /// </summary>
    private static string Platform => SystemName is { } system ? system + EditionSuffix(NetConstants.GameLine) : null;

    private static string SystemName => Application.platform switch {
        RuntimePlatform.WindowsPlayer => "windows",
        RuntimePlatform.OSXPlayer => "macos",
        RuntimePlatform.LinuxPlayer => "linux",
        _ => null
    };

    /// <summary>Lo que se añade al sistema según para qué versión del juego es la compilación (<see cref="NetConstants.GameLine"/>).</summary>
    private static string EditionSuffix(int gameLine) => gameLine == 0 ? string.Empty : "-1.5.78";

    private static string ManifestName => $"HKMultiplayer-update-{Platform}.json";

    /// <summary>Si la versión nueva publicada se puede instalar desde el juego (trae manifiesto y firma para este sistema).</summary>
    public static bool Available =>
        PublicKey.Length == 44 && UpdateCheck.NewerAvailable && Platform != null && UpdateCheck.LatestAssets.ContainsKey(ManifestName) &&
        UpdateCheck.LatestAssets.ContainsKey(ManifestName + ".sig");

    /// <summary>Carpeta del mod (la del HKMultiplayer.dll cargado).</summary>
    private static string ModFolder => Path.GetDirectoryName(typeof(HKMultiplayerMod).Assembly.Location);

    /// <summary>La carpeta <c>Managed</c> del juego (dos por encima de la del mod), o null si el mod no está donde lo pone el
    /// instalador.</summary>
    private static string ManagedFolder {
        get {
            var mod = ModFolder;
            if (string.IsNullOrEmpty(mod)) {
                return null;
            }

            var mods = Path.GetDirectoryName(mod);
            var managed = mods == null ? null : Path.GetDirectoryName(mods);
            return managed != null && Path.GetFileName(mod).Equals("HKMultiplayer", StringComparison.OrdinalIgnoreCase) &&
                   Path.GetFileName(mods).Equals("Mods", StringComparison.OrdinalIgnoreCase) &&
                   File.Exists(Path.Combine(managed, "Assembly-CSharp.dll"))
                ? Path.GetFullPath(managed)
                : null;
        }
    }

    /// <summary>
    /// Al arrancar: borra lo que apartó una actualización anterior y lo que quedó a medias. Un archivo apartado solo se borra
    /// si el de su nombre original está en su sitio; si no (la actualización se cortó a mitad), vuelve a su nombre.
    /// </summary>
    public static void CleanUp() {
        var removed = 0;
        var restored = 0;
        foreach (var folder in new[] { ManagedFolder, ModFolder }.Where(f => !string.IsNullOrEmpty(f)).Distinct()) {
            try {
                var files = Directory.GetFiles(folder);
                foreach (var file in files.Where(f => f.EndsWith(NewSuffix, StringComparison.OrdinalIgnoreCase) ||
                                                      Path.GetFileName(f).IndexOf(RetiredTag, StringComparison.OrdinalIgnoreCase) > 0)) {
                    removed += TryDelete(file) ? 1 : 0;
                }

                var old = files.Where(f => Path.GetFileName(f).IndexOf(OldTag, StringComparison.OrdinalIgnoreCase) > 0)
                    .GroupBy(f => f.Substring(0, f.LastIndexOf(OldTag, StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
                foreach (var group in old) {
                    // El más reciente primero (la hora va en el nombre: yyyyMMddHHmmss)
                    var copies = group.OrderByDescending(f => f, StringComparer.Ordinal).ToList();
                    if (!File.Exists(group.Key)) {
                        try {
                            File.Move(copies[0], group.Key);
                            copies.RemoveAt(0);
                            restored++;
                            Log.Warn($"Actualizar: {Path.GetFileName(group.Key)} faltaba (actualización cortada); vuelve el que estaba");
                        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                            Log.Error($"Actualizar: falta {Path.GetFileName(group.Key)} y no se pudo devolver: {e.Message}");
                            continue;
                        }
                    }

                    removed += copies.Count(TryDelete);
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Log.Warn($"Actualizar: no se pudo revisar una carpeta del juego: {e.Message}");
            }
        }

        if (removed > 0 || restored > 0) {
            Log.Info($"Actualizar: borrados {removed} archivos que apartó la actualización anterior" +
                     (restored > 0 ? $"; devueltos {restored} que faltaban" : string.Empty));
        }
    }

    private static bool TryDelete(string file) {
        try {
            File.Delete(file);
            return true;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"Actualizar: no se pudo borrar {Path.GetFileName(file)} de una actualización anterior: {e.Message}");
            return false;
        }
    }

    /// <summary>Empieza a instalar la versión nueva (botón de Multijugador). Si ya está en marcha o hecha, nada.</summary>
    public static void Begin(MonoBehaviour host) {
        if (Current is Stage.Downloading or Stage.Ready || !Available) {
            return;
        }

        host.StartCoroutine(Guarded(Run(UpdateCheck.Latest, UpdateCheck.LatestAssets.ToDictionary(p => p.Key, p => p.Value))));
    }

    /// <summary>Un error inesperado no deja el botón en «Actualizando» para siempre: termina en Failed.</summary>
    private static IEnumerator Guarded(IEnumerator inner) {
        while (true) {
            object current;
            try {
                if (!inner.MoveNext()) {
                    yield break;
                }

                current = inner.Current;
            } catch (Exception e) {
                Log.Error($"Actualizar: error inesperado: {e}");
                Fail(Lang.T("error inesperado", "unexpected error"), e.GetType().Name);
                yield break;
            }

            yield return current;
        }
    }

    private static void Set(Stage stage, string error = null) {
        Current = stage;
        Error = error;
        Changed?.Invoke();
    }

    private static IEnumerator Run(string version, Dictionary<string, string> urls) {
        TargetVersion = version;
        Progress = 0f;
        Set(Stage.Downloading);
        Log.Info($"Actualizar: bajando la {version} para {Platform}");

        // 1. Manifiesto y firma
        byte[] manifestBytes = null;
        byte[] signatureBytes = null;
        yield return Download(urls[ManifestName], MaxManifestBytes, null, bytes => manifestBytes = bytes);
        yield return Download(urls[ManifestName + ".sig"], 4096, null, bytes => signatureBytes = bytes);
        if (manifestBytes == null || signatureBytes == null) {
            Fail(Lang.T("no se pudo descargar la lista de archivos", "couldn't download the file list"), "manifiesto o firma sin descargar");
            yield break;
        }

        if (!SignatureValid(manifestBytes, signatureBytes)) {
            Fail(Lang.T("la firma de la descarga no es válida", "the download's signature isn't valid"), "firma no válida");
            yield break;
        }

        Manifest manifest;
        try {
            manifest = Manifest.Parse(manifestBytes);
        } catch (Exception e) when (e is JsonException or InvalidCastException or FormatException or ArgumentException or OverflowException) {
            Fail(Lang.T("la lista de archivos está dañada", "the file list is damaged"), $"manifiesto ilegible: {e.Message}");
            yield break;
        }

        var problem = manifest.Problem(version, Platform);
        if (problem != null) {
            Fail(Lang.T("la lista de archivos no es de esta versión", "the file list isn't for this version"), problem);
            yield break;
        }

        // 2. Para otra versión del juego: con el instalador (una Modding API de otra versión no deja arrancar el juego)
        if (manifest.Game != Constants.GAME_VERSION) {
            Log.Info($"Actualizar: la {version} es para Hollow Knight {manifest.Game} y este es {Constants.GAME_VERSION}: hace falta el instalador");
            Set(Stage.NeedsInstaller);
            yield break;
        }

        var managed = ManagedFolder;
        if (managed == null) {
            Fail(Lang.T("el mod no está en la carpeta donde lo pone el instalador", "the mod isn't in the folder the installer uses"),
                $"carpeta del mod inesperada: {ModFolder}");
            yield break;
        }

        // 3. Solo lo que cambió, y cada archivo publicado una vez aunque lleve varios
        var changed = manifest.Files.Where(f => !SameFile(Target(managed, f), f.Sha256)).ToList();
        var retired = Leftovers(manifest);
        if (changed.Count == 0 && retired.Count == 0) {
            Log.Info($"Actualizar: los archivos de la {version} ya estaban; se usará al volver a abrir el juego");
            WriteApiMarker(manifest.ApiRevision);
            Set(Stage.Ready);
            yield break;
        }

        var needed = changed.Select(f => f.Asset).Distinct().Select(name => manifest.Assets[name]).ToList();
        var total = Math.Max(1L, needed.Sum(a => a.Size));
        var done = 0L;
        var files = new List<(UpdateFile file, string target, byte[] data)>();
        foreach (var asset in needed) {
            if (!urls.TryGetValue(asset.Name, out var url)) {
                Fail(Lang.T("falta un archivo en la versión publicada", "a file is missing from the release"), $"sin el archivo publicado {asset.Name}");
                yield break;
            }

            byte[] bytes = null;
            var before = done;
            yield return Download(url, asset.Size, p => {
                Progress = (before + p * asset.Size) / total;
                Changed?.Invoke();
            }, b => bytes = b);
            if (bytes == null || bytes.LongLength != asset.Size || !string.Equals(Sha256(bytes, 0, bytes.Length), asset.Sha256, StringComparison.OrdinalIgnoreCase)) {
                Fail(Lang.T("un archivo llegó incompleto o cambiado", "a file arrived incomplete or altered"), $"{asset.Name}: tamaño o SHA-256 distintos");
                yield break;
            }

            // 4. Cada archivo sale de su parte del publicado y se comprueba otra vez
            foreach (var file in changed.Where(f => f.Asset == asset.Name)) {
                var data = new byte[file.Size];
                Buffer.BlockCopy(bytes, (int) file.Offset, data, 0, (int) file.Size);
                if (!string.Equals(Sha256(data, 0, data.Length), file.Sha256, StringComparison.OrdinalIgnoreCase)) {
                    Fail(Lang.T("un archivo llegó incompleto o cambiado", "a file arrived incomplete or altered"), $"{file.Path}: SHA-256 distinto");
                    yield break;
                }

                files.Add((file, Target(managed, file), data));
            }

            done += asset.Size;
        }

        Progress = 1f;
        Changed?.Invoke();

        // 5. Se dejan al lado, se espera un momento (un antivirus puede llevárselos) y se comprueban antes de cambiarlos
        string error = null;
        try {
            foreach (var (_, target, data) in files) {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target + NewSuffix, data);
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            error = e.Message;
        }

        if (error != null) {
            DeleteStaged(files.Select(f => f.target));
            Fail(Lang.T("no se pudo escribir en la carpeta del juego", "couldn't write to the game folder"), $"al dejar los archivos: {error}");
            yield break;
        }

        yield return new WaitForSecondsRealtime(1.5f);
        foreach (var (file, target, _) in files) {
            if (!SameFile(target + NewSuffix, file.Sha256)) {
                DeleteStaged(files.Select(f => f.target));
                Fail(Lang.T("el antivirus bloqueó la actualización", "your antivirus blocked the update"), $"{file.Path}: el archivo descargado desapareció o cambió en el disco");
                yield break;
            }
        }

        var added = files.Where(f => !File.Exists(f.target)).Select(f => f.target).ToList();
        error = Swap(files.Select(f => f.target).ToList(), retired, out var undone);
        if (error != null) {
            DeleteStaged(files.Select(f => f.target));
            if (undone) {
                Fail(Lang.T("no se pudieron cambiar los archivos del juego", "couldn't replace the game files"), error);
            } else {
                Fail(Lang.T("no se pudieron cambiar los archivos del juego ni dejarlos como estaban; si el juego no abre, usa el instalador",
                    "couldn't replace the game files or put them back; if the game doesn't start, use the installer"), $"{error} (sin deshacer del todo)");
            }

            yield break;
        }

        NoteAddedForUninstall(added);
        WriteApiMarker(manifest.ApiRevision);
        var api = files.Count(f => !f.file.Path.StartsWith(ModPrefix, StringComparison.OrdinalIgnoreCase));
        Log.Info($"Actualizar: la {version} queda instalada ({files.Count} archivos, {api} de la Modding API, {done / 1024} KB bajados" +
                 (retired.Count > 0 ? $"; apartados {retired.Count} que ya no usa: {string.Join(", ", retired.Select(Path.GetFileName))}" : string.Empty) +
                 "); se usará al volver a abrir el juego");
        Set(Stage.Ready);
    }

    private static void Fail(string forPlayer, string forLog) {
        Log.Warn($"Actualizar: no se pudo instalar la {TargetVersion}: {forLog}");
        Set(Stage.Failed, forPlayer);
    }

    /// <summary>Ruta completa de un archivo del manifiesto (ya comprobado: no sale de Managed).</summary>
    private static string Target(string managed, UpdateFile file) =>
        Path.Combine(managed, file.Path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Ensamblados sueltos de la carpeta del mod que la versión nueva ya no lleva: la Modding API carga todos los .dll de
    /// esa carpeta, así que uno que sobra se aparta. Solo en la del mod (es nuestra): en Managed nunca se quita nada.
    /// </summary>
    private static List<string> Leftovers(Manifest manifest) {
        var keep = new HashSet<string>(manifest.Files.Where(f => f.Path.StartsWith(ModPrefix, StringComparison.Ordinal))
            .Select(f => f.Path.Substring(ModPrefix.Length)), StringComparer.OrdinalIgnoreCase);
        try {
            return Directory.GetFiles(ModFolder)
                .Where(path => {
                    var name = Path.GetFileName(path);
                    return AllowedExtensions.Contains(Path.GetExtension(name)) && !keep.Contains(name) &&
                           name.IndexOf(OwnMark, StringComparison.OrdinalIgnoreCase) < 0;
                })
                .ToList();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"Actualizar: no se pudo revisar la carpeta del mod: {e.Message}");
            return new List<string>();
        }
    }

    /// <summary>
    /// Cambia los archivos: el actual se aparta (renombrar se puede aunque el juego lo tenga cargado) y el nuevo ocupa su
    /// sitio; los que sobran (<paramref name="retired"/>) solo se apartan. Si algo falla a mitad, lo ya cambiado vuelve como
    /// estaba. Devuelve el error, o null.
    /// </summary>
    private static string Swap(List<string> targets, List<string> retired, out bool undone) {
        undone = true;
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var moved = new List<(string target, string old)>();
        try {
            foreach (var target in targets) {
                var old = target + OldTag + stamp;
                if (File.Exists(target)) {
                    File.Move(target, old);
                    moved.Add((target, old));
                } else {
                    moved.Add((target, null));
                }

                File.Move(target + NewSuffix, target);
            }

            foreach (var path in retired) {
                var old = path + RetiredTag + stamp;
                File.Move(path, old);
                moved.Add((path, old));
            }

            return null;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            for (var i = moved.Count - 1; i >= 0; i--) {
                var (target, old) = moved[i];
                try {
                    // Lo nuevo que llegó a su sitio se devuelve a su nombre de espera (lo borra DeleteStaged)
                    if (File.Exists(target) && !File.Exists(target + NewSuffix)) {
                        File.Move(target, target + NewSuffix);
                    }

                    if (old != null && File.Exists(old)) {
                        File.Move(old, target);
                    }
                } catch (Exception undo) when (undo is IOException or UnauthorizedAccessException) {
                    undone = false;
                    Log.Error($"Actualizar: no se pudo devolver {Path.GetFileName(target)}: {undo.Message}");
                }
            }

            return e.Message;
        }
    }

    private static void DeleteStaged(IEnumerable<string> targets) {
        foreach (var target in targets) {
            try {
                File.Delete(target + NewSuffix);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Log.Warn($"Actualizar: no se pudo borrar {Path.GetFileName(target)}{NewSuffix}: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Los archivos nuevos fuera de la carpeta del mod se apuntan en la lista del instalador de Windows (si la hay), para
    /// que desinstalar los quite como los que puso él. La carpeta del mod la quita entera.
    /// </summary>
    private static void NoteAddedForUninstall(List<string> added) {
        try {
            var game = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            var list = game == null ? null : Path.Combine(game, InstallerManifest.Replace('/', Path.DirectorySeparatorChar));
            var modFolder = Path.GetFullPath(ModFolder) + Path.DirectorySeparatorChar;
            var lines = added
                .Where(path => !path.StartsWith(modFolder, StringComparison.OrdinalIgnoreCase) &&
                               path.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .Select(path => "added|" + path.Substring(game!.Length + 1).Replace('\\', '/'))
                .ToList();
            if (lines.Count == 0 || list == null || !File.Exists(list)) {
                return;
            }

            var existing = File.ReadAllText(list);
            var separator = existing.Length == 0 || existing.EndsWith("\n", StringComparison.Ordinal) ? string.Empty : Environment.NewLine;
            File.AppendAllText(list, separator + string.Join(Environment.NewLine, lines) + Environment.NewLine, new UTF8Encoding(false));
            Log.Info($"Actualizar: {lines.Count} archivos nuevos apuntados para que desinstalar los quite");
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) {
            Log.Warn($"Actualizar: no se pudieron apuntar los archivos nuevos para desinstalar: {e.Message}");
        }
    }

    private static void WriteApiMarker(string revision) {
        try {
            File.WriteAllText(Path.Combine(ModFolder, ApiMarker), revision);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"Actualizar: no se pudo apuntar la revisión de la Modding API: {e.Message}");
        }
    }

    private static IEnumerator Download(string url, long maxBytes, Action<float> progress, Action<byte[]> done) {
        if (!UpdateCheck.IsAllowedUrl(url)) {
            Log.Warn("Actualizar: dirección de descarga no permitida (solo https)");
            yield break;
        }

        using var request = UnityWebRequest.Get(url);
        request.SetRequestHeader("User-Agent", "HKMultiplayer/" + HKMultiplayerMod.Version);
        request.timeout = TimeoutSeconds;
        var operation = request.SendWebRequest();
        while (!operation.isDone) {
            if ((long) request.downloadedBytes > maxBytes) {
                request.Abort();
                Log.Warn("Actualizar: la descarga es más grande de lo esperado; se corta");
                yield break;
            }

            progress?.Invoke(request.downloadProgress);
            yield return null;
        }

        if (request.result != UnityWebRequest.Result.Success) {
            Log.Warn($"Actualizar: falló una descarga: {request.error}");
            yield break;
        }

        var data = request.downloadHandler.data;
        if (data == null || data.LongLength > maxBytes) {
            Log.Warn("Actualizar: descarga vacía o más grande de lo esperado");
            yield break;
        }

        done(data);
    }

    private static bool SignatureValid(byte[] data, byte[] signatureText) {
        try {
            var signature = Convert.FromBase64String(Encoding.ASCII.GetString(signatureText).Trim());
            var verifier = new Ed25519Signer();
            verifier.Init(false, new Ed25519PublicKeyParameters(Convert.FromBase64String(PublicKey), 0));
            verifier.BlockUpdate(data, 0, data.Length);
            return verifier.VerifySignature(signature);
        } catch (Exception e) when (e is FormatException or ArgumentException) {
            return false;
        }
    }

    private static bool SameFile(string path, string sha256) {
        try {
            if (!File.Exists(path)) {
                return false;
            }

            var bytes = File.ReadAllBytes(path);
            return string.Equals(Sha256(bytes, 0, bytes.Length), sha256, StringComparison.OrdinalIgnoreCase);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    private static string Sha256(byte[] data, int offset, int count) {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(data, offset, count);
        var builder = new StringBuilder(hash.Length * 2);
        foreach (var b in hash) {
            builder.Append(b.ToString("x2"));
        }

        return builder.ToString();
    }

    /// <summary>Un archivo publicado en la versión; puede llevar varios archivos instalados seguidos.</summary>
    private sealed class UpdateAsset {
        public string Name;
        public long Size;
        public string Sha256;
    }

    /// <summary>Un archivo instalado: dónde va (relativo a <c>Managed</c>) y de qué parte de qué archivo publicado sale.</summary>
    private sealed class UpdateFile {
        public string Path;
        public string Asset;
        public long Offset;
        public long Size;
        public string Sha256;
    }

    /// <summary>El manifiesto de una versión (ya con la firma comprobada).</summary>
    private sealed class Manifest {
        public string Mod;
        public string Version;
        public string Platform;
        public string Game;
        public string ApiRevision;
        public readonly Dictionary<string, UpdateAsset> Assets = new(StringComparer.Ordinal);
        public readonly List<UpdateFile> Files = new();
        private int _assetCount;

        public static Manifest Parse(byte[] bytes) {
            var json = JObject.Parse(Encoding.UTF8.GetString(bytes));
            var manifest = new Manifest {
                Mod = json["mod"]?.Value<string>(),
                Version = json["version"]?.Value<string>(),
                Platform = json["platform"]?.Value<string>(),
                Game = json["game"]?.Value<string>(),
                ApiRevision = json["apiRevision"]?.Value<string>()
            };
            if (json["assets"] is JArray assets) {
                foreach (var asset in assets) {
                    manifest._assetCount++;
                    var name = asset["name"]?.Value<string>();
                    if (name != null) {
                        manifest.Assets[name] = new UpdateAsset {
                            Name = name, Size = asset["size"]?.Value<long>() ?? -1, Sha256 = asset["sha256"]?.Value<string>()
                        };
                    }
                }
            }

            if (json["files"] is JArray files) {
                foreach (var file in files) {
                    manifest.Files.Add(new UpdateFile {
                        Path = file["path"]?.Value<string>(),
                        Asset = file["asset"]?.Value<string>(),
                        Offset = file["offset"]?.Value<long>() ?? -1,
                        Size = file["size"]?.Value<long>() ?? -1,
                        Sha256 = file["sha256"]?.Value<string>()
                    });
                }
            }

            return manifest;
        }

        /// <summary>Qué no cuadra con lo que se pidió (null si todo): otro mod, otra versión, otro sistema, archivos raros.</summary>
        public string Problem(string expectedVersion, string platform) {
            if (Mod != "HKMultiplayer") {
                return $"es de otro mod ({Mod})";
            }

            if (Version != expectedVersion || !UpdateCheck.IsNewer(Version, HKMultiplayerMod.Version)) {
                return $"es de la versión {Version}, no de la {expectedVersion}";
            }

            if (Platform != platform) {
                return $"es para {Platform}, no para {platform}";
            }

            if (string.IsNullOrEmpty(Game) || string.IsNullOrEmpty(ApiRevision) || Files.Count == 0 || Files.Count > MaxFiles ||
                Assets.Count == 0 || Assets.Count != _assetCount) {
                return "sin versión del juego, sin revisión de la Modding API, sin archivos o con archivos publicados repetidos";
            }

            foreach (var asset in Assets.Values) {
                if (asset.Size <= 0 || asset.Size > MaxAssetBytes || !IsSha256(asset.Sha256)) {
                    return $"archivo publicado incompleto: {asset.Name}";
                }
            }

            if (Assets.Values.Sum(a => a.Size) > MaxTotalBytes) {
                return "la versión publicada es demasiado grande";
            }

            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Files) {
                if (!AllowedPath(file.Path) || !paths.Add(file.Path)) {
                    return $"ruta no permitida o repetida: {file.Path}";
                }

                if (file.Asset == null || !Assets.TryGetValue(file.Asset, out var asset) || file.Size <= 0 || file.Offset < 0 ||
                    file.Size > asset.Size || file.Offset > asset.Size - file.Size || !IsSha256(file.Sha256)) {
                    return $"archivo incompleto: {file.Path}";
                }
            }

            return null;
        }

        private static bool IsSha256(string text) =>
            text is { Length: 64 } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

        /// <summary>
        /// Solo un archivo suelto de <c>Managed</c> (la Modding API) o de la carpeta del mod, con un nombre normal y
        /// extensión de ensamblado: nada de subir carpetas, rutas absolutas, otros mods ni nombres que borra la limpieza.
        /// </summary>
        private static bool AllowedPath(string path) {
            if (string.IsNullOrEmpty(path) || path.Length > 200) {
                return false;
            }

            var name = path.StartsWith(ModPrefix, StringComparison.Ordinal) ? path.Substring(ModPrefix.Length) : path;
            return name.Length > 0 && name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0 &&
                   name.IndexOfAny(new[] { '/', '\\', ':', '~' }) < 0 && !name.StartsWith(".", StringComparison.Ordinal) &&
                   AllowedExtensions.Contains(System.IO.Path.GetExtension(name)) &&
                   name.IndexOf(OwnMark, StringComparison.OrdinalIgnoreCase) < 0;
        }
    }
}
