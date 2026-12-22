using System;
using System.Collections.Generic;
using HKMultiplayer.Net;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>Qué clase de dato compartido es un campo de la partida (<see cref="SharedProgress"/>).</summary>
internal enum FieldKind {
    /// <summary>No se comparte (del personaje o de la sesión).</summary>
    None,
    Bool,
    Int,

    /// <summary>Lista de textos (salas visitadas, larvas rescatadas...).</summary>
    List
}

/// <summary>Qué campos y objetos de sala se juntan al fundir dos ramas del mismo mundo.</summary>
internal sealed class MergeRules {
    /// <summary>Clase de un campo de <c>playerData</c> (los del personaje y de la sesión son <see cref="FieldKind.None"/>).</summary>
    public Func<string, FieldKind> Kind;

    /// <summary>Si es una de las listas del mapa: solo se juntan con el mapa compartido.</summary>
    public Func<string, bool> IsMapList;

    /// <summary>Objeto de sala que lleva cada personaje por su cuenta: no se junta.</summary>
    public Func<string, bool> IsIndividualItem;

    public bool SharedMap;
}

/// <summary>Un número del mundo que cambia al juntar dos ramas.</summary>
internal readonly struct IntChange {
    public readonly string Name;

    /// <summary>El que tenía este mundo al calcular el plan.</summary>
    public readonly int From;

    public readonly int To;

    /// <summary>Se suma la diferencia en vez de poner el valor: los contadores, que pueden avanzar entre medias.</summary>
    public readonly bool Add;

    public IntChange(string name, int from, int to, bool add) {
        Name = name;
        From = from;
        To = to;
        Add = add;
    }

    /// <summary>El valor que queda si la partida en marcha ya tiene <paramref name="current"/>.</summary>
    public int Resolve(int current) => Add ? (int) Math.Max(0L, Math.Min(int.MaxValue, (long) current + To - From))
        : current == From ? To
        : current;
}

/// <summary>
/// Lo que cambia en un mundo al juntarle lo que otro PC jugó aparte (ver <see cref="WorldMerge"/>). Nunca toca el personaje.
/// </summary>
internal sealed class MergePlan {
    public readonly List<KeyValuePair<string, bool>> Bools = new();
    public readonly List<IntChange> Ints = new();
    public readonly List<KeyValuePair<string, string>> ListAdds = new();
    public readonly List<KeyValuePair<string, string>> SceneBools = new();
    public readonly List<(string Scene, string Id, int Value)> SceneInts = new();
    public readonly List<(string Scene, string Id, int Hits)> GeoRocks = new();

    /// <summary>Hay que volver a contar las entradas del diario (son cuentas de los demás datos).</summary>
    public bool JournalChanged;

    public int Count => Bools.Count + Ints.Count + ListAdds.Count + SceneBools.Count + SceneInts.Count + GeoRocks.Count;
}

/// <summary>
/// Junta dos ramas de un mundo que dos PC jugaron por separado, sin Unity: se calcula en otro hilo sobre los JSON de las dos
/// partidas. Con la partida de la que salieron las dos (la base) se sabe qué cambió cada uno, y solo entra lo que cambió el
/// otro: así un dato que va y viene (la Compañía de Grimm, las llamas) o que cuenta hacia atrás (el diario) no vuelve a un
/// valor viejo. Sin base común se juntan con cuidado: lo hecho queda hecho y lo que va y viene se queda como está aquí.
/// Lo que llega de otro PC se trata como no fiable: solo se miran campos conocidos, con su tipo y con tope.
/// </summary>
internal static class WorldMerge {
    /// <summary>Tope de cambios de un plan: una partida entera tiene unos miles.</summary>
    public const int MaxChanges = 400_000;

    private const int MaxTextLength = 128;

    /// <summary>Del momento de quien juega (dónde está el ciervo, el ambiente de la sala...): siempre lo de este mundo.</summary>
    private static readonly HashSet<string> OwnOnly = new(StringComparer.Ordinal) {
        "environmentType", "previousDarkness", "currentArea", "currentInvPane", "disablePause", "isInvincible", "atBench",
        "bossStatueTargetLevel", "stagPosition", "tramLowerPosition", "tramRestingGroundsPosition", "journalEntriesTotal"
    };

    /// <summary>Van y vienen durante la partida: sin base común no se sabe cuál es el nuevo, y se queda el de este mundo.</summary>
    private static readonly HashSet<string> Wavering = new(StringComparer.Ordinal) {
        "troupeInTown", "divineInTown", "flamesCollected", "flamesRequired", "unlockedNewBossStatue", "queuedGodfinderIcon",
        "xunFlowerBroken", "xunFailedConvo2", "soulLimited", "kingsStationNonDisplay", "queensStationNonDisplay",
        "noTrinket1", "noTrinket2", "noTrinket3", "noTrinket4", "visitedCrossroads", "menderSignBroken", "ranAway",
        "allBelieverTabletsDestroyed", "maskToBreak", "bankerBalance", "geoPool", "tukEggPrice"
    };

    /// <summary>Estaciones de ciervo que suma <c>stationsOpened</c> (con 9 se abre el Nido de los Ciervos).</summary>
    private static readonly HashSet<string> Stations = new(StringComparer.Ordinal) {
        "openedTown", "openedCrossroads", "openedGreenpath", "openedRuins1", "openedRuins2", "openedFungalWastes",
        "openedRoyalGardens", "openedRestingGrounds", "openedDeepnest", "openedHiddenStation"
    };

    private static readonly string[] Guardians = { "lurienDefeated", "hegemolDefeated", "monomonDefeated" };

    private const string NightmareGrimm = "defeatedNightmareGrimm";
    private const string LanternDestroyed = "destroyedNightmareLantern";
    private const string GrubBottle = "Grub Bottle";

    /// <summary>Sus números salen de otros datos: se calculan al final, no se comparan.</summary>
    private static readonly HashSet<string> Derived = new(StringComparer.Ordinal) {
        "grubsCollected", "stationsOpened", "guardiansDefeated", "journalEntriesCompleted", "journalNotesCompleted"
    };

    /// <summary>Muertes que faltan para completar cada entrada del diario: cuentan hacia atrás.</summary>
    private static bool IsKillCount(string name) => name.StartsWith("kills", StringComparison.Ordinal);

    /// <summary>El juego compara el nombre de la sala sin mirar mayúsculas (y el del objeto, tal cual).</summary>
    internal static string Key(string scene, string id) => scene.ToLowerInvariant() + "\u0001" + id;

    /// <summary>
    /// Lo que hay que cambiar en <paramref name="own"/> para sumarle lo que se hizo en <paramref name="other"/> (cada uno es
    /// el JSON de su <c>SaveGameData</c>). <paramref name="origin"/> es la partida de la que salieron las dos, o null si no
    /// se tiene.
    /// </summary>
    /// <param name="exact">
    /// Si <paramref name="origin"/> es justo donde se separaron. Si una rama ya tenía parte de la otra, sumar lo que mató
    /// cada una contaría esa parte dos veces.
    /// </param>
    public static MergePlan Plan(JObject own, JObject other, JObject origin, MergeRules rules, bool exact = true) {
        var plan = new MergePlan();
        var ownPlayer = own["playerData"] as JObject ?? new JObject();
        var originPlayer = origin?["playerData"] as JObject;
        var otherPlayer = other["playerData"] as JObject;
        if (otherPlayer != null) {
            PlanFields(plan, ownPlayer, otherPlayer, originPlayer, rules, exact);
        }

        if (other["sceneData"] is JObject otherScene) {
            PlanScene(plan, own["sceneData"] as JObject ?? new JObject(), otherScene, origin?["sceneData"] as JObject, rules);
        }

        PlanCounters(plan, ownPlayer, rules);
        return plan;
    }

    private static bool? BoolOf(JObject data, string name) =>
        data?[name] is JValue { Type: JTokenType.Boolean } value ? (bool) value : null;

    private static int? IntOf(JObject data, string name) =>
        data?[name] is JValue { Type: JTokenType.Integer, Value: long number } && number is >= int.MinValue and <= int.MaxValue
            ? (int) number
            : null;

    private static void PlanFields(MergePlan plan, JObject own, JObject other, JObject origin, MergeRules rules,
        bool exact) {
        // Vencer al Rey Pesadilla y destruir su farol son finales distintos de la misma historia: si este mundo ya tiene uno,
        // el otro no entra
        var ownEnding = BoolOf(own, NightmareGrimm) == true || BoolOf(own, LanternDestroyed) == true;
        var otherEnding = BoolOf(other, NightmareGrimm) == true || BoolOf(other, LanternDestroyed) == true;
        foreach (var property in other.Properties()) {
            var name = property.Name;
            var kind = rules.Kind(name);
            if (kind == FieldKind.None || plan.Count > MaxChanges || OwnOnly.Contains(name) || Derived.Contains(name)) {
                continue;
            }

            switch (kind) {
                case FieldKind.Bool:
                    if (BoolOf(other, name) is not { } flag || flag == (BoolOf(own, name) ?? false)) {
                        break;
                    }

                    if (ownEnding && name is NightmareGrimm or LanternDestroyed) {
                        break;
                    }

                    if ((ownEnding || otherEnding) && flag && name is "troupeInTown" or "divineInTown") {
                        // La Compañía ya se fue en una de las dos ramas
                        break;
                    }

                    if (BoolOf(origin, name) is { } before
                            ? flag != before
                            : flag && !Wavering.Contains(name) && !name.StartsWith("newData", StringComparison.Ordinal)) {
                        plan.Bools.Add(new KeyValuePair<string, bool>(name, flag));
                    }

                    break;
                case FieldKind.Int:
                    if (IntOf(other, name) is { } number) {
                        PlanInt(plan, name, IntOf(own, name) ?? 0, number, IntOf(origin, name), exact);
                    }

                    break;
                case FieldKind.List:
                    if (property.Value is JArray list && (!rules.IsMapList(name) || rules.SharedMap)) {
                        var known = new HashSet<string>(StringComparer.Ordinal);
                        AddTexts(known, own[name]);
                        // Lo que ya estaba en la base y aquí no, se quitó aquí
                        AddTexts(known, origin?[name]);
                        foreach (var entry in list) {
                            if (entry.Type == JTokenType.String && (string) entry is { Length: > 0 and <= MaxTextLength } text &&
                                known.Add(text)) {
                                plan.ListAdds.Add(new KeyValuePair<string, string>(name, text));
                            }
                        }
                    }

                    break;
            }
        }

        // La Compañía se va del pueblo en los dos finales: si el otro llegó a uno, aquí también
        if (otherEnding && !ownEnding) {
            foreach (var name in new[] { "troupeInTown", "divineInTown" }) {
                if (rules.Kind(name) == FieldKind.Bool && BoolOf(own, name) == true && plan.Bools.TrueForAll(b => b.Key != name)) {
                    plan.Bools.Add(new KeyValuePair<string, bool>(name, false));
                }
            }
        }
    }

    private static void PlanInt(MergePlan plan, string name, int own, int other, int? origin, bool exact) {
        if (own == other || origin == other) {
            return;
        }

        if (IsKillCount(name)) {
            // Lo que cada uno mató aparte se suma; sin base, el que menos muertes tiene pendientes
            var target = exact && origin is { } start ? Math.Max(0, own - Math.Max(0, start - other)) : Math.Max(0, Math.Min(own, other));
            if (target < own) {
                plan.Ints.Add(new IntChange(name, own, target, add: true));
            }

            return;
        }

        int result;
        if (origin is not { } before) {
            result = Wavering.Contains(name) ? own : Math.Max(own, other);
        } else if (own == before) {
            result = other;
        } else if (own > before && other > before) {
            result = Math.Max(own, other);
        } else if (own < before && other < before) {
            result = Math.Min(own, other);
        } else {
            result = own;
        }

        if (result != own) {
            plan.Ints.Add(new IntChange(name, own, result, add: false));
        }
    }

    /// <summary>
    /// Los contadores que cuentan otros datos: se suma lo que de verdad entró. El mayor de los dos se quedaba corto (cada uno
    /// rescata una larva distinta: son dos) y con él la recompensa o la estación que se abre al llegar a un número.
    /// </summary>
    private static void PlanCounters(MergePlan plan, JObject own, MergeRules rules) {
        var grubs = 0;
        foreach (var pair in plan.SceneBools) {
            if (pair.Value.StartsWith(GrubBottle, StringComparison.Ordinal)) {
                grubs++;
            }
        }

        var stations = 0;
        var guardians = 0;
        foreach (var pair in plan.Bools) {
            if (Stations.Contains(pair.Key)) {
                stations += pair.Value ? 1 : -1;
            } else if (Array.IndexOf(Guardians, pair.Key) >= 0) {
                guardians += pair.Value ? 1 : -1;
            }

            plan.JournalChanged |= pair.Key.StartsWith("killed", StringComparison.Ordinal);
        }

        foreach (var change in plan.Ints) {
            plan.JournalChanged |= IsKillCount(change.Name);
        }

        AddCounter("grubsCollected", grubs);
        AddCounter("stationsOpened", stations);
        AddCounter("guardiansDefeated", guardians);

        void AddCounter(string name, int amount) {
            if (amount != 0 && rules.Kind(name) == FieldKind.Int) {
                var now = IntOf(own, name) ?? 0;
                plan.Ints.Add(new IntChange(name, now, Math.Max(0, now + amount), add: true));
            }
        }
    }

    private static void AddTexts(HashSet<string> known, JToken token) {
        if (token is JArray list) {
            foreach (var entry in list) {
                if (entry.Type == JTokenType.String) {
                    known.Add((string) entry);
                }
            }
        }
    }

    private static void PlanScene(MergePlan plan, JObject own, JObject other, JObject origin, MergeRules rules) {
        // Lo activado aquí, y lo que ya lo estaba en la base (si aquí ya no lo está, es que se apagó después)
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in new[] { own, origin }) {
            foreach (var item in Items(source, "persistentBoolItems")) {
                if (Text(item, "sceneName") is { } scene && Text(item, "id") is { } id && Flag(item, "activated")) {
                    active.Add(Key(scene, id));
                }
            }
        }

        foreach (var item in Items(other, "persistentBoolItems")) {
            if (plan.Count > MaxChanges) {
                break;
            }

            if (Text(item, "sceneName") is { } scene && Text(item, "id") is { } id && Flag(item, "activated") &&
                !Flag(item, "semiPersistent") && !rules.IsIndividualItem(id) && active.Add(Key(scene, id))) {
                plan.SceneBools.Add(new KeyValuePair<string, string>(scene, id));
            }
        }

        var ownInts = Numbers(own, "persistentIntItems", "value");
        var originInts = Numbers(origin, "persistentIntItems", "value");
        foreach (var item in Items(other, "persistentIntItems")) {
            if (plan.Count > MaxChanges) {
                break;
            }

            if (Text(item, "sceneName") is not { } scene || Text(item, "id") is not { } id || Flag(item, "semiPersistent") ||
                rules.IsIndividualItem(id) || IntOf(item, "value") is not { } value) {
                continue;
            }

            // No se sabe hacia dónde van (suben o bajan): entra el que este mundo no tiene o no cambió desde la base
            var key = Key(scene, id);
            var inOrigin = originInts.TryGetValue(key, out var before);
            if (!ownInts.TryGetValue(key, out var now) ? !inOrigin || before != value : inOrigin && now == before && value != now) {
                ownInts[key] = value;
                plan.SceneInts.Add((scene, id, value));
            }
        }

        var rocks = Numbers(own, "geoRocks", "hitsLeft");
        var originRocks = Numbers(origin, "geoRocks", "hitsLeft");
        foreach (var item in Items(other, "geoRocks")) {
            if (plan.Count > MaxChanges) {
                break;
            }

            if (Text(item, "sceneName") is not { } scene || Text(item, "id") is not { } id ||
                IntOf(item, "hitsLeft") is not { } hits || hits is < 0 or > 1000) {
                continue;
            }

            var key = Key(scene, id);
            if (originRocks.TryGetValue(key, out var before) && hits >= before || rocks.TryGetValue(key, out var known) && hits >= known) {
                continue;
            }

            plan.GeoRocks.Add((scene, id, hits));
            rocks[key] = hits;
        }
    }

    private static Dictionary<string, int> Numbers(JObject scene, string list, string field) {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in Items(scene, list)) {
            // El primero, como lo busca el juego
            if (Text(item, "sceneName") is { } name && Text(item, "id") is { } id && IntOf(item, field) is { } value &&
                !numbers.ContainsKey(Key(name, id))) {
                numbers[Key(name, id)] = value;
            }
        }

        return numbers;
    }

    private static IEnumerable<JObject> Items(JObject scene, string name) {
        if (scene?[name] is JArray array) {
            foreach (var token in array) {
                if (token is JObject item) {
                    yield return item;
                }
            }
        }
    }

    private static string Text(JObject item, string name) =>
        item[name] is JValue { Type: JTokenType.String } value && (string) value is { Length: > 0 and <= MaxTextLength } text
            ? text
            : null;

    private static bool Flag(JObject item, string name) =>
        item[name] is JValue { Type: JTokenType.Boolean } value && (bool) value;

    /// <summary>Tiempo jugado de un personaje guardado (0 si no lo trae o no es un número).</summary>
    public static double PlayTime(JObject character) =>
        character?["playTime"] is JValue { Type: JTokenType.Float or JTokenType.Integer } value
            ? Convert.ToDouble(value.Value, System.Globalization.CultureInfo.InvariantCulture)
            : 0d;

    /// <summary>Si un personaje guardado en <c>players/</c> tiene más tiempo jugado que el de la partida (<paramref name="gameTime"/>) y debe entrar en ella.</summary>
    public static bool ShouldAdopt(JObject saved, double gameTime) => saved != null && PlayTime(saved) > gameTime;

    /// <summary>El personaje más jugado; con el mismo tiempo, el primero (<paramref name="kept"/>, el que ya se tenía).</summary>
    public static JObject MostPlayed(JObject kept, JObject other) {
        if (kept == null) {
            return other;
        }

        return other != null && PlayTime(other) > PlayTime(kept) ? other : kept;
    }

    /// <summary>Mundos que el invitado dice tener al unirse (en <c>Identify</c>): como mucho 4.</summary>
    public const int MaxListedWorlds = 4;

    /// <summary>Escribe la lista de mundos (identificador y revisión) tras la clave en <c>Identify</c>.</summary>
    public static void WriteList(PacketWriter writer, IReadOnlyList<KeyValuePair<string, long>> worlds) {
        var count = Math.Min(worlds.Count, MaxListedWorlds);
        writer.WriteByte((byte) count);
        for (var i = 0; i < count; i++) {
            writer.WriteString(worlds[i].Key);
            writer.WriteULong((ulong) Math.Max(0L, worlds[i].Value));
        }
    }

    /// <summary>
    /// Lee la lista de mundos de un invitado. Si falta (un cliente de antes), no es válida (más de 4, un identificador que
    /// no son 32 hexadecimales, un mensaje cortado) o se repite un identificador, devuelve una lista vacía: nunca falla.
    /// </summary>
    public static List<KeyValuePair<string, long>> ReadList(PacketReader reader) {
        var list = new List<KeyValuePair<string, long>>();
        try {
            if (reader.Remaining < 1) {
                return list;
            }

            var count = reader.ReadByte();
            if (count > MaxListedWorlds) {
                return new List<KeyValuePair<string, long>>();
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++) {
                var uid = reader.ReadString(64);
                var revision = reader.ReadULong();
                if (!WorldCopyPacket.IsHash(uid) || revision > long.MaxValue || !seen.Add(uid)) {
                    return new List<KeyValuePair<string, long>>();
                }

                list.Add(new KeyValuePair<string, long>(uid, (long) revision));
            }
        } catch (PacketException) {
            return new List<KeyValuePair<string, long>>();
        }

        return list;
    }
}
