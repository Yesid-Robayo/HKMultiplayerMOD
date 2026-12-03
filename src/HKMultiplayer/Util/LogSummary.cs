using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace HKMultiplayer.Util;

/// <summary>
/// El texto del informe de «Reportar un problema» (ver <c>BugReport</c>): el registro sin lo que identifica al jugador y
/// un resumen que cabe en la dirección del issue. Sin nada de Unity, para probarlo fuera del juego (NetTests).
/// </summary>
internal static class LogSummary {
    /// <summary>Del resumen: las primeras líneas (versiones del mod, del juego y de la API).</summary>
    private const int HeadLines = 12;

    /// <summary>Cuántos avisos, errores y cortes de conexión, como mucho (los más recientes).</summary>
    private const int EventLines = 50;

    /// <summary>Cuántas líneas del final, como mucho.</summary>
    private const int TailLines = 40;

    /// <summary>
    /// Lo que dice que la conexión se cortó o volvió (con su motivo): en un «me echan» es lo que más importa y antes no iba
    /// en el resumen.
    /// </summary>
    private static readonly string[] ConnectionMarks = {
        "Desconectado", "No se pudo conectar", "Reconectando", "Se deja de intentar", " se fue (", " se unió", "expulsado",
        "Connected as", "Connecting", "cerró la partida", "closed the game"
    };

    private static readonly Regex Ip = new(
        @"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b", RegexOptions.Compiled);

    private static readonly Regex SteamId = new(@"\b7656119\d{10}\b", RegexOptions.Compiled);
    private static readonly Regex RoomCode = new(@"\b[A-Z0-9]{4}-[A-Z0-9]{4}\b", RegexOptions.Compiled);

    /// <summary>Los nombres de usuario y del PC más cortos que esto no se reemplazan: como palabra suelta destrozarían líneas normales.</summary>
    private const int MinNameLength = 3;

    // Lo propio de este PC, calculado una sola vez: Sanitize se llama por cada línea del registro del mod
    private static readonly string[] HomeForms = BuildHomeForms();
    private static readonly string[] Names = BuildNames();
    private static readonly Regex HomeRegex = BuildHomeRegex();
    private static readonly Regex UserRegex = BuildNameRegex(Names[0]);
    private static readonly Regex MachineRegex = BuildNameRegex(Names[1]);

    /// <summary>Una carpeta de usuario de Windows de cualquiera, para la limpieza mínima si falla la normal.</summary>
    private static readonly Regex AnyUserFolder = new(
        @"[A-Za-z]:[\\/]+Users[\\/]+[^\\/\s""']+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string[] BuildHomeForms() {
        try {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(home) || home.Length <= 3
                ? Array.Empty<string>()
                : new[] { home, home.Replace('\\', '/'), home.Replace('/', '\\') };
        } catch {
            return Array.Empty<string>();
        }
    }

    private static string[] BuildNames() {
        static string Safe(Func<string> read) {
            try {
                var value = read();
                return string.IsNullOrEmpty(value) || value.Length < MinNameLength ? string.Empty : value;
            } catch {
                return string.Empty;
            }
        }

        return new[] { Safe(() => Environment.UserName), Safe(() => Environment.MachineName) };
    }

    private static Regex BuildHomeRegex() =>
        HomeForms.Length == 0
            ? null
            : new Regex(string.Join("|", Array.ConvertAll(HomeForms, Regex.Escape)),
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Un nombre suelto, no dentro de otra palabra.</summary>
    private static Regex BuildNameRegex(string name) =>
        name.Length == 0
            ? null
            : new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Una línea del registro del mod, para escribirla ya limpia (<see cref="Sanitize"/>). Si la limpieza fallara, la línea
    /// no se pierde ni sale sin limpiar: queda la versión mínima (corta las carpetas de usuario) y, si ni eso, un aviso.
    /// </summary>
    public static string SanitizeLine(string text) {
        try {
            return Sanitize(text);
        } catch {
            try {
                return AnyUserFolder.Replace(text ?? string.Empty, "~");
            } catch {
                return "[línea omitida: falló la limpieza de datos personales]";
            }
        }
    }

    /// <summary>El registro sin lo que podría identificar al jugador o a su PC. Aplicarla dos veces no cambia nada más.</summary>
    public static string Sanitize(string text) {
        if (string.IsNullOrEmpty(text)) {
            return string.Empty;
        }

        // Cada paso solo corre si el texto puede contenerlo: es lo barato, porque se llama por línea del registro
        if (HomeRegex != null && Array.Exists(HomeForms, form => text.IndexOf(form, StringComparison.OrdinalIgnoreCase) >= 0)) {
            text = HomeRegex.Replace(text, "~");
        }

        // Cualquier otra carpeta de usuario (la de otro disco o cuenta): con el nombre dentro no sirve de nada al diagnóstico
        if (text.IndexOf("Users", StringComparison.OrdinalIgnoreCase) >= 0) {
            text = AnyUserFolder.Replace(text, "~");
        }

        if (UserRegex != null && text.IndexOf(Names[0], StringComparison.OrdinalIgnoreCase) >= 0) {
            text = UserRegex.Replace(text, "<usuario>");
        }

        if (MachineRegex != null && text.IndexOf(Names[1], StringComparison.OrdinalIgnoreCase) >= 0) {
            text = MachineRegex.Replace(text, "<pc>");
        }

        if (text.IndexOf('.') >= 0) {
            text = Ip.Replace(text, match => match.Value is "127.0.0.1" or "0.0.0.0" ? match.Value : "<ip>");
        }

        if (text.Contains("7656119")) {
            text = SteamId.Replace(text, "<steamid>");
        }

        return text.IndexOf('-') >= 0 ? RoomCode.Replace(text, "<código>") : text;
    }

    /// <summary>
    /// Lo que más ayuda en <paramref name="maxChars"/> caracteres, por orden de importancia: el principio (versiones), los
    /// cortes de conexión y los avisos y errores (en su orden, los más recientes si no caben), y con lo que sobre, el
    /// final. Antes, si no cabía, se cortaba por delante y se perdía justo eso: en el issue #29 («me echan a menudo») solo
    /// llegó el final.
    /// </summary>
    public static string Summary(string log, int maxChars) {
        var lines = (log ?? string.Empty).Replace("\r", string.Empty).Split('\n');
        var head = new List<string>();
        for (var i = 0; i < lines.Length && i < HeadLines; i++) {
            head.Add(lines[i]);
        }

        // Cortes de conexión y avisos o errores, en el orden del registro (sin los de coste por frame, que son normales y lo
        // llenarían)
        var events = new List<string>();
        for (var i = HeadLines; i < lines.Length; i++) {
            var line = lines[i];
            var problem = (line.Contains("[ERROR]") || line.Contains("[WARN]")) && !line.Contains("tardó");
            if (problem || Array.Exists(ConnectionMarks, mark => line.Contains(mark))) {
                events.Add(line);
            }
        }

        if (events.Count > EventLines) {
            events.RemoveRange(0, events.Count - EventLines);
        }

        var budget = maxChars - Length(head) - 4;
        while (events.Count > 0 && Length(events) > budget) {
            events.RemoveAt(0);
        }

        // Del final, lo que quepa (sin repetir lo que ya va arriba)
        budget -= Length(events) + 2;
        var tail = new List<string>();
        var shown = new HashSet<string>(events);
        for (var i = lines.Length - 1; i >= HeadLines && tail.Count < TailLines; i--) {
            if (shown.Contains(lines[i])) {
                continue;
            }

            if (lines[i].Length + 1 > budget) {
                break;
            }

            budget -= lines[i].Length + 1;
            tail.Insert(0, lines[i]);
        }

        var picked = new List<string>(head);
        if (events.Count > 0) {
            picked.Add("…");
            picked.AddRange(events);
        }

        picked.Add("…");
        picked.AddRange(tail);
        var summary = string.Join("\n", picked);
        // Solo si la cabecera sola ya no cabe (líneas larguísimas): se corta por el final
        return summary.Length > maxChars ? summary.Substring(0, maxChars) : summary;
    }

    /// <summary>
    /// El registro para pegarlo entero en el issue, recortado a <paramref name="maxChars"/> si no cabe (el campo de GitHub
    /// admite 65 536 caracteres): se quedan las primeras líneas (versiones) y el final, lo más reciente. Antes se cortaba
    /// por delante y se perdían las versiones.
    /// </summary>
    public static string Clip(string log, int maxChars) {
        log ??= string.Empty;
        if (log.Length <= maxChars) {
            return log;
        }

        var headEnd = 0;
        for (var i = 0; i < HeadLines; i++) {
            var next = log.IndexOf('\n', headEnd);
            if (next < 0) {
                break;
            }

            headEnd = next + 1;
        }

        // Una cabecera de líneas larguísimas no se come el espacio del final
        if (headEnd > maxChars / 4) {
            headEnd = 0;
        }

        const string gap = "…\n";
        var tail = maxChars - headEnd - gap.Length;
        var start = log.Length - tail;
        // El final empieza en una línea entera
        var lineStart = log.IndexOf('\n', start);
        if (lineStart >= 0 && lineStart + 1 < log.Length) {
            start = lineStart + 1;
        }

        return log.Substring(0, headEnd) + gap + log.Substring(start);
    }

    private static int Length(List<string> lines) {
        var total = 0;
        foreach (var line in lines) {
            total += line.Length + 1;
        }

        return total;
    }
}
