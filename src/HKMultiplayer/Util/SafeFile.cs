using System;
using System.IO;
using System.Text;

namespace HKMultiplayer.Util;

/// <summary>
/// Guardado que aguanta un cierre de golpe o un corte de luz (issue #19). El texto se escribe en un <c>.tmp</c>, se fuerza
/// al disco y solo entonces sustituye al archivo, cuya versión anterior queda como <c>.bak</c>. Sin forzarlo, Windows
/// puede renombrar el archivo antes de escribir su contenido, y tras un apagón queda vacío o lleno de ceros.
/// <para>
/// Los mundos se leen y se escriben desde el hilo del juego y desde otros (las copias para los invitados). Windows no deja
/// renombrar un archivo que otro hilo está leyendo: el guardado fallaba y se perdía. Por eso las lecturas pasan también por
/// aquí (<see cref="ReadAllText"/>, <see cref="Copy"/>): cada archivo tiene su cerrojo, y quien lee nunca lo ve a medias.
/// </para>
/// </summary>
internal static class SafeFile {
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Cerrojos repartidos por ruta: archivos distintos casi nunca se esperan entre sí.</summary>
    private static readonly object[] Locks = CreateLocks();

    private static object[] CreateLocks() {
        var locks = new object[64];
        for (var i = 0; i < locks.Length; i++) {
            locks[i] = new object();
        }

        return locks;
    }

    /// <summary>El mismo para un archivo, su <c>.bak</c> y su <c>.tmp</c>.</summary>
    private static object LockFor(string path) {
        if (path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) {
            path = path.Substring(0, path.Length - 4);
        }

        return Locks[(StringComparer.OrdinalIgnoreCase.GetHashCode(path) & int.MaxValue) % Locks.Length];
    }

    public static void Write(string path, string text) {
        var temp = path + ".tmp";
        var bytes = Utf8.GetBytes(text);
        lock (LockFor(path)) {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                       FileOptions.WriteThrough)) {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            if (File.Exists(path)) {
                if (File.Exists(path + ".bak")) {
                    File.Delete(path + ".bak");
                }

                File.Move(path, path + ".bak");
            }

            File.Move(temp, path);
        }
    }

    /// <summary>Lee un archivo guardado con <see cref="Write"/> (o uno de sus <see cref="Candidates"/>), sin cruzarse con un guardado.</summary>
    public static string ReadAllText(string path) {
        lock (LockFor(path)) {
            return File.ReadAllText(path);
        }
    }

    /// <summary>Copia un archivo guardado con <see cref="Write"/>, sin cruzarse con un guardado; false si no existe.</summary>
    public static bool Copy(string source, string target) {
        lock (LockFor(source)) {
            if (!File.Exists(source)) {
                return false;
            }

            File.Copy(source, target, true);
            return true;
        }
    }

    /// <summary>
    /// Dónde buscar lo guardado, en orden: el último, su copia anterior y el <c>.tmp</c> que pudo quedar si el juego se
    /// cerró entre mover uno y otro.
    /// </summary>
    public static string[] Candidates(string path) => new[] { path, path + ".bak", path + ".tmp" };
}
