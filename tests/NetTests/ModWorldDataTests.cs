using System;
using System.IO;
using System.Linq;
using HKMultiplayer.Game.World;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Tests;

/// <summary>Los datos de Randomizer que viajan con el mundo: el filtro de lo que llega de otro PC y la lista de cambios.</summary>
public static partial class Program {
    private static void RunModWorldDataTests() {
        Run("Datos de mods: ida y vuelta igual, sin tocar el original", ModDataRoundTrip);
        Run("Datos de mods: se rechazan clases que no son de ItemChanger ni de Randomizer", ModDataRejectsTypes);
        Run("Datos de mods: el reparto de Randomizer pasa por el mismo filtro", ModDataChecksSpoiler);
        Run("Datos de mods: los de otros mods no entran", ModDataDropsOtherMods);
        Run("Datos de mods: listas de lo recibido limpias y con tope", ModDataCleansItems);
        Run("Datos de mods: lo encontrado junta la base y los cambios", ModDataFindsItems);
        Run("Datos de mods: la carpeta del reparto nunca es la de una ranura", ModDataProfile);
    }

    private static bool NoAddons(string type) => false;

    private static JObject ModEntries(string type = "ItemChanger.Placements.ShopPlacement, ItemChanger") => new() {
        ["ItemChangerMod"] = new JObject {
            ["value"] = new JObject {
                ["Placements"] = new JObject {
                    ["Sly"] = new JObject {
                        ["$type"] = type,
                        ["Items"] = new JArray(new JObject { ["name"] = "A", ["obtainState"] = 1 }, new JObject { ["name"] = "B", ["obtainState"] = 0 })
                    }
                }
            }
        },
        ["Randomizer 4"] = new JObject { ["TrackerData"] = new JObject { ["visitedTransitions"] = new JObject { ["Town[left1]"] = "X[right1]" } } }
    };

    private static void Check(bool ok, string what) {
        if (!ok) {
            throw new Exception(what);
        }
    }

    private static bool Rejected(string text) {
        try {
            ModWorldData.ParseReceived(text, NoAddons);
            return false;
        } catch (Exception e) when (e is InvalidDataException or Newtonsoft.Json.JsonException) {
            return true;
        }
    }

    private static void ModDataRoundTrip() {
        var entries = ModEntries();
        var data = new ModWorldData { Entries = entries, OwnerItems = new JArray("Sly|0"), Changes = new JArray("I|1|Sly") };
        var parent = entries["ItemChangerMod"].Parent;
        var back = ModWorldData.ParseReceived(data.ToText(), NoAddons);
        Check(JToken.DeepEquals(back.Entries, entries) && (string) back.OwnerItems[0] == "Sly|0" && (string) back.Changes[0] == "I|1|Sly", "no llegó igual");
        Check(entries.Parent == null && entries["ItemChangerMod"].Parent == parent, "escribirlo cambió el original");
        Check(ModWorldData.Parse(new ModWorldData().ToText()).OwnerItems == null, "sin lista tiene que seguir sin lista");
    }

    private static void ModDataRejectsTypes() {
        foreach (var type in new[] {
                     "System.Diagnostics.Process, System", "System.Windows.Data.ObjectDataProvider, PresentationFramework",
                     "ItemChanger.Placements.ShopPlacement, ItemChanger2", "ItemChanger.X, ItemChanger, Version=1.0.0.0",
                     "System.Collections.Generic.List`1[[System.IO.FileInfo, mscorlib]], ItemChanger", "ItemChanger.X, ItemChanger\n",
                     "System.IO.FileInfo", "", " ItemChanger.X, ItemChanger"
                 }) {
            Check(Rejected(new ModWorldData { Entries = ModEntries(type) }.ToText()), "aceptó " + type);
        }

        // Escrito con escapes, repetido o con otra propiedad especial
        var text = new ModWorldData { Entries = ModEntries() }.ToText();
        Check(Rejected(text.Replace("\"$type\":\"ItemChanger.Placements.ShopPlacement, ItemChanger\"", "\"\\u0024type\":\"System.IO.FileInfo, mscorlib\"")), "aceptó el nombre con escapes");
        Check(Rejected(text.Replace("\"$type\":", "\"$value\":")), "aceptó $value");
        Check(Rejected(text.Replace("\"$type\":\"ItemChanger.Placements.ShopPlacement, ItemChanger\"", "\"$type\":{\"a\":1}")), "aceptó un $type que no es texto");
        var allowed = ModWorldData.ParseReceived(new ModWorldData { Entries = ModEntries("Extra.Item, Extra") }.ToText(), t => t == "Extra.Item, Extra");
        Check(allowed.Entries.Count == 2, "no aceptó la ampliación instalada");
    }

    private static void ModDataChecksSpoiler() {
        string With(string spoiler) => new ModWorldData { Entries = ModEntries(), Spoiler = ModWorldData.Zip(spoiler) }.ToText();
        Check(!Rejected(With("{\"LM\":{\"$type\":\"RandomizerCore.Logic.LogicManager, RandomizerCore\"}}")), "rechazó un reparto bueno");
        Check(Rejected(With("{\"LM\":{\"$type\":\"System.IO.FileInfo, mscorlib\"}}")), "aceptó una clase ajena en el reparto");
        Check(Rejected(With("no es json")), "aceptó un reparto que no es JSON");
        Check(Rejected(new ModWorldData { Spoiler = "###" }.ToText()), "aceptó un reparto dañado");
        Check(Rejected(With("\"" + new string('a', 17 * 1024 * 1024) + "\"")), "aceptó un reparto gigante");
    }

    private static void ModDataDropsOtherMods() {
        var entries = ModEntries();
        entries["OtroMod"] = new JObject { ["$type"] = "System.Diagnostics.Process, System" };
        var back = ModWorldData.ParseReceived(new ModWorldData { Entries = entries }.ToText(), NoAddons);
        Check(back.Entries.Count == 2 && back.Entries["OtroMod"] == null, "entró otro mod");
    }

    private static void ModDataCleansItems() {
        var items = ModWorldData.CleanItems(new JArray("Sly|0", 5, new JObject(), "", new string('x', 500), null, "Sly|1"));
        Check(items.Count == 2 && (string) items[1] == "Sly|1", "no quedó limpia");
        Check(ModWorldData.CleanItems(new JArray(Enumerable.Range(0, 30000).Select(i => (object) ("a|" + i)).ToArray())).Count == 20000, "sin tope");
    }

    private static void ModDataFindsItems() {
        var data = new ModWorldData { Entries = ModEntries(), Changes = new JArray("I|1|Sly", "I|0|Sly", "V|4|Sly", "T|0|Town[right1]", "mal", "I|x|Sly", "Z|0|a") };
        var (items, transitions) = data.Found();
        Check(string.Join(",", items) == "Sly|0,Sly|1", "objetos: " + string.Join(",", items));
        Check(string.Join(",", transitions) == "Town[left1],Town[right1]", "pasos: " + string.Join(",", transitions));
    }

    private static void ModDataProfile() {
        var profile = ModWorldData.ProfileFor("uno");
        Check(profile >= 10000 && profile == ModWorldData.ProfileFor("uno") && profile != ModWorldData.ProfileFor("dos"), "carpeta " + profile);
    }
}
