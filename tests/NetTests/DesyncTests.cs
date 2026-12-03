using System;
using System.Collections.Generic;
using System.Linq;
using HKMultiplayer.Net;
using HKMultiplayer.Session;

namespace HKMultiplayer.Tests;

/// <summary>Detección de desincronía: el resumen por cubos, sus mensajes y la regla del anfitrión (sin el juego).</summary>
public static partial class Program {
    private static void RunDesyncTests() {
        Run("Desincronía: el resumen no depende del orden de las entradas", DigestIgnoresOrder);
        Run("Desincronía: un cambio en una clave solo cambia su cubo", DigestChangeTouchesOneBucket);
        Run("Desincronía: resumen, petición y detalle de ida y vuelta", DesyncRoundTrip);
        Run("Desincronía: detalle largo en varios mensajes", DesyncDetailSplitsInParts);
        Run("Desincronía: mensajes mal formados se rechazan", DesyncRejectsMalformed);
        Run("Desincronía: un cubo cuenta tras 2 comparaciones seguidas", DesyncNeedsTwoRounds);
        Run("Desincronía: comparar el detalle (y un detalle recortado)", DesyncDiffFindsKeys);
        Run("Desincronía: límite de avisos por clave y por minuto", DesyncWarnLimiterRules);
    }

    private static List<DigestEntry> SampleEntries(int count) {
        var list = new List<DigestEntry>();
        for (var i = 0; i < count; i++) {
            list.Add(new DigestEntry(i % 3 == 0 ? $"en:{i:x8}" : i % 3 == 1 ? $"pd:flag{i}" : $"sb:Room_{i}", i * 7 % 5));
        }

        return list;
    }

    private static StateDigest DigestOf(IEnumerable<DigestEntry> entries) {
        var digest = new StateDigest();
        foreach (var entry in entries) {
            digest.Add(entry.Key, entry.Value);
        }

        return digest;
    }

    private static PacketWriter NewWriter(byte[] buffer, int limit = 1000) {
        var writer = new PacketWriter();
        writer.Reset(buffer, 0, limit);
        return writer;
    }

    private static PacketReader NewReader(byte[] buffer, int length) {
        var reader = new PacketReader();
        reader.Reset(buffer, 0, length);
        return reader;
    }

    private static void DigestIgnoresOrder() {
        var entries = SampleEntries(300);
        var a = DigestOf(entries);
        var shuffled = entries.OrderBy(e => StateDigest.KeyHash(e.Key + "x")).ToList();
        var b = DigestOf(shuffled);
        Assert(a.Total == b.Total && a.Count == b.Count, "el total depende del orden");
        Assert(a.Sums.SequenceEqual(b.Sums), "los cubos dependen del orden");
        Assert(a.Total == a.Sums.Aggregate(0UL, (x, y) => unchecked(x + y)), "el total no es la suma de los cubos");
        var empty = new StateDigest();
        Assert(empty.Total == 0 && empty.Sums.All(s => s == 0), "el resumen vacío no es cero");
        // Se reparte en varios cubos (no todo en uno)
        Assert(a.Sums.Count(s => s != 0) > 24, "las entradas se reparten mal entre cubos");
    }

    private static void DigestChangeTouchesOneBucket() {
        var entries = SampleEntries(200);
        var before = DigestOf(entries);
        var changed = entries.ToList();
        var index = 57;
        changed[index] = new DigestEntry(changed[index].Key, changed[index].Value + 1);
        var after = DigestOf(changed);
        var different = new List<int>();
        before.DifferentBuckets(after, different);
        Assert(different.Count == 1 && different[0] == StateDigest.BucketOf(changed[index].Key),
            $"cubos distintos: {string.Join(",", different)}");
        // Quitar una entrada también cambia solo su cubo
        var removed = entries.Where((_, i) => i != 10).ToList();
        before.DifferentBuckets(DigestOf(removed), different);
        Assert(different.Count == 1 && different[0] == StateDigest.BucketOf(entries[10].Key), "quitar una entrada tocó otros cubos");
        // El mismo valor con otra clave y la misma clave con otro valor no se confunden
        Assert(StateDigest.EntryHash(StateDigest.KeyHash("a"), 1) != StateDigest.EntryHash(StateDigest.KeyHash("a"), 0), "valores iguales");
        Assert(StateDigest.EntryHash(StateDigest.KeyHash("a"), 1) != StateDigest.EntryHash(StateDigest.KeyHash("b"), 1), "claves iguales");
    }

    private static void DesyncRoundTrip() {
        var buffer = new byte[1200];
        var digest = DigestOf(SampleEntries(150));
        var writer = NewWriter(buffer);
        DesyncWire.WriteDigest(writer, "Crossroads_01", 41, DesyncWire.FlagForce, digest);
        Assert(writer.Length < 400, $"el resumen ocupa {writer.Length} bytes");
        var read = new StateDigest();
        Assert(DesyncWire.TryReadDigest(NewReader(buffer, writer.Length), read, out var scene, out var round, out var flags), "no se leyó el resumen");
        Assert(scene == "Crossroads_01" && round == 41 && flags == DesyncWire.FlagForce, "cabecera distinta");
        Assert(read.Total == digest.Total && read.Count == digest.Count && read.Sums.SequenceEqual(digest.Sums), "resumen distinto");

        writer = NewWriter(buffer);
        DesyncWire.WriteRequest(writer, "Crossroads_01", 41, new[] { 3, 9, 31 });
        var buckets = new List<int>();
        Assert(DesyncWire.TryReadRequest(NewReader(buffer, writer.Length), buckets, out scene, out round), "no se leyó la petición");
        Assert(scene == "Crossroads_01" && round == 41 && buckets.SequenceEqual(new[] { 3, 9, 31 }), "petición distinta");

        var entries = new List<DigestEntry> { new("en:0000abcd", 1), new("pd:hasDash", 1), new("sr:Rock", -3) };
        writer = NewWriter(buffer);
        var next = 0;
        DesyncWire.WriteDetailPart(writer, "Crossroads_01", 41, 17, entries, true, ref next);
        Assert(next == 3, "no escribió todas las entradas");
        var back = new List<DigestEntry>();
        Assert(DesyncWire.TryReadDetailPart(NewReader(buffer, writer.Length), back, out scene, out round, out var bucket, out var last,
            out var truncated), "no se leyó el detalle");
        Assert(scene == "Crossroads_01" && round == 41 && bucket == 17 && last && truncated, "cabecera del detalle distinta");
        Assert(back.Count == 3 && back.Select(e => (e.Key, e.Value)).SequenceEqual(entries.Select(e => (e.Key, e.Value))), "entradas distintas");
    }

    private static void DesyncDetailSplitsInParts() {
        // 64 claves de unos 90 caracteres no caben en un mensaje de 1000 bytes: salen en varios y se vuelven a juntar
        var entries = new List<DigestEntry>();
        for (var i = 0; i < 80; i++) {
            entries.Add(new DigestEntry("pd:" + new string('k', 80) + i.ToString("D3"), i));
        }

        var buffer = new byte[1200];
        var back = new List<DigestEntry>();
        var next = 0;
        var parts = 0;
        var sawLast = false;
        do {
            var writer = NewWriter(buffer);
            DesyncWire.WriteDetailPart(writer, "Town", 1, 5, entries, true, ref next);
            Assert(writer.Length <= 1000, $"un mensaje ocupa {writer.Length}");
            Assert(DesyncWire.TryReadDetailPart(NewReader(buffer, writer.Length), back, out _, out _, out _, out var last, out _), "parte ilegible");
            parts++;
            sawLast = last;
            Assert(last == (next >= 64), "marca de fin mal puesta");
        } while (next < 64);

        Assert(parts > 1 && sawLast, $"{parts} partes");
        Assert(back.Count == StateDigest.MaxDetailEntries, $"llegaron {back.Count} entradas, el máximo es 64");
    }

    private static void DesyncRejectsMalformed() {
        var buffer = new byte[1200];
        var digest = DigestOf(SampleEntries(40));
        var writer = NewWriter(buffer);
        DesyncWire.WriteDigest(writer, "Town", 1, 0, digest);
        var good = writer.Length;
        var read = new StateDigest();

        // Cortado a la mitad
        Assert(!DesyncWire.TryReadDigest(NewReader(buffer, good / 2), read, out _, out _, out _), "aceptó un resumen cortado");
        // Total que no es la suma de los cubos
        var tampered = (byte[]) buffer.Clone();
        tampered[good - 1] ^= 0x40;
        Assert(!DesyncWire.TryReadDigest(NewReader(tampered, good), read, out _, out _, out _), "aceptó un total alterado");
        // Otro número de cubos
        tampered = (byte[]) buffer.Clone();
        var bucketCountAt = 1 + "Town".Length + 2 + 1 + 2;
        tampered[bucketCountAt] = 16;
        Assert(!DesyncWire.TryReadDigest(NewReader(tampered, good), read, out _, out _, out _), "aceptó 16 cubos");
        // Bits de marca desconocidos
        tampered = (byte[]) buffer.Clone();
        tampered[1 + "Town".Length + 2] = 0x80;
        Assert(!DesyncWire.TryReadDigest(NewReader(tampered, good), read, out _, out _, out _), "aceptó marcas desconocidas");
        // Sala vacía, demasiado larga o con caracteres de control
        foreach (var scene in new[] { "", new string('a', 129), "Town\nWarn: falso" }) {
            writer = NewWriter(buffer, 1200);
            DesyncWire.WriteDigest(writer, scene, 1, 0, digest);
            Assert(!DesyncWire.TryReadDigest(NewReader(buffer, writer.Length), read, out _, out _, out _), $"aceptó la sala «{scene.Length}»");
        }

        var buckets = new List<int>();
        // Petición con cubo fuera de rango, repetido, sin cubos o con demasiados
        foreach (var bad in new[] { new[] { 32 }, new[] { 4, 4 }, new int[0], Enumerable.Range(0, 9).ToArray(), new[] { 255 } }) {
            writer = NewWriter(buffer);
            writer.WriteString("Town");
            writer.WriteUShort(1);
            writer.WriteByte((byte) bad.Length);
            foreach (var b in bad) {
                writer.WriteByte((byte) b);
            }

            Assert(!DesyncWire.TryReadRequest(NewReader(buffer, writer.Length), buckets, out _, out _), $"aceptó una petición con {bad.Length} cubos");
        }

        // Detalle con más de 64 entradas, cubo inválido, clave con control, vacía o demasiado larga
        var parts = new List<DigestEntry>();
        writer = NewWriter(buffer);
        writer.WriteString("Town");
        writer.WriteUShort(1);
        writer.WriteByte(3);
        writer.WriteByte(65);
        writer.WriteByte(1);
        Assert(!DesyncWire.TryReadDetailPart(NewReader(buffer, writer.Length), parts, out _, out _, out _, out _, out _), "aceptó 65 entradas");
        writer = NewWriter(buffer);
        writer.WriteString("Town");
        writer.WriteUShort(1);
        writer.WriteByte(32);
        writer.WriteByte(0);
        writer.WriteByte(1);
        Assert(!DesyncWire.TryReadDetailPart(NewReader(buffer, writer.Length), parts, out _, out _, out _, out _, out _), "aceptó el cubo 32");
        foreach (var key in new[] { "", "pd:a\u0001b", new string('k', 97) }) {
            parts.Clear();
            writer = NewWriter(buffer);
            writer.WriteString("Town");
            writer.WriteUShort(1);
            writer.WriteByte(3);
            writer.WriteByte(1);
            writer.WriteByte(1);
            writer.WriteString(key);
            writer.WriteInt(1);
            Assert(!DesyncWire.TryReadDetailPart(NewReader(buffer, writer.Length), parts, out _, out _, out _, out _, out _), $"aceptó una clave de {key.Length} caracteres");
        }
    }

    private static void DesyncNeedsTwoRounds() {
        var host = DigestOf(SampleEntries(100));
        var guestEntries = SampleEntries(100);
        guestEntries[40] = new DigestEntry(guestEntries[40].Key, guestEntries[40].Value + 9);
        var guest = DigestOf(guestEntries);
        var bucket = StateDigest.BucketOf(guestEntries[40].Key);
        var tracker = new DesyncTracker();
        var request = new List<int>();

        // Una sola comparación distinta: puede ser lo que va de camino
        tracker.Compare(7, "Town", host, guest, false, 10f, request);
        Assert(request.Count == 0, "pidió el detalle con una sola comparación");
        // La segunda seguida confirma el cubo
        tracker.Compare(7, "Town", host, guest, false, 12f, request);
        Assert(request.SequenceEqual(new[] { bucket }), $"pidió {string.Join(",", request)}");
        // Sigue distinto, pero ya se pidió: no se vuelve a pedir enseguida
        tracker.Compare(7, "Town", host, guest, false, 14f, request);
        Assert(request.Count == 0, "volvió a pedir antes de la espera");
        tracker.Compare(7, "Town", host, guest, false, 12f + DesyncTracker.RequestBackoff + 0.1f, request);
        Assert(request.SequenceEqual(new[] { bucket }), "no volvió a pedir pasada la espera");

        // Una diferencia que desaparece entre comparaciones no cuenta
        tracker = new DesyncTracker();
        tracker.Compare(7, "Town", host, guest, false, 1f, request);
        tracker.Compare(7, "Town", host, host, false, 3f, request);
        tracker.Compare(7, "Town", host, guest, false, 5f, request);
        Assert(request.Count == 0, "contó dos comparaciones no seguidas");

        // Cambiar de sala reinicia la cuenta, y cada jugador lleva la suya
        tracker = new DesyncTracker();
        tracker.Compare(7, "Town", host, guest, false, 1f, request);
        tracker.Compare(7, "Room2", host, guest, false, 3f, request);
        Assert(request.Count == 0, "arrastró la sospecha a otra sala");
        tracker.Compare(8, "Room2", host, guest, false, 4f, request);
        Assert(request.Count == 0, "mezcló dos jugadores");

        // La orden de prueba no espera
        tracker.Compare(9, "Town", host, guest, true, 5f, request);
        Assert(request.SequenceEqual(new[] { bucket }), "la comparación forzada esperó");
        // Iguales: nada que pedir
        tracker.Compare(9, "Town", host, DigestOf(SampleEntries(100)), true, 6f, request);
        Assert(request.Count == 0, "pidió con resúmenes iguales");
    }

    private static void DesyncDiffFindsKeys() {
        var host = new List<DigestEntry> { new("a", 1), new("b", 2), new("c", 3), new("d", 4) };
        var guest = new List<DigestEntry> { new("a", 1), new("b", 9), new("d", 4), new("e", 5) };
        var diffs = DesyncDiff.Compare(host, guest, false);
        Assert(diffs.Count == 3, $"{diffs.Count} diferencias");
        Assert(diffs.Any(d => d.Key == "b" && d.Host == 2 && d.Guest == 9), "falta b");
        Assert(diffs.Any(d => d.Key == "c" && d.Host == 3 && d.Guest == null), "falta c (solo en el anfitrión)");
        Assert(diffs.Any(d => d.Key == "e" && d.Host == null && d.Guest == 5), "falta e (solo en el invitado)");
        // Si el invitado recortó su lista, lo del anfitrión más allá de lo que llegó no cuenta como ausente
        var cut = DesyncDiff.Compare(new List<DigestEntry> { new("a", 1), new("b", 2), new("z", 7) },
            new List<DigestEntry> { new("a", 1), new("b", 2) }, true);
        Assert(cut.Count == 0, "contó como ausente lo que el invitado no llegó a mandar");
        var full = DesyncDiff.Compare(new List<DigestEntry> { new("a", 1), new("z", 7) }, new List<DigestEntry> { new("a", 1) }, false);
        Assert(full.Count == 1 && full[0].Key == "z", "no vio la clave ausente sin recorte");
        Assert(DesyncDiff.Compare(host, host.ToList(), false).Count == 0, "listas iguales con diferencias");
    }

    private static void DesyncWarnLimiterRules() {
        var limiter = new DesyncWarnLimiter();
        Assert(limiter.Allow("Town", "a", 0f), "no dejó el primer aviso");
        Assert(!limiter.Allow("Town", "a", 5f), "repitió la misma clave en la misma sala");
        Assert(limiter.Allow("Room2", "a", 6f), "bloqueó la misma clave en otra sala");
        for (var i = 0; i < 10; i++) {
            limiter.Allow("Town", "k" + i, 10f);
        }

        Assert(!limiter.Allow("Town", "nueva", 11f), "pasó del máximo por minuto");
        Assert(limiter.Allow("Town", "otra", 80f), "no dejó avisar pasado el minuto");
        Assert(limiter.Allow("Town", "a", DesyncWarnLimiter.RepeatAfter + 100f), "no dejó repetir tras mucho rato");
    }
}
