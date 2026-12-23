using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HKMultiplayer.Util;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Hojas de skins y de colores sin tirones: se preparan en otro hilo, con prioridad baja (<see cref="Run{T}"/>), y al hilo del
/// juego solo le queda subirlas a la tarjeta gráfica, en dos cuadros y una a la vez (<see cref="Advance"/>). Crearlas con
/// <c>LoadImage</c> paraba el juego entre 130 y 220 ms por una hoja de 4096x4096.
/// </summary>
internal static class SheetUpload {
    /// <summary>Hojas que se preparan a la vez.</summary>
    private const int MaxWorkers = 2;

    private static readonly Queue<Action> Pending = new();
    private static int _workers;
    private static int _frame = -1;
    private static bool? _bc7;

    /// <summary>Si la tarjeta acepta BC7 (1 byte por píxel, como las hojas del juego; si no, RGBA8, 4 bytes).</summary>
    public static bool Bc7 => _bc7 ??= SystemInfo.SupportsTextureFormat(TextureFormat.BC7);

    /// <summary>Hace un trabajo pesado en otro hilo de prioridad baja, en orden de llegada.</summary>
    public static Task<T> Run<T>(Func<T> work) {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Pending) {
            Pending.Enqueue(() => {
                try {
                    done.SetResult(work());
                } catch (Exception e) {
                    done.SetException(e);
                }
            });
            if (_workers >= MaxWorkers) {
                return done.Task;
            }

            _workers++;
        }

        new Thread(Work) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "HKMultiplayer hojas" }.Start();
        return done.Task;
    }

    private static void Work() {
        while (true) {
            Action next;
            lock (Pending) {
                if (Pending.Count == 0) {
                    _workers--;
                    return;
                }

                next = Pending.Dequeue();
            }

            next();
        }
    }

    /// <summary>
    /// Sube una hoja preparada: en un cuadro se crea la textura y en otro se llena (las dos cosas juntas pasaban de 5 ms). Solo
    /// un paso por cuadro entre todas. True cuando ya está; la hoja preparada se suelta entonces.
    /// </summary>
    public static bool Advance(RawSheet sheet, ref Texture2D texture, string name, FilterMode filter, TextureWrapMode wrap) {
        var frame = Time.frameCount;
        if (_frame == frame) {
            return false;
        }

        _frame = frame;
        var step = FrameCost.Now;
        if (texture == null) {
            texture = new Texture2D(sheet.Width, sheet.Height, sheet.IsBc7 ? TextureFormat.BC7 : TextureFormat.RGBA32, false) {
                name = name, filterMode = filter, wrapMode = wrap
            };
            FrameCost.Step("crear hoja", step);
            return false;
        }

        texture.LoadRawTextureData(sheet.Data, sheet.Length);
        // Sin copia legible en memoria: solo hace falta en la tarjeta
        texture.Apply(false, true);
        sheet.Dispose();
        FrameCost.Step("subir hoja", step);
        return true;
    }

    /// <summary>
    /// Lee los píxeles (RGBA8) de una hoja del juego, que no se pueden leer directamente. Si la tarjeta lo permite, sin esperar
    /// y directos a su sitio: leerla de golpe paraba el juego unos 90 ms. <paramref name="done"/> recibe null si falló; llega en
    /// el hilo del juego.
    /// </summary>
    public static void ReadPixels(Texture texture, Action<RawSheet> done) {
        RawSheet sheet = null;
        RenderTexture target = null;
        try {
            sheet = new RawSheet(texture.width, texture.height, false);
            if (!SystemInfo.supportsAsyncGPUReadback) {
                sheet.Dispose();
                done(RawSheet.From(AtlasRepair.ReadPixels(texture, texture.width, texture.height), texture.width, texture.height));
                return;
            }

            target = RenderTexture.GetTemporary(sheet.Width, sheet.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(texture, target);
            NativeArray<byte> output;
            unsafe {
                output = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>((void*) sheet.Data, sheet.Length, Allocator.None);
            }

            // El aviso guarda la hoja: no se suelta mientras la tarjeta escribe en ella
            AsyncGPUReadback.RequestIntoNativeArray(ref output, target, 0, TextureFormat.RGBA32, request => {
                RenderTexture.ReleaseTemporary(target);
                if (request.hasError) {
                    sheet.Dispose();
                }

                done(request.hasError ? null : sheet);
            });
        } catch (Exception e) {
            Log.Warn($"No se pudo leer la hoja {(texture != null ? texture.name : "?")}: {e.Message}");
            sheet?.Dispose();
            if (target != null) {
                RenderTexture.ReleaseTemporary(target);
            }

            done(null);
        }
    }
}

/// <summary>Paso a y desde los píxeles de Unity (lo demás, en <c>SkinImage.cs</c>, no depende de Unity).</summary>
internal sealed partial class RawSheet {
    /// <summary>Una hoja RGBA8 con una copia de esos píxeles.</summary>
    public static unsafe RawSheet From(Color32[] pixels, int width, int height) {
        if (pixels.Length != width * height) {
            throw new ArgumentException("los píxeles no son de ese tamaño");
        }

        var sheet = new RawSheet(width, height, false);
        fixed (Color32* from = pixels) {
            Buffer.MemoryCopy(from, (void*) sheet.Data, sheet.Length, sheet.Length);
        }

        return sheet;
    }

    /// <summary>Copia de los píxeles de una hoja RGBA8, para compararla o guardarla.</summary>
    public unsafe Color32[] ToPixels() {
        var pixels = new Color32[Width * Height];
        fixed (Color32* to = pixels) {
            Buffer.MemoryCopy((void*) Data, to, Length, Length);
        }

        return pixels;
    }
}
