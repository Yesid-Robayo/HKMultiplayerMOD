using System;
using System.IO;
using System.Text;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// «Reportar un problema» (menú Multijugador del título y de la pausa): una página del propio menú
/// (<see cref="GameStyledMenu"/>, «Reportar») con los pasos para reportarlo en el servidor de Discord, que tiene un
/// formulario (#bug-reports) donde se adjunta el registro. Desde la 0.50.0 los reportes van solo a Discord (antes se
/// abría un issue de GitHub con un resumen, y casi nadie pegaba el registro: issue #29).
/// <para>
/// El mod no envía nada por su cuenta: abre la invitación del servidor en el navegador y la carpeta con una copia limpia
/// del registro, que el jugador adjunta él mismo. A esa copia se le quita lo que podría identificarlo (su carpeta
/// personal, su nombre de usuario y el del PC, direcciones IP, ID de Steam y códigos de partida); el original nunca se
/// abre ni se toca.
/// </para>
/// </summary>
internal static class BugReport {
    /// <summary>Invitación permanente al servidor de Discord del proyecto (está en inglés).</summary>
    public const string DiscordInvite = "https://discord.gg/xAa9xr9P8h";

    /// <summary>Carpeta (dentro de la de datos del juego) con la copia limpia del registro.</summary>
    private const string ReportFolder = "HKMultiplayer/BugReport";

    private const string LogFile = "ModLog.txt";

    /// <summary>La carpeta preparada al abrir la página (<see cref="Prepare"/>).</summary>
    private static string _folder;

    /// <summary>
    /// Al abrir la página de «Reportar»: lee y limpia el registro y guarda la copia limpia. False si no se pudo (el
    /// jugador tendrá que buscar el ModLog.txt a mano; el README dice dónde está).
    /// </summary>
    public static bool Prepare() {
        try {
            var log = LogSummary.Sanitize(ReadModLog());
            _folder = Path.GetFullPath(Path.Combine(Application.persistentDataPath, ReportFolder));
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, LogFile), log, new UTF8Encoding(false));
            Log.Info($"Reportar un problema: registro limpio de {log.Length} caracteres preparado");
            return true;
        } catch (Exception e) {
            Log.Warn($"Reportar un problema: no se pudo preparar el registro limpio: {e.Message}");
            return false;
        }
    }

    /// <summary>Abre la invitación del servidor de Discord en el navegador.</summary>
    public static bool OpenDiscord() {
        try {
            Application.OpenURL(DiscordInvite);
            Log.Info("Discord: se abre la invitación del servidor");
            return true;
        } catch (Exception e) {
            Log.Warn($"Discord: no se pudo abrir la invitación: {e.Message}");
            return false;
        }
    }

    /// <summary>«Reportar en Discord»: el servidor y la carpeta con el registro limpio, para adjuntarlo al formulario.</summary>
    public static bool ReportOnDiscord() {
        var opened = OpenDiscord();
        OpenFolder();
        return opened;
    }

    /// <summary>Abre la carpeta con la copia limpia del registro (como la de los mundos: en todos los sistemas).</summary>
    public static bool OpenFolder() {
        if (_folder == null) {
            return false;
        }

        try {
            Application.OpenURL(new Uri(_folder + Path.DirectorySeparatorChar).AbsoluteUri);
            return true;
        } catch (Exception e) {
            Log.Warn($"Reportar un problema: no se pudo abrir la carpeta del registro: {e.Message}");
            return false;
        }
    }

    /// <summary>El ModLog.txt de esta sesión (lo tiene abierto la Modding API para escribir: se lee compartido).</summary>
    private static string ReadModLog() {
        var path = Path.Combine(Application.persistentDataPath, LogFile);
        if (!File.Exists(path)) {
            return string.Empty;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
