using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using HKMultiplayer.Game.Features;

namespace HKMultiplayer.Tests;

/// <summary>Imágenes de las skins: decodificar PNG (filas al revés, filtros, paleta) y comprimir a BC7 sin perder calidad visible.</summary>
public static partial class Program {
    private static void RunSkinImageTests() {
        Run("Skins: PNG RGBA, RGB y de paleta se decodifican exactos y con las filas al revés", SkinPngDecodesExact);
        Run("Skins: un PNG corrupto o no soportado da null sin lanzar", SkinPngRejectsBad);
        Run("Skins: BC7 modo 6 con error pequeño, planos exactos y ancla < 8", SkinBc7Quality);
        Run("Skins: BC7 rechaza lados que no son múltiplos de 4 y mide una hoja grande", SkinBc7BigSheet);
        Run("Skins: BC7 da los mismos bytes de siempre", SkinBc7Golden);
        Run("Skins: decodificar directo a textura da lo mismo que PNG entero y luego BC7", SkinDecodeForTexture);
    }

    // ---- Un codificador de PNG mínimo para las pruebas ----
    private static uint SkinCrc(byte[] data, int from, int count) {
        var crc = 0xFFFFFFFFu;
        for (var i = from; i < from + count; i++) {
            crc ^= data[i];
            for (var k = 0; k < 8; k++) {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static void SkinPutU32(Stream s, uint v) {
        s.WriteByte((byte) (v >> 24));
        s.WriteByte((byte) (v >> 16));
        s.WriteByte((byte) (v >> 8));
        s.WriteByte((byte) v);
    }

    private static void SkinChunk(Stream s, string type, byte[] data) {
        var body = new byte[4 + data.Length];
        for (var i = 0; i < 4; i++) {
            body[i] = (byte) type[i];
        }

        Buffer.BlockCopy(data, 0, body, 4, data.Length);
        SkinPutU32(s, (uint) data.Length);
        s.Write(body, 0, body.Length);
        SkinPutU32(s, SkinCrc(body, 0, body.Length));
    }

    private static int SkinPaeth(int a, int b, int c) {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static byte[] SkinSlice(byte[] source, int from, int count) {
        var copy = new byte[count];
        Buffer.BlockCopy(source, from, copy, 0, count);
        return copy;
    }

    /// <summary>PNG con los píxeles de arriba abajo (bpp bytes por píxel) y un filtro distinto por fila (fila % 5).</summary>
    private static byte[] SkinMakePng(byte[] topDown, int w, int h, int colorType, byte[] palette = null, byte[] trns = null,
        bool interlaced = false) {
        var bpp = colorType == 6 ? 4 : colorType == 2 ? 3 : 1;
        var stride = w * bpp;
        var filtered = new byte[(stride + 1) * h];
        for (var y = 0; y < h; y++) {
            var filter = y % 5;
            filtered[y * (stride + 1)] = (byte) filter;
            for (var i = 0; i < stride; i++) {
                int cur = topDown[y * stride + i];
                int left = i >= bpp ? topDown[y * stride + i - bpp] : 0;
                int up = y > 0 ? topDown[(y - 1) * stride + i] : 0;
                int upLeft = y > 0 && i >= bpp ? topDown[(y - 1) * stride + i - bpp] : 0;
                var predicted = filter == 0 ? 0 : filter == 1 ? left : filter == 2 ? up : filter == 3 ? (left + up) >> 1 : SkinPaeth(left, up, upLeft);
                filtered[y * (stride + 1) + 1 + i] = (byte) (cur - predicted);
            }
        }

        var compressed = new MemoryStream();
        compressed.WriteByte(0x78);
        compressed.WriteByte(0x9C);
        using (var deflate = new DeflateStream(compressed, CompressionMode.Compress, true)) {
            deflate.Write(filtered, 0, filtered.Length);
        }

        uint a = 1, b = 0;
        foreach (var v in filtered) {
            a = (a + v) % 65521;
            b = (b + a) % 65521;
        }

        SkinPutU32(compressed, (b << 16) | a);

        var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var header = new MemoryStream();
        SkinPutU32(header, (uint) w);
        SkinPutU32(header, (uint) h);
        header.Write(new byte[] { 8, (byte) colorType, 0, 0, (byte) (interlaced ? 1 : 0) }, 0, 5);
        SkinChunk(png, "IHDR", header.ToArray());
        if (palette != null) {
            SkinChunk(png, "PLTE", palette);
        }

        if (trns != null) {
            SkinChunk(png, "tRNS", trns);
        }

        SkinChunk(png, "tEXt", new byte[] { 65, 0, 66 });
        // Los datos partidos en dos IDAT
        var all = compressed.ToArray();
        var half = all.Length / 2;
        SkinChunk(png, "IDAT", SkinSlice(all, 0, half));
        SkinChunk(png, "IDAT", SkinSlice(all, half, all.Length - half));
        SkinChunk(png, "IEND", new byte[0]);
        return png.ToArray();
    }

    private static void SkinPngDecodesExact() {
        const int w = 37, h = 23;
        var rnd = new Random(5);

        // RGBA
        var rgba = new byte[w * h * 4];
        rnd.NextBytes(rgba);
        CheckSkinPng(SkinMakePng(rgba, w, h, 6), w, h, rgba, 4, null, null);

        // RGB: alpha 255
        var rgb = new byte[w * h * 3];
        rnd.NextBytes(rgb);
        CheckSkinPng(SkinMakePng(rgb, w, h, 2), w, h, rgb, 3, null, null);

        // Paleta con tRNS en las primeras entradas
        var palette = new byte[10 * 3];
        rnd.NextBytes(palette);
        var trns = new byte[] { 0, 128, 7 };
        var indices = new byte[w * h];
        for (var i = 0; i < indices.Length; i++) {
            indices[i] = (byte) rnd.Next(10);
        }

        CheckSkinPng(SkinMakePng(indices, w, h, 3, palette, trns), w, h, indices, 1, palette, trns);
    }

    private static void CheckSkinPng(byte[] png, int w, int h, byte[] topDown, int bpp, byte[] palette, byte[] trns) {
        var decoded = SkinImage.DecodePng(png, out var dw, out var dh);
        Assert(decoded != null && dw == w && dh == h, "no se decodificó o midió otra cosa");
        for (var y = 0; y < h; y++) {
            for (var x = 0; x < w; x++) {
                var expected = new byte[4];
                var src = (y * w + x) * bpp;
                if (bpp == 4) {
                    Array.Copy(topDown, src, expected, 0, 4);
                } else if (bpp == 3) {
                    Array.Copy(topDown, src, expected, 0, 3);
                    expected[3] = 255;
                } else {
                    int index = topDown[src];
                    Array.Copy(palette, index * 3, expected, 0, 3);
                    expected[3] = index < trns.Length ? trns[index] : (byte) 255;
                }

                // La fila 0 del resultado es la de abajo de la imagen
                var at = ((h - 1 - y) * w + x) * 4;
                for (var c = 0; c < 4; c++) {
                    Assert(decoded[at + c] == expected[c], $"tipo {bpp}: píxel {x},{y} canal {c} da {decoded[at + c]} y era {expected[c]}");
                }
            }
        }
    }

    private static void SkinPngRejectsBad() {
        var rgba = new byte[8 * 8 * 4];
        new Random(2).NextBytes(rgba);
        var good = SkinMakePng(rgba, 8, 8, 6);
        Assert(SkinImage.DecodePng(good, out _, out _) != null, "el PNG bueno no se decodificó");

        Assert(SkinImage.DecodePng(null, out _, out _) == null, "null no dio null");
        Assert(SkinImage.DecodePng(new byte[0], out _, out _) == null, "vacío no dio null");

        // Truncado en varios puntos
        for (var cut = 0; cut < good.Length; cut += 7) {
            var part = SkinSlice(good, 0, cut);
            Assert(SkinImage.DecodePng(part, out var w, out var h) == null && w == 0 && h == 0, $"truncado a {cut} bytes no dio null");
        }

        // Bytes cambiados al azar: nunca lanza (el resultado puede ser null o una imagen)
        var rnd = new Random(9);
        for (var i = 0; i < 2000; i++) {
            var bad = (byte[]) good.Clone();
            for (var k = 0; k < 1 + rnd.Next(4); k++) {
                bad[rnd.Next(bad.Length)] = (byte) rnd.Next(256);
            }

            SkinImage.DecodePng(bad, out _, out _);
        }

        // Longitud de chunk descomunal, entrelazado, lado enorme, 16 bits y firma mala
        var huge = (byte[]) good.Clone();
        huge[8] = 0xFF;
        Assert(SkinImage.DecodePng(huge, out _, out _) == null, "longitud de chunk enorme no dio null");
        Assert(SkinImage.DecodePng(SkinMakePng(rgba, 8, 8, 6, interlaced: true), out _, out _) == null, "entrelazado no dio null");
        var wide = (byte[]) good.Clone();
        wide[16] = 0x7F;
        Assert(SkinImage.DecodePng(wide, out _, out _) == null, "ancho enorme no dio null");
        var deep = (byte[]) good.Clone();
        deep[24] = 16;
        Assert(SkinImage.DecodePng(deep, out _, out _) == null, "16 bits no dio null");
        var signature = (byte[]) good.Clone();
        signature[1] = 0;
        Assert(SkinImage.DecodePng(signature, out _, out _) == null, "firma mala no dio null");

        // Datos descomprimidos de menos: se declara más alto de lo que hay
        var tall = SkinMakePng(rgba, 8, 8, 6);
        tall[23] = 9;
        Assert(SkinImage.DecodePng(tall, out _, out _) == null, "datos de menos no dio null");
    }

    /// <summary>Imagen de prueba de abajo arriba, como la devuelve DecodePng.</summary>
    private static byte[] SkinTestImage(int w, int h) {
        var img = new byte[w * h * 4];
        for (var y = 0; y < h; y++) {
            for (var x = 0; x < w; x++) {
                var at = (y * w + x) * 4;
                if (x < w / 4) {
                    // Degradado horizontal y vertical con alpha total
                    img[at] = (byte) (x * 255 / (w / 4));
                    img[at + 1] = (byte) (y * 255 / h);
                    img[at + 2] = (byte) ((x + y) * 255 / (w / 4 + h));
                    img[at + 3] = 255;
                } else if (x < w / 2) {
                    // Borde con alpha: círculo opaco sobre transparente
                    var dx = x - w * 3 / 8;
                    var dy = y - h / 2;
                    var inside = dx * dx + dy * dy < (w / 10) * (w / 10);
                    img[at] = 220;
                    img[at + 1] = 80;
                    img[at + 2] = 40;
                    img[at + 3] = (byte) (inside ? 255 : 0);
                } else if (x < w * 3 / 4) {
                    // Color plano
                    img[at] = 12;
                    img[at + 1] = 200;
                    img[at + 2] = 99;
                    img[at + 3] = 255;
                } else {
                    // Totalmente transparente, con color basura
                    img[at] = (byte) (x * 7);
                    img[at + 1] = (byte) (y * 3);
                    img[at + 2] = 255;
                    img[at + 3] = 0;
                }
            }
        }

        return img;
    }

    private static void SkinBc7Quality() {
        const int w = 128, h = 64;
        var img = SkinTestImage(w, h);
        var bc7 = SkinImage.EncodeBc7(img, w, h);
        Assert(bc7 != null && bc7.Length == w * h, "el tamaño de BC7 no es 1 byte por píxel");

        double squared = 0;
        long samples = 0;
        var block = new byte[64];
        var flatExact = true;
        for (var by = 0; by < h / 4; by++) {
            for (var bx = 0; bx < w / 4; bx++) {
                Assert(SkinImage.DecodeBc7Mode6Block(bc7, (by * (w / 4) + bx) * 16, block, out var anchor), "un bloque no es de modo 6");
                Assert(anchor < 8, $"ancla {anchor} >= 8 en el bloque {bx},{by}");
                for (var i = 0; i < 16; i++) {
                    var at = ((by * 4 + (i >> 2)) * w + bx * 4 + (i & 3)) * 4;
                    if (img[at + 3] > 0) {
                        for (var c = 0; c < 3; c++) {
                            var d = block[i * 4 + c] - img[at + c];
                            squared += d * d;
                            samples++;
                        }
                    }

                    // Alpha: transparente sigue transparente, opaco sigue opaco
                    Assert(img[at + 3] != 0 || block[i * 4 + 3] <= 2, "un píxel transparente salió visible");
                    Assert(img[at + 3] != 255 || block[i * 4 + 3] >= 253, "un píxel opaco salió transparente");
                    if (bx * 4 >= w / 2 && bx * 4 + 3 < w * 3 / 4) {
                        for (var c = 0; c < 3; c++) {
                            flatExact &= Math.Abs(block[i * 4 + c] - img[at + c]) <= 2;
                        }
                    }
                }
            }
        }

        var mse = squared / samples;
        var psnr = mse < 1e-9 ? 99 : 10 * Math.Log10(255.0 * 255.0 / mse);
        Console.Write($"[PSNR {psnr:0.0} dB] ");
        Assert(psnr > 35, $"PSNR {psnr:0.0} dB, menos de 35");
        Assert(flatExact, "un color plano no salió exacto (±2)");
    }

    /// <summary>Imagen variada (degradados, ruido, bordes de alpha, planos y transparente) para fijar la salida exacta.</summary>
    private static byte[] SkinGoldenImage(int w, int h) {
        var rnd = new Random(11);
        var img = new byte[w * h * 4];
        for (var y = 0; y < h; y++) {
            for (var x = 0; x < w; x++) {
                var at = (y * w + x) * 4;
                var zone = ((x / 16) + (y / 16) * 3) % 5;
                img[at] = (byte) (zone == 0 ? rnd.Next(256) : x * 3 + y);
                img[at + 1] = (byte) (zone == 1 ? 40 : (y * 5) ^ x);
                img[at + 2] = (byte) (zone == 2 ? 200 : rnd.Next(64) + x);
                img[at + 3] = (byte) (zone == 3 ? 0 : zone == 4 ? rnd.Next(256) : 255);
            }
        }

        return img;
    }

    private static string SkinSha(byte[] data) {
        using var sha = System.Security.Cryptography.SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty);
    }

    private const string SkinGoldenBc7 =
        "0FEBEAA046550F6D50ABC2C261D61597DB189502BC4A0AB01507E692F5B2D332F2917D94E1ADAEBA2E80DFE62488B4812066C573B445E4B804681296C53027A9";

    private static void SkinBc7Golden() {
        var hash = SkinSha(SkinImage.EncodeBc7(SkinGoldenImage(256, 128), 256, 128)) + SkinSha(SkinImage.EncodeBc7(SkinTestImage(128, 64), 128, 64));
        Console.Write($"[{hash}] ");
        Assert(hash == SkinGoldenBc7, "la salida de BC7 cambió");
    }

    private static void SkinDecodeForTexture() {
        // RGBA, RGB y paleta, con lados múltiplos de 4 (sale BC7) y sin serlo (sale RGBA)
        foreach (var (w, h) in new[] { (256, 128), (36, 20), (30, 22), (4, 4) }) {
            var img = SkinGoldenImage(w, h);
            var topDown = new byte[w * h * 4];
            for (var y = 0; y < h; y++) {
                Buffer.BlockCopy(img, y * w * 4, topDown, y * w * 4, w * 4);
            }

            var rgb = new byte[w * h * 3];
            var indexed = new byte[w * h];
            for (var i = 0; i < w * h; i++) {
                rgb[i * 3] = topDown[i * 4];
                rgb[i * 3 + 1] = topDown[i * 4 + 1];
                rgb[i * 3 + 2] = topDown[i * 4 + 2];
                indexed[i] = (byte) (topDown[i * 4] % 7);
            }

            var palette = new byte[7 * 3];
            for (var i = 0; i < palette.Length; i++) {
                palette[i] = (byte) (i * 37);
            }

            foreach (var png in new[] {
                         SkinMakePng(topDown, w, h, 6), SkinMakePng(rgb, w, h, 2),
                         SkinMakePng(indexed, w, h, 3, palette, new byte[] { 0, 128, 255 })
                     }) {
                var full = SkinImage.DecodePng(png, out var fw, out var fh);
                Assert(full != null && fw == w && fh == h, $"{w}x{h}: DecodePng falló");
                var multiple = w % 4 == 0 && h % 4 == 0;
                var expected = multiple ? SkinImage.EncodeBc7(full, w, h) : full;
                using (var direct = SkinImage.Prepare(png, true)) {
                    Assert(direct != null && direct.Width == w && direct.Height == h && direct.IsBc7 == multiple, $"{w}x{h}: Prepare falló");
                    Assert(SkinSha(SheetBytes(direct)) == SkinSha(expected), $"{w}x{h}: el resultado directo no es igual");
                }

                using (var plain = SkinImage.Prepare(png, false)) {
                    Assert(!plain.IsBc7 && SkinSha(SheetBytes(plain)) == SkinSha(full), $"{w}x{h}: sin BC7 no da el RGBA entero");
                }

                // Desde una imagen ya en memoria (las hojas recoloreadas o reparadas): lo mismo que desde el PNG
                using var rows = SkinImage.Prepare(w, h, true, (y, row) => Buffer.BlockCopy(full, y * w * 4, row, 0, w * 4));
                Assert(rows.IsBc7 == multiple && SkinSha(SheetBytes(rows)) == SkinSha(expected), $"{w}x{h}: por filas no da lo mismo");
            }
        }

        // Lo que se rechaza sigue dando null
        var good = SkinMakePng(SkinGoldenImage(8, 8), 8, 8, 6);
        Assert(SkinImage.Prepare(null, true) == null, "null no dio null");
        for (var cut = 0; cut < good.Length; cut += 7) {
            Assert(SkinImage.Prepare(SkinSlice(good, 0, cut), true) == null, $"truncado a {cut} no dio null");
        }
    }

    private static byte[] SheetBytes(RawSheet sheet) {
        var bytes = new byte[sheet.Length];
        Marshal.Copy(sheet.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    private static void SkinBc7BigSheet() {
        Assert(SkinImage.EncodeBc7(new byte[6 * 8 * 4], 6, 8) == null, "aceptó un ancho que no es múltiplo de 4");
        Assert(SkinImage.EncodeBc7(new byte[8 * 6 * 4], 8, 6) == null, "aceptó un alto que no es múltiplo de 4");

        const int side = 4096;
        var rnd = new Random(3);
        var img = new byte[side * side * 4];
        // Algo parecido a una hoja: un tercio transparente y el resto con degradados y ruido suave
        for (var y = 0; y < side; y++) {
            for (var x = 0; x < side; x++) {
                var at = (y * side + x) * 4;
                if (((x / 64) + (y / 64)) % 3 == 0) {
                    continue;
                }

                img[at] = (byte) ((x >> 4) + rnd.Next(3));
                img[at + 1] = (byte) ((y >> 4) + rnd.Next(3));
                img[at + 2] = (byte) (x ^ y);
                img[at + 3] = 255;
            }
        }

        var watch = Stopwatch.StartNew();
        var bc7 = SkinImage.EncodeBc7(img, side, side);
        Console.Write($"[4096x4096 en {watch.ElapsedMilliseconds} ms] ");
        Assert(bc7 != null && bc7.Length == side * side, "no salió BC7 de la hoja grande");
        Assert(watch.ElapsedMilliseconds < 15000, "codificar una hoja de 4096x4096 tardó más de 15 s");
    }
}
