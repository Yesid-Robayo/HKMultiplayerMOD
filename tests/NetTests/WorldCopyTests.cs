using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HKMultiplayer.Game.World;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Tests;

/// <summary>La copia del mundo para los invitados: el resumen de la clave, el formato del mensaje y la comprobación de lo recibido.</summary>
public static partial class Program {
    private static void RunWorldCopyTests() {
        Run("Copia del mundo: el resumen de la clave es fijo, de 32 caracteres hexadecimales y no contiene la clave", KeyHashIsStable);
        Run("Copia del mundo: lo que se envía llega igual (ida y vuelta)", WorldCopyRoundTrip);
        Run("Copia del mundo: se rechaza un formato, un identificador o un modo que no son", WorldCopyRejectsBadHeader);
        Run("Copia del mundo: se rechazan claves crudas y nombres de archivo raros en la lista de personajes", WorldCopyRejectsBadPlayerNames);
        Run("Copia del mundo: se rechazan tamaños de más (personajes, cantidad, comprimido y descomprimido)", WorldCopyRejectsOversize);
        Run("Copia del mundo: los nombres llegan limpios y con tope", WorldCopyCleansNames);
        Run("Copia del mundo: cada personaje pasa por la limpieza y se rechaza si no se puede", WorldCopySanitizesCharacters);
        Run("Fusión: el personaje más jugado gana", MergePicksMostPlayed);
        Run("Fusión: la lista de mundos del Identify se valida", MergeListCodec);
    }

    private const string TestKey = "0123456789abcdef0123456789abcdef";

    private static JObject Identity(JObject character) => character;

    private static WorldCopyPacket SamplePacket() {
        var packet = new WorldCopyPacket {
            Uid = WorldCopyPacket.KeyHash("uid"),
            Name = "Mundo de prueba",
            Mode = 1,
            PlayTime = 3600.5f,
            Area = "CROSSROADS",
            LastSaved = new DateTime(2026, 12, 21, 10, 30, 0, DateTimeKind.Utc),
            Revision = 42,
            Clock = Clock(("a", 40), ("b", 2)),
            OwnerKeyHash = WorldCopyPacket.KeyHash(TestKey),
            OwnerName = "Anfitrión",
            WorldJson = "{\"playerData\":{\"playTime\":1},\"sceneData\":{}}"
        };
        packet.Players[WorldCopyPacket.HashedName(WorldCopyPacket.KeyHash("otra clave"))] =
            new JObject { ["health"] = 5, ["_name"] = "Invitada" };
        return packet;
    }

    /// <summary>La copia como JSON (sin comprimir), para estropear un campo y volver a comprimirla.</summary>
    private static JObject SampleJson() => JObject.Parse(WorldCopyPacket.Decompress(SamplePacket().Pack(), 1 << 20));

    private static byte[] Repack(JObject json) => WorldCopyPacket.Compress(json.ToString(Newtonsoft.Json.Formatting.None));

    private static void AssertRejected(byte[] data, string why, int maxChars = 1 << 24, Func<JObject, JObject> sanitize = null) {
        try {
            WorldCopyPacket.Unpack(data, maxChars, sanitize ?? Identity);
        } catch (InvalidDataException) {
            return;
        }

        Assert(false, "no se rechazó: " + why);
    }

    private static void KeyHashIsStable() {
        var hash = WorldCopyPacket.KeyHash(TestKey);
        Assert(WorldCopyPacket.IsHash(hash), "el resumen no son 32 caracteres hexadecimales en minúscula");
        Assert(!hash.Contains(TestKey.Substring(0, 8)), "el resumen contiene parte de la clave");
        Assert(hash == WorldCopyPacket.KeyHash(TestKey), "no es siempre el mismo");
        Assert(hash != WorldCopyPacket.KeyHash(TestKey.Replace('0', '1')), "dos claves distintas dan el mismo resumen");
        // Valor fijo: SHA-256("hkmp-player:" + clave), primeros 32 caracteres. Si cambia, los mundos ya copiados no reconocen a nadie
        using var sha = System.Security.Cryptography.SHA256.Create();
        var expected = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes("hkmp-player:" + TestKey)).Take(16).Select(b => b.ToString("x2")));
        Assert(hash == expected, "no es SHA-256 de «hkmp-player:» + clave");
        Assert(WorldCopyPacket.IsHashedName("h-" + hash), "«h-» y el resumen no es un nombre válido");
        Assert(!WorldCopyPacket.IsHashedName(TestKey), "una clave cruda pasó por nombre con resumen");
        Assert(!WorldCopyPacket.IsHash(hash.ToUpperInvariant()), "las mayúsculas pasaron");
        Assert(!WorldCopyPacket.IsHash(null) && !WorldCopyPacket.IsHash(string.Empty), "pasó un texto vacío");
    }

    private static void WorldCopyRoundTrip() {
        var sent = SamplePacket();
        var got = WorldCopyPacket.Unpack(sent.Pack(), 1 << 24, Identity);
        Assert(got.Uid == sent.Uid && got.Name == sent.Name && got.Mode == 1, "cabecera distinta");
        Assert(Math.Abs(got.PlayTime - 3600.5f) < 0.01f && got.Area == "CROSSROADS" && got.Revision == 42, "datos distintos");
        Assert(got.LastSaved == sent.LastSaved && got.LastSaved.Kind == DateTimeKind.Utc, "la fecha no es la misma, en UTC");
        Assert(got.OwnerKeyHash == sent.OwnerKeyHash && got.OwnerName == "Anfitrión", "dueño distinto");
        Assert(got.WorldJson == sent.WorldJson, "la partida cambió");
        Assert(got.Players.Count == 1 && got.Players.Values.First()["health"].Value<int>() == 5, "los personajes cambiaron");

        Assert(WorldClock.Same(got.Clock, sent.Clock) && got.BaseJson == null, "los guardados cambiaron o apareció una base");
        sent.BaseJson = "{}";
        sent.BaseClock = Clock(("a", 30));
        var based = WorldCopyPacket.Unpack(sent.Pack(), 1 << 24, Identity);
        Assert(based.BaseJson == "{}" && WorldClock.Same(based.BaseClock, sent.BaseClock), "la base no llegó igual");

        // Sin dueño (mundo de antes de las copias)
        sent.OwnerKeyHash = null;
        sent.OwnerName = null;
        var none = WorldCopyPacket.Unpack(sent.Pack(), 1 << 24, Identity);
        Assert(none.OwnerKeyHash == null && none.OwnerName == string.Empty, "sin dueño no llegó como sin dueño");
    }

    private static void WorldCopyRejectsBadHeader() {
        void Case(string field, JToken value, string why) {
            var json = SampleJson();
            json[field] = value;
            AssertRejected(Repack(json), why);
        }

        Case("format", 2, "otro formato");
        Case("format", "1", "formato como texto");
        Case("uid", "no-es-hexadecimal", "uid raro");
        Case("uid", WorldCopyPacket.KeyHash("x").ToUpperInvariant(), "uid en mayúsculas");
        Case("uid", "../../" + WorldCopyPacket.KeyHash("x").Substring(6), "uid con ruta");
        Case("ownerKeyHash", "abc", "dueño corto");
        Case("mode", 7, "modo fuera de rango");
        Case("mode", -1, "modo negativo");
        Case("revision", -5, "revisión negativa");
        Case("clock", "nada", "guardados que no son un objeto");
        Case("clock", new JObject { ["no es un resumen"] = 1 }, "guardados con un nombre raro");
        Case("clock", new JObject { [WorldCopyPacket.KeyHash("x")] = -1 }, "guardados negativos");
        Case("base", "{}", "una base sin sus guardados");
        Case("playTime", -1, "tiempo negativo");
        Case("lastSaved", "ayer", "fecha rara");
        Case("world", string.Empty, "sin partida");
        Case("players", "nada", "lista de personajes que no es un objeto");
        var missing = SampleJson();
        missing.Remove("uid");
        AssertRejected(Repack(missing), "sin uid");
        AssertRejected(WorldCopyPacket.Compress("esto no es JSON"), "texto que no es JSON");
        AssertRejected(new byte[] { 1, 2, 3, 4 }, "bytes que no son gzip");
        AssertRejected(Array.Empty<byte>(), "vacío");
    }

    private static void WorldCopyRejectsBadPlayerNames() {
        var good = WorldCopyPacket.HashedName(WorldCopyPacket.KeyHash("a"));
        foreach (var bad in new[] {
                     TestKey, // la clave cruda
                     TestKey + ".json",
                     "h-" + TestKey.Substring(1), // 31 caracteres
                     "h-" + TestKey + "0", // 33
                     "H-" + TestKey,
                     "h-" + TestKey.ToUpperInvariant(),
                     "h-../" + TestKey.Substring(5),
                     "..\\h-" + TestKey,
                     "h-" + TestKey + "/..",
                     string.Empty }) {
            var json = SampleJson();
            ((JObject) json["players"])[bad] = new JObject { ["health"] = 1 };
            AssertRejected(Repack(json), $"nombre de personaje «{bad}»");
        }

        var ok = SampleJson();
        ((JObject) ok["players"])[good] = new JObject { ["health"] = 1 };
        Assert(WorldCopyPacket.Unpack(Repack(ok), 1 << 24, Identity).Players.ContainsKey(good), "un nombre válido se rechazó");

        var notObject = SampleJson();
        ((JObject) notObject["players"])[good] = "no es un personaje";
        AssertRejected(Repack(notObject), "un personaje que no es un objeto");
    }

    private static void WorldCopyRejectsOversize() {
        // Un personaje de más de 1 M caracteres
        var big = SampleJson();
        ((JObject) big["players"])[WorldCopyPacket.HashedName(WorldCopyPacket.KeyHash("b"))] =
            new JObject { ["junk"] = new string('x', WorldCopyPacket.MaxCharacterChars + 10) };
        AssertRejected(Repack(big), "un personaje de más de 1 MB");

        // Más de 16 personajes
        var many = SampleJson();
        for (var i = 0; i < WorldCopyPacket.MaxPlayers + 1; i++) {
            ((JObject) many["players"])[WorldCopyPacket.HashedName(WorldCopyPacket.KeyHash("p" + i))] = new JObject { ["health"] = 1 };
        }

        AssertRejected(Repack(many), "más de 16 personajes");
        var sixteen = SampleJson();
        ((JObject) sixteen["players"]).RemoveAll();
        for (var i = 0; i < WorldCopyPacket.MaxPlayers; i++) {
            ((JObject) sixteen["players"])[WorldCopyPacket.HashedName(WorldCopyPacket.KeyHash("p" + i))] = new JObject { ["health"] = 1 };
        }

        Assert(WorldCopyPacket.Unpack(Repack(sixteen), 1 << 24, Identity).Players.Count == 16, "16 personajes se rechazaron");

        // Más texto descomprimido que el tope: una copia pequeña comprimida que se hincha
        var bomb = SamplePacket();
        bomb.WorldJson = "{\"x\":\"" + new string('a', 3 * 1024 * 1024) + "\"}";
        var data = bomb.Pack();
        Assert(data.Length < 100 * 1024, "la prueba no comprime lo bastante para ser un caso de hinchado");
        AssertRejected(data, "descomprimido más que el tope", maxChars: 1024 * 1024);
        Assert(WorldCopyPacket.Unpack(data, 8 * 1024 * 1024, Identity).WorldJson.Length > 3 * 1024 * 1024, "con tope suficiente no se leyó");

        // Comprimido de más de 16 MiB
        AssertRejected(new byte[WorldCopyPacket.MaxCompressedBytes + 1], "comprimido de más de 16 MiB");
    }

    private static void WorldCopyCleansNames() {
        var json = SampleJson();
        json["name"] = "  Mundo\u0000\u0007 raro\r\n" + new string('z', 100);
        json["ownerName"] = "\u001bAna\u0000";
        json["area"] = new string('a', 500);
        var got = WorldCopyPacket.Unpack(Repack(json), 1 << 24, Identity);
        Assert(got.Name.Length <= WorldCopyPacket.MaxNameLength, "el nombre del mundo pasa de 40");
        Assert(!got.Name.Any(char.IsControl) && got.Name.StartsWith("Mundo raro", StringComparison.Ordinal),
            $"el nombre del mundo no quedó limpio: «{got.Name}»");
        Assert(got.OwnerName == "Ana", $"el nombre del dueño no quedó limpio: «{got.OwnerName}»");
        Assert(got.Area.Length == 64, "el nombre de la zona no tiene tope");
        // Un nombre que parece una fecha sigue siendo un nombre
        var date = SampleJson();
        date["name"] = "2026-12-21T10:30:00Z";
        Assert(WorldCopyPacket.Unpack(Repack(date), 1 << 24, Identity).Name == "2026-12-21T10:30:00Z", "un nombre con forma de fecha cambió");
    }

    private static void WorldCopySanitizesCharacters() {
        var seen = 0;
        var got = WorldCopyPacket.Unpack(SamplePacket().Pack(), 1 << 24, c => {
            seen++;
            return new JObject { ["health"] = c["health"] };
        });
        Assert(seen == 1 && got.Players.Values.First().Properties().Count() == 1, "no se usó la limpieza de personajes");
        AssertRejected(SamplePacket().Pack(), "la limpieza devolvió null", sanitize: _ => null);
    }

    private static void MergePicksMostPlayed() {
        var low = new JObject { ["playTime"] = 100.5, ["_name"] = "a" };
        var high = new JObject { ["playTime"] = 9000, ["_name"] = "b" };
        Assert(WorldMerge.MostPlayed(low, high) == high && WorldMerge.MostPlayed(high, low) == high, "no gana el más jugado");
        var same = new JObject { ["playTime"] = 100.5 };
        Assert(WorldMerge.MostPlayed(low, same) == low, "con el mismo tiempo se queda el que ya se tenía");
        Assert(WorldMerge.MostPlayed(null, low) == low && WorldMerge.MostPlayed(low, null) == low && WorldMerge.MostPlayed(null, null) == null,
            "con uno que falta");
        Assert(WorldMerge.PlayTime(new JObject { ["playTime"] = "mucho" }) == 0 && WorldMerge.PlayTime(null) == 0, "un tiempo que no es número");

        // El personaje guardado en players/ entra en la partida solo si tiene más tiempo; con el mismo o menos, se descarta
        Assert(WorldMerge.ShouldAdopt(high, 100), "uno más jugado no entró");
        Assert(!WorldMerge.ShouldAdopt(low, 100.5) && !WorldMerge.ShouldAdopt(low, 5000) && !WorldMerge.ShouldAdopt(null, 0),
            "entró uno igual de jugado, menos o ninguno");
    }

    private static List<KeyValuePair<string, long>> RoundTripList(Action<HKMultiplayer.Net.PacketWriter> write) {
        var buffer = new byte[2048];
        var writer = new HKMultiplayer.Net.PacketWriter();
        writer.Reset(buffer, 0, buffer.Length);
        write(writer);
        var reader = new HKMultiplayer.Net.PacketReader();
        reader.Reset(buffer, 0, writer.Length);
        return WorldMerge.ReadList(reader);
    }

    private static void MergeListCodec() {
        var worlds = new List<KeyValuePair<string, long>> {
            new(WorldCopyPacket.KeyHash("a"), 5), new(WorldCopyPacket.KeyHash("b"), 0), new(WorldCopyPacket.KeyHash("c"), 123456789012)
        };
        var back = RoundTripList(w => WorldMerge.WriteList(w, worlds));
        Assert(back.SequenceEqual(worlds), "la lista no llegó igual");
        Assert(RoundTripList(w => { }).Count == 0, "sin lista (cliente de antes) no es vacía");
        Assert(RoundTripList(w => w.WriteByte(5)).Count == 0, "más de 4 mundos pasó");
        Assert(RoundTripList(w => { w.WriteByte(1); w.WriteString("../../x"); w.WriteULong(1); }).Count == 0, "un identificador raro pasó");
        Assert(RoundTripList(w => { w.WriteByte(1); w.WriteString(WorldCopyPacket.KeyHash("a").ToUpperInvariant()); w.WriteULong(1); }).Count == 0,
            "un identificador en mayúsculas pasó");
        Assert(RoundTripList(w => { w.WriteByte(1); w.WriteString(WorldCopyPacket.KeyHash("a")); w.WriteULong(ulong.MaxValue); }).Count == 0,
            "una revisión fuera de rango pasó");
        Assert(RoundTripList(w => { w.WriteByte(2); w.WriteString(WorldCopyPacket.KeyHash("a")); w.WriteULong(1); }).Count == 0,
            "una lista cortada pasó");
        var dup = new List<KeyValuePair<string, long>> { new(WorldCopyPacket.KeyHash("a"), 1), new(WorldCopyPacket.KeyHash("a"), 2) };
        Assert(RoundTripList(w => WorldMerge.WriteList(w, dup)).Count == 0, "un identificador repetido pasó");
        var many = Enumerable.Range(0, 9).Select(i => new KeyValuePair<string, long>(WorldCopyPacket.KeyHash("k" + i), i)).ToList();
        Assert(RoundTripList(w => WorldMerge.WriteList(w, many)).Count == WorldMerge.MaxListedWorlds, "no se recortó a 4 al escribir");
    }
}
