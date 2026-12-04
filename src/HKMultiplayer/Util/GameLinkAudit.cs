using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HKMultiplayer.Util;

/// <summary>
/// Al arrancar, comprueba que el juego tiene todo lo que el mod busca en él por su nombre: los campos y métodos internos
/// guardados en campos estáticos (<see cref="FieldInfo"/>, <see cref="MethodInfo"/>…). Si una versión del juego cambia o
/// quita alguno, la búsqueda da null sin avisar y lo que dependa de él deja de funcionar en silencio; así el registro dice
/// cuál falta. Los ganchos del juego (<c>On.</c>) no cuentan aquí: si falta su método, fallan al ponerse y ya lo dicen.
/// </summary>
internal static class GameLinkAudit {
    private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static void Report() {
        var found = 0;
        var missing = new List<string>();
        var broken = new List<string>();
        Type[] types;
        try {
            types = typeof(GameLinkAudit).Assembly.GetTypes();
        } catch (ReflectionTypeLoadException e) {
            types = e.Types.Where(t => t != null).ToArray();
        }

        foreach (var type in types) {
            if (type.IsGenericTypeDefinition) {
                continue;
            }

            FieldInfo[] links;
            try {
                links = type.GetFields(StaticFields)
                    .Where(f => typeof(MemberInfo).IsAssignableFrom(f.FieldType) && f.IsInitOnly)
                    .ToArray();
            } catch (Exception) {
                continue;
            }

            if (links.Length == 0) {
                continue;
            }

            try {
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            } catch (Exception e) {
                // La clase entera queda inutilizable: lo más probable, algo del juego que ya no existe
                broken.Add($"{Name(type)} ({(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message})");
                continue;
            }

            foreach (var link in links) {
                if (link.GetValue(null) != null) {
                    found++;
                } else {
                    missing.Add($"{Name(type)}.{link.Name}");
                }
            }
        }

        if (missing.Count == 0 && broken.Count == 0) {
            Log.Info($"Enlaces con el juego: los {found} encontrados");
            return;
        }

        Log.Error($"Enlaces con el juego: {found} encontrados y {missing.Count + broken.Count} sin encontrar; lo que dependa " +
                  "de ellos no funcionará (¿otra versión del juego?)");
        foreach (var name in missing) {
            Log.Error($"  Falta en el juego lo que busca {name}");
        }

        foreach (var name in broken) {
            Log.Error($"  No se pudo preparar {name}");
        }
    }

    private static string Name(Type type) => type.FullName?.Replace("HKMultiplayer.", string.Empty) ?? type.Name;
}
