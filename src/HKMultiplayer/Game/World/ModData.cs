using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Modding;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Los datos que otros mods guardan con cada partida (<c>ILocalSettings</c>). La Modding API los lleva en
/// <c>user&lt;ranura&gt;.modded.json</c> dentro del guardado normal del juego, que un mundo coop no usa. Aquí van en dos partes:
/// <list type="bullet">
/// <item><c>mods.json</c>: los que cambian el mundo para todos (<see cref="ModWorldData"/>), que viajan con él.</item>
/// <item><c>mods-local.json</c>: los de los demás mods, que son de este PC y no salen de él.</item>
/// </list>
/// </summary>
internal static class ModData {
    private const string SharedFile = "mods.json";
    private const string LocalFile = "mods-local.json";

    /// <summary>Señala una carpeta de Randomizer que hizo este mod: solo esas se borran.</summary>
    private const string FolderMark = "hkmultiplayer.txt";

    private const string SpoilerFile = "RawSpoiler.json";

    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private static readonly FieldInfo HolderField = typeof(GameManager).GetField("moddedData", Any);
    private static readonly FieldInfo EntriesField = HolderField?.FieldType.GetField("modData", Any);
    private static readonly FieldInfo SaveEvent = typeof(ModHooks).GetField("SaveLocalSettings", Any);
    private static readonly MethodInfo LoadMethod = typeof(ModHooks).GetMethod("OnLoadLocalSettings", Any);
    private static readonly MethodInfo AfterLoadMethod = typeof(ModHooks).GetMethod("OnAfterSaveGameLoad", Any);
    private static readonly MethodInfo SlotLoadedMethod = typeof(ModHooks).GetMethod("OnSavegameLoad", Any);

    /// <summary>Qué mod guarda con cada función de la API (se aprende la primera vez que se llama).</summary>
    private static readonly Dictionary<Delegate, string> SaverNames = new();

    private static string RandomizerRoot => Path.Combine(Application.persistentDataPath, "Randomizer 4");

    /// <summary>Lo de los mods del mundo que se está jugando.</summary>
    private static ModWorldData _current = new();

    /// <summary>
    /// Se está saliendo del mundo: solo entonces, con la pantalla en negro, se piden de nuevo los datos a ItemChanger y a
    /// Randomizer (decenas de milisegundos). Jugando se guarda la base y lo que cambió (<see cref="ModWorldData.Changes"/>).
    /// </summary>
    public static bool Leaving { get; set; }

    /// <summary>Los datos con los que se entra a un mundo.</summary>
    internal sealed class Pending {
        public ModWorldData Shared = new();
        public JObject Local = new();

        /// <summary>Lo que ya recibió el personaje con el que se entra; null si no se apuntó nunca.</summary>
        public JArray Items;
    }

    // =====================================================================================================
    // Pedir y dar los datos a los mods (hilo del juego)
    // =====================================================================================================

    private static JObject Collect(bool shared) {
        var entries = new JObject();
        if (EntriesField == null || SaveEvent?.GetValue(null) is not Delegate savers) {
            return entries;
        }

        var holder = Activator.CreateInstance(HolderField.FieldType, true);
        var target = (IDictionary) EntriesField.GetValue(holder);
        foreach (var saver in savers.GetInvocationList()) {
            if (SaverNames.TryGetValue(saver, out var known) && IsShared(known) != shared) {
                continue;
            }

            var before = target.Keys.Cast<string>().ToList();
            try {
                saver.DynamicInvoke(holder);
            } catch (Exception e) {
                Log.Warn($"Un mod no pudo dar los datos de su partida ({known ?? "desconocido"}): {e.GetBaseException().Message}");
                continue;
            }

            foreach (string key in target.Keys.Cast<string>().Except(before)) {
                SaverNames[saver] = key;
            }
        }

        foreach (DictionaryEntry entry in target) {
            if (IsShared((string) entry.Key) == shared && entry.Value is JToken token) {
                entries[(string) entry.Key] = token;
            }
        }

        return entries;
    }

    /// <summary>
    /// Pide los datos una vez con la pantalla en negro. Hasta entonces no se sabe cuáles son de Randomizer, y el primer guardado
    /// de la sesión se los pedía también a él, ya jugando (33 ms).
    /// </summary>
    private static void LearnNames() {
        if (SaveEvent?.GetValue(null) is Delegate savers && savers.GetInvocationList().Any(s => !SaverNames.ContainsKey(s))) {
            Collect(shared: false);
        }
    }

    private static bool IsShared(string mod) => Array.IndexOf(ModWorldData.Shared, mod) >= 0;

    /// <summary>Da a los mods sus datos, como hace la API al leer una ranura.</summary>
    public static void Apply(Pending pending, SaveGameData data, bool isHost) {
        pending ??= new Pending();
        _current = pending.Shared;
        Leaving = false;
        ItemChangerSync.OnWorldLoading(pending.Items, isHost, pending.Shared.Changes);
        var gm = GameManager.instance;
        if (gm == null || EntriesField == null || LoadMethod == null) {
            Log.Warn("La Modding API no tiene los datos de otros mods donde se esperaban: no se cargan");
            return;
        }

        var holder = Activator.CreateInstance(HolderField.FieldType, true);
        var target = (IDictionary) EntriesField.GetValue(holder);
        foreach (var name in ModWorldData.Shared) {
            if (pending.Shared.Entries[name] is { } entry) {
                target[name] = entry;
            } else if (InstalledVersion(name) != null) {
                // Sin datos se quedaría con el reparto del mundo anterior
                target[name] = new JObject();
            }
        }


        foreach (var entry in pending.Local) {
            if (!IsShared(entry.Key)) {
                target[entry.Key] = entry.Value;
            }
        }

        var names = string.Join(", ", target.Keys.Cast<string>().Where(k => target[k] is JToken { HasValues: true }).ToArray());
        HolderField.SetValue(gm, holder);
        LoadMethod.Invoke(null, new[] { holder });
        ItemChangerSync.MarkChanges();
        AfterLoadMethod?.Invoke(null, new object[] { data });
        SlotLoadedMethod?.Invoke(null, new object[] { gm.profileID });
        LearnNames();
        Log.Info($"Datos de otros mods cargados con el mundo: {(names.Length > 0 ? names : "ninguno")}");
    }

    /// <summary>El próximo mundo nuevo se queda con lo que ItemChanger y Randomizer tengan preparado.</summary>
    public static bool KeepForNewWorld { get; set; }

    /// <summary>Empieza un mundo nuevo: sin el reparto del anterior, o con el que se acaba de preparar para él.</summary>
    public static void StartNew() {
        var keep = KeepForNewWorld;
        KeepForNewWorld = false;
        _current = new ModWorldData();
        Leaving = false;
        ItemChangerSync.OnWorldLoading(null, true, null);
        if (keep) {
            _current.Entries = Collect(shared: true);
            AddSpoiler(_current);
            return;
        }

        if (EntriesField == null || LoadMethod == null) {
            return;
        }

        var holder = Activator.CreateInstance(HolderField.FieldType, true);
        var target = (IDictionary) EntriesField.GetValue(holder);
        foreach (var name in ModWorldData.Shared.Where(n => InstalledVersion(n) != null)) {
            target[name] = new JObject();
        }

        if (target.Count > 0) {
            LoadMethod.Invoke(null, new[] { holder });
        }

        LearnNames();
    }

    private static void AddSpoiler(ModWorldData shared) {
        if (shared.Entries[ModWorldData.Randomizer] is not JObject randomizer || (int?) randomizer["ProfileID"] is not { } profile) {
            return;
        }

        var spoiler = Path.Combine(Path.Combine(RandomizerRoot, "user" + profile), SpoilerFile);
        if (File.Exists(spoiler)) {
            shared.Spoiler = ModWorldData.Zip(File.ReadAllText(spoiler));
        } else {
            Log.Warn("La partida es de Randomizer pero falta su reparto en este PC: su ayuda de lógica no funcionará");
        }
    }

    // =====================================================================================================
    // Guardar
    // =====================================================================================================

    private static void RefreshShared() {
        // Nunca se cambia por datos vacíos: un mod que falla al guardar no puede dejar el mundo sin su reparto
        var entries = Collect(shared: true);
        if (_current.Entries.Properties().Any(p => entries[p.Name] == null)) {
            Log.Warn("Un mod no dio los datos del mundo: se quedan los anteriores con lo que cambió desde entonces");
            return;
        }

        // Un objeto nuevo: el anterior puede estar escribiéndose en otro hilo
        _current.Entries = entries;
        ItemChangerSync.ForgetChanges();
    }

    /// <summary>El anfitrión guardó el mundo: se guardan también los datos de los mods. Se escriben en otro hilo.</summary>
    public static void SaveHost(string worldId) {
        var folder = Path.Combine(WorldStore.Root, worldId);
        WriteLocal(folder);
        if (_current.IsEmpty) {
            return;
        }

        if (Leaving) {
            RefreshShared();
        }

        var text = Snapshot();
        WorldStore.InBackground(() => {
            SafeFile.Write(Path.Combine(folder, SharedFile), text());
            return true;
        });
    }

    /// <summary>Lo compartido tal como está ahora, para pasarlo a texto en otro hilo.</summary>
    private static Func<string> Snapshot() {
        var copy = new ModWorldData { Entries = _current.Entries, Spoiler = _current.Spoiler, OwnerItems = ItemChangerSync.ReceivedItems(), Changes = ItemChangerSync.Changes() };
        return copy.ToText;
    }

    /// <summary>Los datos de los demás mods en este PC. <paramref name="folder"/> es la del mundo (o su copia local).</summary>
    public static void WriteLocal(string folder) {
        var entries = Collect(shared: false);
        if (entries.Count > 0) {
            WorldStore.InBackground(() => {
                SafeFile.Write(Path.Combine(folder, LocalFile), entries.ToString(Formatting.None));
                return true;
            });
        }
    }

    /// <summary>Para un invitado que entra: lo compartido, listo para pasarlo a texto en otro hilo; null si no hay.</summary>
    public static Func<string> ForGuest() => _current.IsEmpty ? null : Snapshot();

    // =====================================================================================================
    // Leer
    // =====================================================================================================

    /// <summary>Los datos de un mundo de este PC. Lanza si los compartidos están y no se pueden leer.</summary>
    public static Pending Read(string worldId) {
        var folder = Path.Combine(WorldStore.Root, worldId);
        var pending = new Pending { Local = ReadLocal(folder) };
        if (ReadSharedText(worldId) is { } text) {
            // También lo de este PC pasa por el filtro: el mundo pudo llegar de otro jugador
            pending.Shared = ModWorldData.ParseReceived(text, IsAddon);
            pending.Items = pending.Shared.OwnerItems;
            Prepare(pending.Shared);
        }

        return pending;
    }

    /// <summary>Lo compartido de un mundo, en texto; null si no tiene.</summary>
    public static string ReadSharedText(string worldId) {
        var path = Path.Combine(Path.Combine(WorldStore.Root, worldId), SharedFile);
        Exception problem = null;
        foreach (var candidate in SafeFile.Candidates(path)) {
            try {
                if (File.Exists(candidate)) {
                    var text = SafeFile.ReadAllText(candidate);
                    ModWorldData.Parse(text);
                    return text;
                }
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                problem = e;
                Log.Warn($"No se pudo leer {Path.GetFileName(candidate)}: {e.Message}");
            }
        }

        return problem == null ? null : throw new InvalidDataException("los datos de Randomizer del mundo están dañados", problem);
    }

    public static void WriteSharedText(string worldId, string text) =>
        SafeFile.Write(Path.Combine(Path.Combine(WorldStore.Root, worldId), SharedFile), text);

    /// <summary>Lo que ya recibió el personaje que va dentro de la partida de un mundo (null si no se apuntó).</summary>
    public static JArray ReadOwnerItems(string worldId) => ReadSharedText(worldId) is { } text ? ModWorldData.Parse(text).OwnerItems : null;

    /// <summary>Entra otro personaje en la partida del mundo: lo que él ya recibió.</summary>
    public static void WriteOwnerItems(string worldId, JArray items) {
        if (ReadSharedText(worldId) is { } text) {
            var data = ModWorldData.Parse(text);
            data.OwnerItems = items ?? new JArray();
            WriteSharedText(worldId, data.ToText());
        }
    }

    public static JObject ReadLocal(string folder) {
        try {
            var path = Path.Combine(folder, LocalFile);
            return File.Exists(path) ? JObject.Parse(SafeFile.ReadAllText(path)) : new JObject();
        } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
            Log.Warn($"Los datos de otros mods de este PC no se pudieron leer: {e.Message}");
            return new JObject();
        }
    }

    /// <summary>Al crear un mundo desde una partida normal: sus datos de mods pasan al mundo.</summary>
    public static void CopySlot(int slot, string worldId) {
        var path = Path.Combine(Application.persistentDataPath, $"user{slot}.modded.json");
        if (!File.Exists(path) || JObject.Parse(File.ReadAllText(path))["modData"] is not JObject all) {
            return;
        }

        var shared = new ModWorldData();
        var local = new JObject();
        foreach (var entry in all) {
            (IsShared(entry.Key) ? shared.Entries : local)[entry.Key] = entry.Value;
        }

        AddSpoiler(shared);
        if (!shared.IsEmpty) {
            WriteSharedText(worldId, shared.ToText());
        }

        SafeFile.Write(Path.Combine(Path.Combine(WorldStore.Root, worldId), LocalFile), local.ToString(Formatting.None));
    }

    /// <summary>
    /// Randomizer lee el reparto de un archivo de su carpeta: se deja en una propia de ese reparto, nunca en la de una
    /// ranura del jugador. Sirve en cualquier hilo.
    /// </summary>
    public static void Prepare(ModWorldData data) {
        if (data.Spoiler == null || data.Entries[ModWorldData.Randomizer] is not JObject randomizer) {
            return;
        }

        var text = ModWorldData.Unzip(data.Spoiler);
        var profile = ModWorldData.ProfileFor(text);
        var folder = Path.Combine(_randomizerRoot ??= RandomizerRoot, "user" + profile);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FolderMark), "HKMultiplayer: reparto de un mundo coop. Se borra solo al abrir otro.");
        var path = Path.Combine(folder, SpoilerFile);
        if (!File.Exists(path) || File.ReadAllText(path) != text) {
            File.WriteAllText(path, text);
        }

        randomizer["ProfileID"] = profile;
        foreach (var other in Directory.GetDirectories(_randomizerRoot, "user*")) {
            if (Path.GetFileName(other) != "user" + profile && File.Exists(Path.Combine(other, FolderMark))) {
                try {
                    Directory.Delete(other, true);
                } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                    Log.Warn($"No se pudo borrar un reparto anterior: {e.Message}");
                }
            }
        }
    }

    private static string _randomizerRoot;

    /// <summary>En el hilo del juego: la carpeta de datos solo se puede preguntar ahí.</summary>
    public static void Install() => _randomizerRoot = RandomizerRoot;

    // =====================================================================================================
    // Mods que hacen falta
    // =====================================================================================================

    /// <summary>Versiones de los mods de los que depende el mundo (null si el mundo no depende de ninguno).</summary>
    public static JObject RequiredMods() {
        if (_current.IsEmpty) {
            return null;
        }

        var result = new JObject();
        foreach (var name in ModWorldData.Shared) {
            if (_current.Entries[name] != null) {
                result[name] = InstalledVersion(name) ?? string.Empty;
            }
        }

        return result;
    }

    /// <summary>Qué le falta a este PC para jugar el mundo de otro, para decírselo al jugador; null si nada.</summary>
    public static string Missing(JObject required) {
        foreach (var name in ModWorldData.Shared) {
            if (required?[name] is not JValue { Type: JTokenType.String } value) {
                continue;
            }

            var theirs = WorldCopyPacket.CleanText((string) value, 40);
            var mine = InstalledVersion(name);
            var label = name == ModWorldData.ItemChanger ? "ItemChanger" : "Randomizer";
            if (mine == null) {
                return Lang.F("Este mundo usa {0} {1} y no lo tienes instalado", "This world uses {0} {1} and you don't have it installed", label, Short(theirs));
            }

            if (mine != theirs) {
                return Lang.F("Este mundo usa {0} {1} y tú tienes la {2}: deben ser iguales",
                    "This world uses {0} {1} and you have {2}: they must match", label, Short(theirs), Short(mine));
            }
        }

        return null;
    }

    /// <summary>Sin el número de compilación que algunos mods ponen tras un «+».</summary>
    private static string Short(string version) => version.Split('+')[0];

    private static string InstalledVersion(string name) => ModHooks.GetAllMods(true).FirstOrDefault(m => m.GetName() == name)?.GetVersion();

    /// <summary>
    /// Si es una clase de otro mod instalado que amplía ItemChanger o Randomizer (hereda de una suya): los hay que añaden
    /// objetos o sitios. Cualquier otra se rechaza.
    /// </summary>
    public static bool IsAddon(string typeName) {
        var comma = typeName.IndexOf(", ", StringComparison.Ordinal);
        if (comma <= 0 || typeName.IndexOfAny(new[] { '[', '`' }) >= 0) {
            return false;
        }

        var assembly = typeName.Substring(comma + 2);
        var type = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assembly)
            ?.GetType(typeName.Substring(0, comma), false);
        for (var parent = type?.BaseType; parent != null; parent = parent.BaseType) {
            if (IsExtensible(parent)) {
                return true;
            }
        }

        return type != null && type.GetInterfaces().Any(IsExtensible);
    }

    private static bool IsExtensible(Type type) =>
        type.Assembly.GetName().Name is "ItemChanger" or "RandomizerMod" or "RandomizerCore" or "RandomizerCore.Json";
}
