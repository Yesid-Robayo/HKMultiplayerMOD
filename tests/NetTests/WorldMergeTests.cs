using System;
using System.Collections.Generic;
using System.Linq;
using HKMultiplayer.Game.World;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Tests;

/// <summary>Juntar dos ramas de un mundo sin que nada vuelva atrás, y saber si una copia es vieja u otra rama.</summary>
public static partial class Program {
    private static void RunWorldMergeTests() {
        Run("Fusión: sin base común, lo hecho queda hecho (sí/no, números, listas, objetos de sala, piedras)", MergeJoinsBranches);
        Run("Fusión: lo del personaje, los datos raros y los repetidos no entran", MergeIgnoresWhatIsNotShared);
        Run("Fusión: con base común solo entra lo que cambió el otro, y nada vuelve atrás", MergeWithOrigin);
        Run("Fusión: los contadores suman lo de los dos y no cuentan nada dos veces", MergeCounters);
        Run("Fusión: los finales de la Compañía de Grimm no se mezclan", MergeKeepsOneEnding);
        Run("Fusión: un objeto de sala se reconoce aunque cambien las mayúsculas de la sala", MergeSceneNames);
        Run("Fusión: un número se aplica sobre lo que avanzó la partida mientras tanto", MergeResolvesLiveValues);
        Run("Guardados por PC: se distingue una copia vieja de otra rama", ClockOrder);
        Run("Guardados por PC: lo que llega de otro PC se valida", ClockCodec);
    }

    /// <summary>Guardados por PC, con nombres cortos en lugar de los resúmenes de las claves.</summary>
    private static Dictionary<string, long> Clock(params (string Owner, long Count)[] entries) =>
        entries.ToDictionary(e => WorldCopyPacket.KeyHash(e.Owner), e => e.Count, StringComparer.Ordinal);

    private static MergeRules TestRules(bool sharedMap = true) => new() {
        Kind = name => name switch {
            "killedBoss" or "hasDash" or "troupeInTown" or "divineInTown" or "defeatedNightmareGrimm" or
                "destroyedNightmareLantern" or "openedTown" or "openedDeepnest" or "openedStagNest" or "lurienDefeated" or
                "newDataCrawler" => FieldKind.Bool,
            "geo" or "grubsCollected" or "stationsOpened" or "guardiansDefeated" or "killsCrawler" or "flamesCollected" or
                "environmentType" or "journalEntriesCompleted" => FieldKind.Int,
            "scenesVisited" or "scenesMapped" or "grubRewards" => FieldKind.List,
            _ => FieldKind.None
        },
        IsMapList = name => name == "scenesVisited" || name == "scenesMapped",
        IsIndividualItem = id => id.StartsWith("Heart Piece", StringComparison.Ordinal),
        SharedMap = sharedMap
    };

    private static JObject Player(string fields, string scene = "") =>
        JObject.Parse("{ \"playerData\": { " + fields + " }, \"sceneData\": { " + scene + " } }");

    private static string SceneItems(params (string Scene, string Id, bool Active)[] items) =>
        "\"persistentBoolItems\": [" + string.Join(",", items.Select(i =>
            $"{{\"sceneName\":\"{i.Scene}\",\"id\":\"{i.Id}\",\"activated\":{(i.Active ? "true" : "false")},\"semiPersistent\":false}}")) + "]";

    private static bool Has(MergePlan plan, string name, bool value) => plan.Bools.Contains(new KeyValuePair<string, bool>(name, value));

    /// <summary>El valor con el que queda un número tras aplicar el plan (null: no lo toca).</summary>
    private static int? IntAfter(MergePlan plan, string name) =>
        plan.Ints.Where(i => i.Name == name).Select(i => (int?) i.To).SingleOrDefault();

    private static JObject BranchF() => JObject.Parse(@"{
      ""playerData"": { ""killedBoss"": true, ""hasDash"": false, ""geo"": 500, ""health"": 5,
        ""scenesVisited"": [""A"", ""B""], ""scenesMapped"": [""A""], ""grubRewards"": [""x""] },
      ""sceneData"": {
        ""persistentBoolItems"": [ {""sceneName"":""S1"",""id"":""Door"",""activated"":true,""semiPersistent"":false},
                                  {""sceneName"":""S1"",""id"":""Lever"",""activated"":false,""semiPersistent"":false} ],
        ""persistentIntItems"": [ {""sceneName"":""S1"",""id"":""Count"",""value"":2,""semiPersistent"":false} ],
        ""geoRocks"": [ {""sceneName"":""S1"",""id"":""Rock"",""hitsLeft"":5} ] } }");

    private static JObject BranchG() => JObject.Parse(@"{
      ""playerData"": { ""killedBoss"": false, ""hasDash"": true, ""geo"": 900, ""health"": 9,
        ""scenesVisited"": [""A"", ""C""], ""scenesMapped"": [""C""], ""grubRewards"": [""y""] },
      ""sceneData"": {
        ""persistentBoolItems"": [ {""sceneName"":""S1"",""id"":""Lever"",""activated"":true,""semiPersistent"":false},
                                  {""sceneName"":""S2"",""id"":""Wall"",""activated"":true,""semiPersistent"":false},
                                  {""sceneName"":""S2"",""id"":""Temp"",""activated"":true,""semiPersistent"":true},
                                  {""sceneName"":""S2"",""id"":""Heart Piece 1"",""activated"":true,""semiPersistent"":false} ],
        ""persistentIntItems"": [ {""sceneName"":""S1"",""id"":""Count"",""value"":9,""semiPersistent"":false},
                                  {""sceneName"":""S2"",""id"":""Other"",""value"":4,""semiPersistent"":false} ],
        ""geoRocks"": [ {""sceneName"":""S1"",""id"":""Rock"",""hitsLeft"":2}, {""sceneName"":""S2"",""id"":""Rock2"",""hitsLeft"":1} ] } }");

    private static void MergeJoinsBranches() {
        var plan = WorldMerge.Plan(BranchF(), BranchG(), null, TestRules());
        Assert(plan.Bools.Count == 1 && Has(plan, "hasDash", true), "los sí/no: debía entrar hasDash y nada más");
        Assert(IntAfter(plan, "geo") == 900, "los números: el mayor");
        Assert(plan.ListAdds.Count(p => p.Key == "scenesVisited" && p.Value == "C") == 1 && plan.ListAdds.All(p => p.Value != "A"),
            "las listas son la unión, sin repetir");
        Assert(plan.ListAdds.Any(p => p.Key == "grubRewards" && p.Value == "y"), "falta una lista que no es del mapa");
        Assert(plan.SceneBools.Count == 2 && plan.SceneBools.Any(p => p.Value == "Lever") && plan.SceneBools.Any(p => p.Value == "Wall"),
            "los objetos de sala: activado gana; sin los semipersistentes ni los de cada personaje");
        Assert(plan.SceneInts.Count == 1 && plan.SceneInts[0].Id == "Other", "los contadores de sala: solo los que faltan");
        Assert(plan.GeoRocks.Count == 2 && plan.GeoRocks.Any(r => r.Id == "Rock" && r.Hits == 2), "piedras: los golpes que quedan, el menor");

        // Sin base, lo que va y viene o cuenta hacia atrás no retrocede
        var own = Player(@"""troupeInTown"": false, ""flamesCollected"": 0, ""killsCrawler"": 5, ""newDataCrawler"": false, ""environmentType"": 1");
        var old = Player(@"""troupeInTown"": true, ""flamesCollected"": 3, ""killsCrawler"": 9, ""newDataCrawler"": true, ""environmentType"": 4");
        Assert(WorldMerge.Plan(own, old, null, TestRules()).Count == 0, "sin base, una copia vieja cambió algo que va y viene");
        Assert(IntAfter(WorldMerge.Plan(old, own, null, TestRules()), "killsCrawler") == 5, "las muertes pendientes: el menor");
    }

    private static void MergeIgnoresWhatIsNotShared() {
        var plan = WorldMerge.Plan(BranchF(), BranchG(), null, TestRules(sharedMap: false));
        Assert(plan.ListAdds.All(p => p.Key != "scenesVisited" && p.Key != "scenesMapped"), "con el mapa de cada uno entraron las del mapa");
        Assert(plan.ListAdds.Any(p => p.Key == "grubRewards"), "con el mapa de cada uno no entró lo demás");
        Assert(plan.Ints.All(p => p.Name != "health") && plan.Bools.All(p => p.Key != "health"), "entró un dato del personaje");

        var hostile = JObject.Parse(@"{ ""playerData"": { ""killedBoss"": ""yes"", ""geo"": 1.5, ""hasDash"": 1, ""scenesVisited"": ""x"",
            ""killsCrawler"": 99999999999999999999999, ""grubRewards"": [1, null, """", ""ok"", ""ok""], ""unknownField"": true },
            ""sceneData"": { ""persistentBoolItems"": [ ""x"", {""sceneName"":5,""id"":""a"",""activated"":true}, {""id"":""a""} ],
            ""geoRocks"": [ {""sceneName"":""S"",""id"":""r"",""hitsLeft"":99999999} ] } }");
        foreach (var origin in new[] { null, BranchF(), hostile }) {
            var bad = WorldMerge.Plan(BranchF(), hostile, origin, TestRules());
            Assert(bad.Bools.Count == 0 && bad.Ints.Count == 0 && bad.SceneBools.Count == 0 && bad.GeoRocks.Count == 0,
                "entraron datos con el tipo equivocado");
        }

        var texts = WorldMerge.Plan(BranchF(), hostile, null, TestRules()).ListAdds;
        Assert(texts.Count == 1 && texts[0].Value == "ok", "la lista con basura no dejó solo lo válido y sin repetir");
        Assert(WorldMerge.Plan(BranchF(), new JObject(), null, TestRules()).Count == 0, "una partida vacía trajo cambios");
    }

    private static void MergeWithOrigin() {
        const string start = @"""killedBoss"": false, ""troupeInTown"": true, ""flamesCollected"": 2, ""geo"": 100, ""scenesVisited"": [""A"", ""Gone""]";
        var origin = Player(start, SceneItems(("S1", "Old", true)));
        // El anfitrión siguió: la Compañía se fue, gastó las llamas y se apagó un objeto. El invitado no tocó nada de eso
        var host = Player(@"""killedBoss"": false, ""troupeInTown"": false, ""flamesCollected"": 0, ""geo"": 100, ""scenesVisited"": [""A""]",
            SceneItems(("S1", "Old", false)));
        Assert(WorldMerge.Plan(host, origin, origin, TestRules()).Count == 0, "una copia sin jugar cambió el mundo del anfitrión");
        var guest = Player(@"""killedBoss"": true, ""troupeInTown"": true, ""flamesCollected"": 2, ""geo"": 40, ""scenesVisited"": [""A"", ""Gone"", ""B""]",
            SceneItems(("S1", "Old", true), ("S2", "New", true)));
        var plan = WorldMerge.Plan(host, guest, origin, TestRules());
        Assert(plan.Bools.Count == 1 && Has(plan, "killedBoss", true), "de los sí/no solo entra lo que cambió el invitado");
        Assert(plan.Ints.Count == 1 && IntAfter(plan, "geo") == 40, "un número que solo cambió el invitado entra aunque baje");
        Assert(plan.ListAdds.Count == 1 && plan.ListAdds[0].Value == "B", "de las listas solo entra lo nuevo");
        Assert(plan.SceneBools.Count == 1 && plan.SceneBools[0].Value == "New", "de los objetos de sala solo entra lo nuevo");

        // El invitado apagó algo que el anfitrión no tocó
        var off = Player(start.Replace("true", "false"));
        Assert(Has(WorldMerge.Plan(origin, off, origin, TestRules()), "troupeInTown", false), "un sí que pasó a no en la otra rama no entró");

        // Los dos lo cambiaron: subiendo, el mayor; bajando, el menor; cada uno a un lado, el del anfitrión
        int? Both(int own, int other) => IntAfter(WorldMerge.Plan(Player($"\"geo\": {own}"), Player($"\"geo\": {other}"),
            Player("\"geo\": 100"), TestRules()), "geo");
        Assert(Both(150, 200) == 200 && Both(200, 150) == null, "los dos subieron: el mayor");
        Assert(Both(80, 50) == 50 && Both(50, 80) == null, "los dos bajaron: el menor");
        Assert(Both(150, 50) == null && Both(50, 150) == null, "cada uno a un lado: el del anfitrión");

        // Dónde estaba cada cosa en ese momento es siempre lo del anfitrión
        Assert(WorldMerge.Plan(Player("\"environmentType\": 1"), Player("\"environmentType\": 5"), Player("\"environmentType\": 1"),
            TestRules()).Count == 0, "entró el ambiente de la sala del invitado");
    }

    private static void MergeCounters() {
        var origin = Player(@"""killsCrawler"": 30, ""grubsCollected"": 1, ""stationsOpened"": 2, ""guardiansDefeated"": 0",
            SceneItems(("G0", "Grub Bottle", true)));
        var host = Player(@"""killsCrawler"": 25, ""grubsCollected"": 2, ""stationsOpened"": 3, ""openedTown"": true, ""guardiansDefeated"": 0,
            ""journalEntriesCompleted"": 7", SceneItems(("G0", "Grub Bottle", true), ("G1", "Grub Bottle", true)));
        var guest = Player(@"""killsCrawler"": 22, ""grubsCollected"": 3, ""stationsOpened"": 4, ""openedTown"": true, ""openedDeepnest"": true,
            ""openedStagNest"": true, ""lurienDefeated"": true, ""guardiansDefeated"": 1, ""journalEntriesCompleted"": 9",
            SceneItems(("G0", "Grub Bottle", true), ("G1", "Grub Bottle", true), ("G2", "Grub Bottle (1)", true)));
        var plan = WorldMerge.Plan(host, guest, origin, TestRules());
        Assert(IntAfter(plan, "killsCrawler") == 17, "las muertes del diario: 30 - 5 - 8");
        Assert(IntAfter(plan, "grubsCollected") == 3, "larvas: la que rescataron los dos cuenta una vez y la nueva se suma");
        Assert(IntAfter(plan, "stationsOpened") == 4, "estaciones: solo la que falta, y el Nido no es una de ellas");
        Assert(IntAfter(plan, "guardiansDefeated") == 1, "guardianes: el que faltaba");
        Assert(IntAfter(plan, "journalEntriesCompleted") == null && plan.JournalChanged, "las entradas del diario se vuelven a contar");
        Assert(IntAfter(WorldMerge.Plan(host, guest, origin, TestRules(), exact: false), "killsCrawler") == 22,
            "si una rama ya tenía parte de la otra, no se suma: el menor");
        var low = WorldMerge.Plan(Player("\"killsCrawler\": 3"), Player("\"killsCrawler\": 1"), Player("\"killsCrawler\": 10"), TestRules());
        Assert(IntAfter(low, "killsCrawler") == 0, "las muertes pendientes bajan de cero");
    }

    private static void MergeKeepsOneEnding() {
        var origin = Player(@"""troupeInTown"": true, ""divineInTown"": true");
        var defeated = Player(@"""troupeInTown"": false, ""divineInTown"": false, ""defeatedNightmareGrimm"": true");
        var destroyed = Player(@"""troupeInTown"": false, ""divineInTown"": false, ""destroyedNightmareLantern"": true");
        foreach (var start in new[] { origin, null }) {
            Assert(WorldMerge.Plan(defeated, destroyed, start, TestRules()).Count == 0, "el anfitrión acabó con los dos finales");
            Assert(WorldMerge.Plan(defeated, origin, start, TestRules()).Count == 0, "la Compañía volvió tras su final");
            var plan = WorldMerge.Plan(origin, destroyed, start, TestRules());
            Assert(plan.Bools.Count == 3 && Has(plan, "destroyedNightmareLantern", true) && Has(plan, "troupeInTown", false) &&
                   Has(plan, "divineInTown", false), "con el final del invitado, la Compañía no se fue");
        }
    }

    private static void MergeSceneNames() {
        var plan = WorldMerge.Plan(Player(string.Empty, SceneItems(("Tutorial_01", "Door", true))),
            Player(string.Empty, SceneItems(("tutorial_01", "Door", true), ("tutorial_01", "door", true))), null, TestRules());
        Assert(plan.SceneBools.Count == 1 && plan.SceneBools[0].Value == "door", "la misma sala con otras mayúsculas entró dos veces");
    }

    private static void MergeResolvesLiveValues() {
        Assert(new IntChange("x", 5, 9, add: false).Resolve(5) == 9, "sin avanzar, el valor del plan");
        Assert(new IntChange("x", 5, 9, add: false).Resolve(7) == 7, "si la partida ya cambió, se queda lo de ahora");
        Assert(new IntChange("x", 5, 7, add: true).Resolve(6) == 8, "un contador suma sobre lo de ahora");
        Assert(new IntChange("x", 5, 1, add: true).Resolve(2) == 0, "un contador no baja de cero");
    }

    private static void ClockOrder() {
        var old = Clock(("F", 48));
        var host = Clock(("F", 50));
        var branch = Clock(("F", 48), ("G", 5));
        Assert(WorldClock.Includes(host, old) && !WorldClock.Includes(old, host), "una copia vieja no se reconoce");
        Assert(!WorldClock.Includes(host, branch) && !WorldClock.Includes(branch, host), "dos ramas pasaron por una sola");
        Assert(WorldClock.Includes(old, null) && WorldClock.Includes(null, null) && WorldClock.Same(null, new Dictionary<string, long>()),
            "un mundo sin guardados apuntados");
        var joined = WorldClock.Tick(WorldClock.Union(host, branch), WorldCopyPacket.KeyHash("F"));
        Assert(WorldClock.Includes(joined, host) && WorldClock.Includes(joined, branch) && WorldClock.Same(joined, Clock(("F", 51), ("G", 5))),
            "tras juntarlas, el mundo no contiene las dos");
        Assert(WorldClock.Same(host, Clock(("F", 50))), "se cambió por dentro un contador que otro hilo puede estar leyendo");
        Assert(WorldClock.IsMeet(old, host, branch), "no reconoce el punto de separación");
        Assert(!WorldClock.IsMeet(old, joined, branch), "una rama que ya tenía parte de la otra pasó por separación exacta");
        // Restaurar una copia es un guardado más: lo de los demás pasa a ser más viejo
        Assert(!WorldClock.Includes(joined, WorldClock.Tick(joined, WorldCopyPacket.KeyHash("F"))), "lo restaurado no es más nuevo");
    }

    private static void ClockCodec() {
        Dictionary<string, long> RoundTrip(Action<HKMultiplayer.Net.PacketWriter> write) {
            var buffer = new byte[4096];
            var writer = new HKMultiplayer.Net.PacketWriter();
            writer.Reset(buffer, 0, buffer.Length);
            write(writer);
            var reader = new HKMultiplayer.Net.PacketReader();
            reader.Reset(buffer, 0, writer.Length);
            return WorldClock.Read(reader);
        }

        var clock = Clock(("a", 5), ("b", 123456789012));
        Assert(WorldClock.Same(RoundTrip(w => WorldClock.Write(w, clock)), clock), "no llegó igual");
        Assert(RoundTrip(w => WorldClock.Write(w, null)).Count == 0, "sin guardados no llega vacío");
        Assert(RoundTrip(_ => { }) == null, "un mensaje sin guardados pasó");
        Assert(RoundTrip(w => w.WriteByte(200)) == null, "más PC de la cuenta pasó");
        Assert(RoundTrip(w => { w.WriteByte(1); w.WriteString("no es un resumen"); w.WriteULong(1); }) == null, "un nombre raro pasó");
        Assert(RoundTrip(w => { w.WriteByte(1); w.WriteString(WorldCopyPacket.KeyHash("a")); w.WriteULong(ulong.MaxValue); }) == null,
            "un contador fuera de rango pasó");
        Assert(RoundTrip(w => { w.WriteByte(2); w.WriteString(WorldCopyPacket.KeyHash("a")); w.WriteULong(1); }) == null, "un mensaje cortado pasó");
        var top = WorldClock.Tick(new Dictionary<string, long> { [WorldCopyPacket.KeyHash("a")] = WorldClock.MaxCount }, WorldCopyPacket.KeyHash("a"));
        Assert(WorldClock.FromJson(WorldClock.ToJson(top)) != null, "un contador en el tope deja de ser válido al guardar");
    }
}
