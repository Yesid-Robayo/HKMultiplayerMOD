using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;

namespace HKMultiplayer.Util;

/// <summary>
/// Prepara el código del mod en otro hilo al llegar al menú principal. El juego compila cada función la primera vez que
/// se usa, en su propio hilo: la primera vez que llegaba un compañero o se guardaba el mundo eran cientos a la vez, y el
/// juego se paraba entre 10 y 50 ms.
/// </summary>
internal static class Warmup {
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                     BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static bool Started { get; private set; }

    /// <summary>
    /// Empieza, una sola vez. <paramref name="root"/> es el objeto del que cuelgan los sistemas del mod. Llamar en el hilo del
    /// juego.
    /// </summary>
    public static void Start(object root) {
        if (Started) {
            return;
        }

        Started = true;
        try {
            // Compilar una función ejecuta antes la preparación estática de su clase, y la que use Unity solo vale en el hilo
            // del juego. Solo entran las clases que no tienen, y las que ya la hicieron: las de los objetos que ya existen
            var ready = new HashSet<Type>();
            Collect(root, ready, 0);
            new Thread(() => Compile(ready)) {
                IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "HKMultiplayer preparar"
            }.Start();
        } catch (Exception e) {
            Log.Warn($"No se pudo preparar el código del mod por adelantado: {e.Message}");
        }
    }

    private static void Collect(object value, HashSet<Type> ready, int depth) {
        var type = value.GetType();
        if (type.Assembly != typeof(Warmup).Assembly || !ready.Add(type) || depth >= 4) {
            return;
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)) {
            if (field.FieldType.Assembly == type.Assembly && !field.FieldType.IsValueType && field.GetValue(value) is { } child) {
                Collect(child, ready, depth + 1);
            }
        }
    }

    private static void Compile(HashSet<Type> ready) {
        var watch = Stopwatch.StartNew();
        var methods = 0;
        var failed = 0;
        foreach (var type in typeof(Warmup).Assembly.GetTypes()) {
            if (type.ContainsGenericParameters || type.IsInterface ||
                type.Namespace?.EndsWith(".Testing", StringComparison.Ordinal) == true ||
                type.TypeInitializer != null && !ready.Contains(type) && !type.Name.StartsWith("<>c", StringComparison.Ordinal)) {
                continue;
            }

            foreach (var method in type.GetMethods(All)) {
                Compile(method, ref methods, ref failed);
            }

            foreach (var constructor in type.GetConstructors(All & ~BindingFlags.Static)) {
                Compile(constructor, ref methods, ref failed);
            }
        }

        try {
            Game.World.WorldStore.Prewarm();
        } catch (Exception e) {
            Log.Warn($"No se pudo ensayar el guardado por adelantado: {e.Message}");
        }

        Log.Info($"Código del mod preparado: {methods} funciones en {watch.ElapsedMilliseconds} ms, en otro hilo" +
                 (failed > 0 ? $" ({failed} sin preparar)" : string.Empty));
    }

    private static void Compile(MethodBase method, ref int methods, ref int failed) {
        if (method.IsAbstract || method.ContainsGenericParameters ||
            (method.Attributes & MethodAttributes.PinvokeImpl) != 0 ||
            (method.GetMethodImplementationFlags() & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) {
            return;
        }

        try {
            method.MethodHandle.GetFunctionPointer();
            methods++;
        } catch (Exception) {
            failed++;
        }
    }
}
