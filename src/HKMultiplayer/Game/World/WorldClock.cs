using System;
using System.Collections.Generic;
using HKMultiplayer.Net;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Qué guardados contiene una copia de un mundo: cuántas veces lo guardó cada PC (el resumen de la clave de quien lo hosteó
/// → su contador). Con un solo número no se sabía si la copia de un invitado era solo vieja o si la había jugado aparte, y
/// juntar una copia vieja hacía retroceder el mundo (los contadores del diario bajan al matar, la Compañía de Grimm se va,
/// una copia restaurada volvía a lo de antes). Con uno por PC:
/// <list type="bullet">
/// <item>si una copia incluye a la otra, la otra es solo vieja: no hay nada que juntar y la nueva la sustituye;</item>
/// <item>si ninguna incluye a la otra, son dos ramas jugadas aparte y se juntan (<see cref="WorldMerge"/>).</item>
/// </list>
/// Sin Unity, para probarlo fuera del juego.
/// </summary>
internal static class WorldClock {
    /// <summary>PC distintos que pueden haber hosteado el mismo mundo.</summary>
    public const int MaxEntries = 16;

    /// <summary>Tope de un contador recibido de otro PC: el siguiente guardado le suma uno y no puede desbordar.</summary>
    public const long MaxCount = 1_000_000_000_000;

    /// <summary>Si <paramref name="a"/> contiene todo lo guardado en <paramref name="b"/> (también si son iguales).</summary>
    public static bool Includes(Dictionary<string, long> a, Dictionary<string, long> b) {
        if (b == null) {
            return true;
        }

        foreach (var pair in b) {
            if (pair.Value > 0 && (a == null || !a.TryGetValue(pair.Key, out var count) || count < pair.Value)) {
                return false;
            }
        }

        return true;
    }

    public static bool Same(Dictionary<string, long> a, Dictionary<string, long> b) => Includes(a, b) && Includes(b, a);

    /// <summary>Si <paramref name="origin"/> es justo lo que <paramref name="a"/> y <paramref name="b"/> tienen en común.</summary>
    public static bool IsMeet(Dictionary<string, long> origin, Dictionary<string, long> a, Dictionary<string, long> b) {
        var common = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var pair in Copy(a)) {
            if (b != null && b.TryGetValue(pair.Key, out var count)) {
                common[pair.Key] = Math.Min(count, pair.Value);
            }
        }

        return Same(origin, common);
    }

    public static Dictionary<string, long> Copy(Dictionary<string, long> clock) =>
        clock == null ? new Dictionary<string, long>(StringComparer.Ordinal) : new Dictionary<string, long>(clock, StringComparer.Ordinal);

    /// <summary>Lo guardado en cualquiera de las dos (tras juntarlas).</summary>
    public static Dictionary<string, long> Union(Dictionary<string, long> a, Dictionary<string, long> b) {
        var union = Copy(a);
        if (b != null) {
            foreach (var pair in b) {
                if (!union.TryGetValue(pair.Key, out var count) || count < pair.Value) {
                    union[pair.Key] = pair.Value;
                }
            }
        }

        return union;
    }

    /// <summary>Un guardado más de ese PC. Devuelve un contador nuevo: el de antes puede estar en uso en otro hilo.</summary>
    public static Dictionary<string, long> Tick(Dictionary<string, long> clock, string owner) {
        var next = Copy(clock);
        next.TryGetValue(owner, out var count);
        next[owner] = Math.Min(count + 1, MaxCount);
        return next;
    }

    public static JObject ToJson(Dictionary<string, long> clock) {
        var json = new JObject();
        foreach (var pair in Copy(clock)) {
            json[pair.Key] = pair.Value;
        }

        return json;
    }

    /// <summary>Lee uno recibido de otro PC; null si no es válido.</summary>
    public static Dictionary<string, long> FromJson(JToken token) {
        if (token is not JObject json || json.Count > MaxEntries) {
            return null;
        }

        var clock = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var property in json.Properties()) {
            if (!WorldCopyPacket.IsHash(property.Name) || property.Value is not JValue { Type: JTokenType.Integer, Value: long count } ||
                count is < 0 or > MaxCount) {
                return null;
            }

            clock[property.Name] = count;
        }

        return clock;
    }

    public static void Write(PacketWriter writer, Dictionary<string, long> clock) {
        var entries = Copy(clock);
        writer.WriteByte((byte) Math.Min(entries.Count, MaxEntries));
        var written = 0;
        foreach (var pair in entries) {
            if (written++ >= MaxEntries) {
                break;
            }

            writer.WriteString(pair.Key);
            writer.WriteULong((ulong) Math.Max(0L, pair.Value));
        }
    }

    /// <summary>Lee uno de un mensaje; null si no es válido (nunca falla).</summary>
    public static Dictionary<string, long> Read(PacketReader reader) {
        try {
            var count = reader.ReadByte();
            if (count > MaxEntries) {
                return null;
            }

            var clock = new Dictionary<string, long>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++) {
                var owner = reader.ReadString(64);
                var value = reader.ReadULong();
                if (!WorldCopyPacket.IsHash(owner) || value > MaxCount || clock.ContainsKey(owner)) {
                    return null;
                }

                clock[owner] = (long) value;
            }

            return clock;
        } catch (PacketException) {
            return null;
        }
    }
}
