using System;
using System.Collections.Generic;
using HKMultiplayer.Net;

namespace HKMultiplayer.Session;

/// <summary>Una entrada del resumen: una clave estable (igual en todos los PCs) y su valor.</summary>
internal readonly struct DigestEntry {
    public readonly string Key;
    public readonly int Value;

    public DigestEntry(string key, int value) {
        Key = key;
        Value = value;
    }
}

/// <summary>
/// Resumen por cubos de lo que debe ser igual en todos los PCs en la sala actual (detección de desincronía, solo
/// diagnóstico). Cada entrada (clave, valor) se mezcla en un hash de 64 bits; el cubo es el hash de la clave módulo
/// <see cref="BucketCount"/> y guarda la suma (con desbordamiento) de los hash de sus entradas. Así el resumen no depende
/// del orden, un cambio de una entrada solo toca su cubo y cabe en 32 × 8 bytes más el total. Sin nada de Unity, para
/// probarlo fuera del juego (NetTests).
/// </summary>
internal sealed class StateDigest {
    public const int BucketCount = 32;

    /// <summary>Entradas que se envían de un cubo como mucho (el detalle que pide el anfitrión).</summary>
    public const int MaxDetailEntries = 64;

    public readonly ulong[] Sums = new ulong[BucketCount];

    /// <summary>Suma de los hash de todas las entradas (igual a la suma de los cubos).</summary>
    public ulong Total;

    /// <summary>Entradas que se sumaron.</summary>
    public int Count;

    public void Clear() {
        Array.Clear(Sums, 0, Sums.Length);
        Total = 0;
        Count = 0;
    }

    public void Add(string key, int value) {
        unchecked {
            var keyHash = KeyHash(key);
            var hash = EntryHash(keyHash, value);
            Sums[(int) (keyHash % BucketCount)] += hash;
            Total += hash;
            Count++;
        }
    }

    public void CopyFrom(StateDigest other) {
        Array.Copy(other.Sums, Sums, BucketCount);
        Total = other.Total;
        Count = other.Count;
    }

    /// <summary>Los cubos que no coinciden con <paramref name="other"/>.</summary>
    public void DifferentBuckets(StateDigest other, List<int> into) {
        into.Clear();
        for (var i = 0; i < BucketCount; i++) {
            if (Sums[i] != other.Sums[i]) {
                into.Add(i);
            }
        }
    }

    private static ulong Fmix(ulong x) {
        unchecked {
            x ^= x >> 33;
            x *= 0xff51afd7ed558ccdUL;
            x ^= x >> 33;
            x *= 0xc4ceb9fe1a85ec53UL;
            x ^= x >> 33;
            return x;
        }
    }

    /// <summary>Hash de 64 bits de una clave (FNV-1a más un mezclado final, para que sus bits bajos sirvan de cubo).</summary>
    public static ulong KeyHash(string key) {
        unchecked {
            var hash = 14695981039346656037UL;
            foreach (var c in key ?? string.Empty) {
                hash = (hash ^ c) * 1099511628211UL;
            }

            return Fmix(hash);
        }
    }

    public static ulong EntryHash(ulong keyHash, int value) {
        unchecked {
            return Fmix(keyHash ^ (0x9E3779B97F4A7C15UL * (uint) value + 0x632BE59BD9B4E019UL));
        }
    }

    public static int BucketOf(string key) => (int) (KeyHash(key) % BucketCount);

    /// <summary>Las entradas de un cubo, ordenadas por clave (el orden que usan los dos lados para comparar).</summary>
    public static void EntriesOfBucket(List<DigestEntry> all, int bucket, List<DigestEntry> into) {
        into.Clear();
        foreach (var entry in all) {
            if (BucketOf(entry.Key) == bucket) {
                into.Add(entry);
            }
        }

        into.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
    }
}

/// <summary>
/// Los tres mensajes de la comprobación de desincronía y su validación. Todo lo que llega puede venir manipulado: las
/// lecturas devuelven false (sin lanzar) ante largos, rangos, número de entradas o texto fuera de lo esperado.
/// </summary>
internal static class DesyncWire {
    public const int MaxSceneBytes = 128;
    public const int MaxKeyBytes = 96;

    /// <summary>Cubos que se piden de una vez como mucho.</summary>
    public const int MaxRequestedBuckets = 8;

    /// <summary>Bit de «orden de prueba»: compara ya, sin esperar a las dos comparaciones seguidas.</summary>
    public const byte FlagForce = 1;

    private const byte FlagLast = 1;
    private const byte FlagTruncated = 2;

    /// <summary>Espacio que se deja libre al llenar un mensaje de detalle (una entrada con clave larga).</summary>
    private const int DetailReserve = 128;

    private static bool IsText(string text, int maxBytes) {
        if (string.IsNullOrEmpty(text) || text.Length > maxBytes) {
            return false;
        }

        foreach (var c in text) {
            if (c < 0x20 || c == 0x7f) {
                return false;
            }
        }

        return true;
    }

    // ---- Resumen (invitado → anfitrión) ----

    public static void WriteDigest(PacketWriter writer, string scene, ushort round, byte flags, StateDigest digest) {
        writer.WriteString(scene);
        writer.WriteUShort(round);
        writer.WriteByte(flags);
        writer.WriteUShort((ushort) Math.Min(digest.Count, ushort.MaxValue));
        writer.WriteByte(StateDigest.BucketCount);
        foreach (var sum in digest.Sums) {
            writer.WriteULong(sum);
        }

        writer.WriteULong(digest.Total);
    }

    public static bool TryReadDigest(PacketReader reader, StateDigest into, out string scene, out ushort round, out byte flags) {
        scene = null;
        round = 0;
        flags = 0;
        try {
            var text = reader.ReadString(MaxSceneBytes);
            round = reader.ReadUShort();
            flags = reader.ReadByte();
            var count = reader.ReadUShort();
            if (!IsText(text, MaxSceneBytes) || (flags & ~FlagForce) != 0 || reader.ReadByte() != StateDigest.BucketCount) {
                return false;
            }

            ulong sum = 0;
            into.Clear();
            for (var i = 0; i < StateDigest.BucketCount; i++) {
                into.Sums[i] = reader.ReadULong();
                unchecked {
                    sum += into.Sums[i];
                }
            }

            into.Total = reader.ReadULong();
            into.Count = count;
            // El total tiene que ser la suma de los cubos: si no, el mensaje está alterado o roto
            if (into.Total != sum) {
                return false;
            }

            scene = text;
            return true;
        } catch (PacketException) {
            return false;
        }
    }

    // ---- Petición de detalle (anfitrión → invitado) ----

    public static void WriteRequest(PacketWriter writer, string scene, ushort round, IList<int> buckets) {
        writer.WriteString(scene);
        writer.WriteUShort(round);
        var count = Math.Min(buckets.Count, MaxRequestedBuckets);
        writer.WriteByte((byte) count);
        for (var i = 0; i < count; i++) {
            writer.WriteByte((byte) buckets[i]);
        }
    }

    public static bool TryReadRequest(PacketReader reader, List<int> buckets, out string scene, out ushort round) {
        scene = null;
        round = 0;
        buckets.Clear();
        try {
            var text = reader.ReadString(MaxSceneBytes);
            round = reader.ReadUShort();
            int count = reader.ReadByte();
            if (!IsText(text, MaxSceneBytes) || count < 1 || count > MaxRequestedBuckets) {
                return false;
            }

            var seen = 0u;
            for (var i = 0; i < count; i++) {
                int bucket = reader.ReadByte();
                if (bucket >= StateDigest.BucketCount || (seen & 1u << bucket) != 0) {
                    return false;
                }

                seen |= 1u << bucket;
                buckets.Add(bucket);
            }

            scene = text;
            return true;
        } catch (PacketException) {
            return false;
        }
    }

    // ---- Detalle de un cubo (invitado → anfitrión), en uno o más mensajes ----

    /// <summary>
    /// Escribe en un mensaje las entradas desde <paramref name="next"/> hasta donde quepan (con un máximo de
    /// <see cref="StateDigest.MaxDetailEntries"/> en total). El último mensaje lleva la marca de fin. Llamar de nuevo con
    /// un mensaje nuevo mientras <paramref name="next"/> no llegue al final.
    /// </summary>
    public static void WriteDetailPart(PacketWriter writer, string scene, ushort round, int bucket, List<DigestEntry> entries,
        bool truncated, ref int next) {
        writer.WriteString(scene);
        writer.WriteUShort(round);
        writer.WriteByte((byte) bucket);
        var headerAt = writer.Position;
        writer.WriteByte(0);
        writer.WriteByte(0);
        var total = Math.Min(entries.Count, StateDigest.MaxDetailEntries);
        var count = 0;
        while (next < total && count < byte.MaxValue && (count == 0 || writer.Remaining > DetailReserve)) {
            writer.WriteString(entries[next].Key);
            writer.WriteInt(entries[next].Value);
            next++;
            count++;
        }

        var end = writer.Position;
        writer.Seek(headerAt);
        writer.WriteByte((byte) count);
        writer.WriteByte((byte) ((next >= total ? FlagLast : 0) | (truncated ? FlagTruncated : 0)));
        writer.Seek(end);
    }

    public static bool TryReadDetailPart(PacketReader reader, List<DigestEntry> entries, out string scene, out ushort round,
        out int bucket, out bool last, out bool truncated) {
        scene = null;
        round = 0;
        bucket = 0;
        last = false;
        truncated = false;
        try {
            var text = reader.ReadString(MaxSceneBytes);
            round = reader.ReadUShort();
            bucket = reader.ReadByte();
            int count = reader.ReadByte();
            var flags = reader.ReadByte();
            if (!IsText(text, MaxSceneBytes) || bucket >= StateDigest.BucketCount || count > StateDigest.MaxDetailEntries ||
                (flags & ~(FlagLast | FlagTruncated)) != 0) {
                return false;
            }

            for (var i = 0; i < count; i++) {
                var key = reader.ReadString(MaxKeyBytes);
                if (!IsText(key, MaxKeyBytes)) {
                    return false;
                }

                entries.Add(new DigestEntry(key, reader.ReadInt()));
            }

            scene = text;
            last = (flags & FlagLast) != 0;
            truncated = (flags & FlagTruncated) != 0;
            return true;
        } catch (PacketException) {
            return false;
        }
    }
}
