using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using static HKMultiplayer.Setup.GameFiles;
using static HKMultiplayer.Setup.Lang;

namespace HKMultiplayer.Setup;

/// <summary>
/// Una versión de Hollow Knight para la que hay mod. El paquete lleva los archivos de cada una en su carpeta y el instalador
/// elige por la versión del juego que encuentra: con los de otra, el juego no arranca. El jugador no tiene que saberlo ni
/// puede equivocarse.
/// </summary>
internal sealed class GameEdition {
    /// <summary>La versión actual de Steam y la de siempre del mod.</summary>
    internal static readonly GameEdition Current = new() {
        Version = GameVersion, Folder = "files", Unity = "6000.", Required = "TeamCherry.TK2D.dll"
    };

    /// <summary>
    /// La versión en la que están los demás mods. Experimental: se juega con ellos, así que se quedan en su sitio, y si ya
    /// hay una Modding API que vale, también.
    /// </summary>
    internal static readonly GameEdition Modded = new() {
        Version = "1.5.78.11833", Folder = "files-1.5.78", Unity = "2020.2.", Experimental = true, MinimumApi = 77
    };

    private static readonly GameEdition[] All = { Current, Modded };

    internal string Version { get; private set; }

    /// <summary>Carpeta del paquete con sus archivos.</summary>
    internal string Folder { get; private set; }

    /// <summary>Principio de la versión de su UnityPlayer.dll.</summary>
    private string Unity { get; set; }

    /// <summary>Ensamblado del juego que tiene que estar (vacío: ninguno en especial).</summary>
    private string Required { get; set; } = string.Empty;

    internal bool Experimental { get; private set; }

    /// <summary>Desde qué Modding API ya instalada se deja la que hay (0: siempre se pone la del paquete).</summary>
    private int MinimumApi { get; set; }

    /// <summary>Los demás mods funcionan con la Modding API de esta versión: no se apartan.</summary>
    internal bool KeepsOtherMods => MinimumApi > 0;

    internal bool InPackage(string packageRoot) => Directory.Exists(Path.Combine(packageRoot, Folder));

    /// <summary>Para decirla al jugador: «1.5.78.11833 (experimental)».</summary>
    internal string Label => Experimental ? Version + L(" (experimental)", " (experimental)") : Version;

    /// <summary>
    /// La del juego de esa carpeta, o null si no es ninguna. La versión va en su Assembly-CSharp.dll (Constants.GAME_VERSION,
    /// en UTF-16); Unity y el ensamblado se miran aparte, por si alguien dejó un Assembly-CSharp.dll de otra versión.
    /// </summary>
    internal static GameEdition Of(string game) {
        var managed = Join(game, "hollow_knight_Data/Managed");
        var assembly = Path.Combine(managed, "Assembly-CSharp.dll");
        if (!File.Exists(assembly)) {
            return null;
        }

        var text = ReadAsText(assembly);
        var unity = UnityVersion(game);
        return All.FirstOrDefault(edition => text.Contains(string.Join("\0", edition.Version.ToCharArray())) &&
                                             unity.StartsWith(edition.Unity, StringComparison.Ordinal) &&
                                             (edition.Required.Length == 0 || File.Exists(Path.Combine(managed, edition.Required))));
    }

    internal static string UnityVersion(string game) {
        var player = Path.Combine(game, "UnityPlayer.dll");
        return File.Exists(player) ? FileVersionInfo.GetVersionInfo(player).FileVersion ?? string.Empty : string.Empty;
    }

    /// <summary>
    /// Si el juego ya tiene una Modding API con la que funciona el mod (puesta por un gestor de mods o a mano): no se cambia,
    /// que los demás mods dependen de ella. Una más vieja, o que no se reconoce, sí.
    /// </summary>
    internal bool HasUsableApi(string game, out int version) {
        version = 0;
        if (MinimumApi == 0) {
            return false;
        }

        var managed = Join(game, "hollow_knight_Data/Managed");
        var assembly = Path.Combine(managed, "Assembly-CSharp.dll");
        if (!IsModded(assembly)) {
            return false;
        }

        version = ApiVersion(assembly);
        // Con la API a medias (sin los ganchos) el mod no carga: se pone entera
        return version >= MinimumApi && new[] { "MMHOOK_Assembly-CSharp.dll", "MMHOOK_PlayMaker.dll", "MonoMod.RuntimeDetour.dll", "MonoMod.Utils.dll" }
            .All(name => File.Exists(Path.Combine(managed, name)));
    }

    /// <summary>
    /// Número de la Modding API de un Assembly-CSharp.dll (la constante de Modding.ModHooks), o 0 si no se pudo leer. Se lee
    /// de una copia en memoria y sin ejecutar nada de ella: el archivo no queda en uso.
    /// </summary>
    private static int ApiVersion(string assembly) {
        try {
            var hooks = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(assembly)).GetType("Modding.ModHooks", false);
            var field = hooks?.GetField("_modVersion", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            return field is { IsLiteral: true } && field.GetRawConstantValue() is int version ? version : 0;
        } catch (Exception e) when (e is BadImageFormatException or IOException or TypeLoadException or NotSupportedException) {
            return 0;
        }
    }
}

/// <summary>
/// Huella de cada archivo de la Modding API experimental tal como se copió (HKMultiplayer-backup\installed.txt). Cambia
/// ensamblados que también trae el juego (mscorlib, Newtonsoft.Json): con ella, la desinstalación sabe si el que hay es el
/// que puso el instalador, y lo devuelve, o uno que Steam puso después al cambiar de versión, y entonces no lo toca.
/// </summary>
internal sealed class InstalledFiles {
    private const string FileName = "installed.txt";

    private readonly string _file;
    private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);

    internal InstalledFiles(string backupDir) {
        _file = Path.Combine(backupDir, FileName);
        if (!File.Exists(_file)) {
            return;
        }

        foreach (var line in File.ReadAllLines(_file)) {
            var parts = line.Split('|');
            if (parts.Length == 2) {
                _hashes[parts[1]] = parts[0];
            }
        }
    }

    internal void Set(string relative, string hash) => _hashes[relative] = hash;

    internal void Forget(string relative) => _hashes.Remove(relative);

    internal void Save() {
        if (_hashes.Count > 0) {
            File.WriteAllLines(_file, _hashes.Select(pair => $"{pair.Value}|{pair.Key}"));
        } else {
            DeleteFile(_file);
        }
    }

    /// <summary>Si el archivo es el que puso el instalador.</summary>
    internal bool IsOurs(string relative, string target) =>
        _hashes.TryGetValue(relative, out var hash) && File.Exists(target) && Sha256(target) == hash;

    /// <summary>Si lo puso el instalador y después lo cambió otro.</summary>
    internal bool ChangedSince(string relative, string target) =>
        _hashes.TryGetValue(relative, out var hash) && File.Exists(target) && Sha256(target) != hash;
}
