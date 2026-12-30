using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// «Compartir objetos» (ajuste del host, desactivado por defecto; lo pidió un jugador en Discord): lo que recoge uno lo
/// reciben también todos los conectados. Sin el ajuste no cambia nada: cada personaje recoge lo suyo, como siempre
/// (<see cref="CharacterData"/>).
/// <para>
/// Cuenta como objeto todo lo que va al inventario: habilidades y hechizos, artes del aguijón y sus mejoras, amuletos y
/// muescas, llaves, mapas y alfileres, reliquias, huevos rancios, mineral pálido, fragmentos de máscara y de vasija. No
/// cuentan el geo ni la esencia: son monedas, y el geo ya se puede regalar. Lo que se gasta (llaves, mineral, reliquias
/// vendidas) no se comparte: cada uno gasta lo suyo.
/// </para>
/// <para>
/// Cada PC compara su inventario cada medio segundo con el de la vez anterior y envía lo que ganó. Quien lo recibe se lo
/// suma, y el objeto de la sala (el brillante, el fragmento) queda recogido también para él: así no lo cobra dos veces, y
/// si está en esa sala desaparece. Solo cuenta lo que se gana estando conectados: lo de antes de unirse se queda en su
/// sala para quien no lo tiene.
/// </para>
/// </summary>
internal sealed partial class SharedItems {
    /// <summary>Lo que acaba de ganar un jugador: campos del inventario y objetos de sala recogidos (jugador → todos).</summary>
    public const MessageType Gained = (MessageType) 142;

    /// <summary>Versión del formato del mensaje: con otra, se ignora.</summary>
    private const byte FormatVersion = 1;

    /// <summary>Cada cuánto se compara el inventario.</summary>
    private const float CheckInterval = 0.5f;

    /// <summary>
    /// Más cambios que esto de una vez no son una recogida sino una carga del personaje (entrar a un mundo, restaurar una
    /// copia, ponerse al nivel del host): se toman como punto de partida sin enviar nada.
    /// </summary>
    private const int MaxChangesPerPickup = 8;

    /// <summary>Máximo aceptado de otro PC en un mensaje (campos y objetos de sala) y de lo que suma un contador.</summary>
    private const int MaxEntries = 64;

    private const int MaxCounterGain = 20;

    /// <summary>Objetos de sala que dan algo del inventario (el resto de <see cref="CharacterData"/> no se comparte).</summary>
    private static readonly string[] ItemPrefixes = { "Shiny", "Heart Piece", "Vessel Fragment" };

    private enum Kind : byte {
        /// <summary>Sí/no: basta con que lo tenga uno.</summary>
        Flag,

        /// <summary>Cantidad que se gana y se gasta: se suma lo ganado.</summary>
        Counter,

        /// <summary>Nivel: se queda el más alto.</summary>
        Level,

        /// <summary>Fragmentos de máscara: se cuentan como total (máscaras × 4 + fragmentos).</summary>
        MaskShards,

        /// <summary>Fragmentos de vasija: total (vasijas × 3 + fragmentos).</summary>
        VesselShards
    }

    private static IEnumerable<string> Numbered(string prefix, int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(i => prefix + i);

    private static readonly string[] FlagNames = new[] {
            // Habilidades
            "hasDash", "canDash", "canBackDash", "hasShadowDash", "canShadowDash", "hasWalljump", "canWallJump",
            "hasDoubleJump", "hasSuperDash", "canSuperDash", "hasAcidArmour", "hasKingsBrand", "hasDreamNail",
            "dreamNailUpgraded", "hasDreamGate", "hasSpell",
            // Artes del aguijón
            "hasNailArt", "hasCyclone", "hasDashSlash", "hasUpwardSlash", "hasAllNailArts", "honedNail",
            // Llaves y objetos
            "hasLantern", "hasTramPass", "hasQuill", "hasCityKey", "hasSlykey", "hasWhiteKey", "hasWaterwaysKey",
            "hasSpaKey", "hasLoveKey", "hasMenderKey", "gotLurkerKey", "gotQueenFragment", "gotKingFragment",
            "hasHuntersMark",
            // Mapas, alfileres y marcadores
            "hasMap", "mapDirtmouth", "mapCrossroads", "mapGreenpath", "mapFogCanyon", "mapRoyalGardens",
            "mapFungalWastes", "mapCity", "mapWaterways", "mapMines", "mapDeepnest", "mapCliffs", "mapOutskirts",
            "mapRestingGrounds", "mapAbyss", "hasPin", "hasPinBench", "hasPinCocoon", "hasPinDreamPlant",
            "hasPinGuardian", "hasPinBlackEgg", "hasPinShop", "hasPinSpa", "hasPinStag", "hasPinTram", "hasPinGhost",
            "hasPinGrub", "hasMarker", "hasMarker_r", "hasMarker_b", "hasMarker_y", "hasMarker_w",
            // Amuletos
            "hasCharm", "gotShadeCharm",
            // Dónde se consiguió cada muesca, fragmento o compra: con lo recibido, la tienda o la sala ya no lo ofrece otra vez
            "notchShroomOgres", "notchFogCanyon", "gotGrimmNotch", "salubraBlessing", "vesselFragStagNest",
            "slySimpleKey", "slyRancidEgg", "gotSlyCharm"
        }
        .Concat(Numbered("gotCharm_", 1, 40))
        .Concat(Numbered("foundTrinket", 1, 4))
        .Concat(Numbered("slyShellFrag", 1, 4)).Concat(Numbered("slyVesselFrag", 1, 4))
        .Concat(Numbered("slyNotch", 1, 2)).Concat(Numbered("salubraNotch", 1, 4))
        .ToArray();

    private static readonly string[] CounterNames = new[] { "simpleKeys", "rancidEggs", "ore", "charmSlots" }
        .Concat(Numbered("trinket", 1, 4)).ToArray();

    private static readonly string[] LevelNames = {
        "fireballLevel", "quakeLevel", "screamLevel", "nailSmithUpgrades", "nailDamage", "royalCharmState"
    };

    /// <summary>Un dato del inventario con su lector y escritor (sin reflexión ni cajas en cada lectura).</summary>
    private sealed class Entry {
        public string Name;
        public Kind Kind;
        public Func<PlayerData, int> Get;
        public Action<PlayerData, int> Set;
    }

    private static readonly Entry[] Entries = BuildEntries();

    private static Entry[] BuildEntries() {
        var entries = new List<Entry>();
        void Add(string name, Kind kind) {
            var field = typeof(PlayerData).GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field == null || (field.FieldType != typeof(bool) && field.FieldType != typeof(int))) {
                Log.Warn($"Compartir objetos: el juego no tiene el dato {name}");
                return;
            }

            var pd = Expression.Parameter(typeof(PlayerData), "pd");
            var value = Expression.Parameter(typeof(int), "value");
            var access = Expression.Field(pd, field);
            Expression read = field.FieldType == typeof(bool)
                ? Expression.Condition(access, Expression.Constant(1), Expression.Constant(0))
                : access;
            Expression write = field.FieldType == typeof(bool)
                ? Expression.Assign(access, Expression.NotEqual(value, Expression.Constant(0)))
                : Expression.Assign(access, value);
            entries.Add(new Entry {
                Name = name, Kind = kind,
                Get = Expression.Lambda<Func<PlayerData, int>>(read, pd).Compile(),
                Set = Expression.Lambda<Action<PlayerData, int>>(write, pd, value).Compile()
            });
        }

        foreach (var name in FlagNames) {
            Add(name, Kind.Flag);
        }

        foreach (var name in CounterNames) {
            Add(name, Kind.Counter);
        }

        foreach (var name in LevelNames) {
            Add(name, Kind.Level);
        }

        // Los totales de fragmentos los calcula Total; el dato es solo su nombre en el mensaje
        entries.Add(new Entry { Name = "heartPieces", Kind = Kind.MaskShards });
        entries.Add(new Entry { Name = "vesselFragments", Kind = Kind.VesselShards });
        return entries.ToArray();
    }

    private static SharedItems _active;
    private static bool _hooked;

    private readonly MessageHandler _onGained;
    private GameSession _session;

    /// <summary>Último valor visto de cada dato (para los fragmentos, el total más alto visto).</summary>
    private readonly int[] _seen = new int[Entries.Length];

    /// <summary>Valores antes y después de aplicar lo recibido (reutilizados: sin arrays nuevos por mensaje).</summary>
    private readonly int[] _before = new int[Entries.Length];

    private readonly int[] _after = new int[Entries.Length];

    private bool _hasSnapshot;
    private PlayerData _snapshotOf;
    private string _snapshotWorld;
    private float _nextCheck;
    private bool _applying;

    /// <summary>Lo ganado por este PC aún sin enviar (índice del dato y valor: 1, lo sumado o el nivel).</summary>
    private readonly List<(int Index, int Value)> _outFields = new();

    private readonly List<(string Scene, string Id)> _outItems = new();

    /// <summary>Lo recibido sin caballero (en el menú o cargando): se aplica al volver.</summary>
    private readonly List<(string From, List<(int Index, int Value)> Fields, List<(string Scene, string Id)> Items)> _pending = new();

    /// <summary>Objetos de sala de esta sala que no estaban recogidos al entrar (para ver cuáles se recogen).</summary>
    private readonly List<PersistentBoolItem> _roomItems = new();

    /// <summary>Objetos de sala ya enviados en esta partida (no se repiten al guardar la sala otra vez).</summary>
    private readonly HashSet<string> _sentItems = new();

    /// <summary>Los sí/no que cambiaron al aplicar el mensaje de otro jugador (se reutiliza).</summary>
    private readonly HashSet<string> _newFlags = new();

    static SharedItems() {
        MessageRoutes.Register(Gained, Route.Everyone, reliable: true);
    }

    public SharedItems() {
        _onGained = OnGained;
    }

    private static bool Enabled => Features.HostSettings.Current.SharedItems;

    /// <summary>Si estaba activado en la última revisión; null hasta la primera de la sesión.</summary>
    private bool? _wasEnabled;

    public void Attach(GameSession session) {
        _session = session;
        _active = this;
        _hasSnapshot = false;
        _wasEnabled = null;
        _pending.Clear();
        _sentItems.Clear();
        session.On(Gained, _onGained);
    }

    public void Detach() {
        if (_session != null) {
            _session.On(Gained, null);
            _session = null;
        }

        _pending.Clear();
        _outFields.Clear();
        _outItems.Clear();
        _roomItems.Clear();
        _purchases.Clear();
        _hasSnapshot = false;
        if (_active == this) {
            _active = null;
        }
    }

    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        // Los objetos de sala que están sin recoger al entrar: los únicos cuya recogida se envía
        On.PersistentBoolItem.Start += (orig, self) => {
            orig(self);
            var active = _active;
            if (active?._session != null && self != null && !self.semiPersistent && IsItem(self.gameObject.name) &&
                !self.persistentBoolData.activated) {
                active._roomItems.Add(self);
            }
        };
        // Al salir de la sala el juego guarda cada objeto: lo recogido sin que se notara antes también se envía
        On.SceneData.SaveMyState_PersistentBoolData += (orig, self, data) => {
            orig(self, data);
            _active?.OnSaved(data);
        };
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, _) => _active?._roomItems.Clear();
        // Las tiendas: no cobrar lo que ya compró un compañero (SharedItems.Shop.cs)
        InstallShopHooks();
    }

    private static bool IsItem(string id) {
        if (string.IsNullOrEmpty(id)) {
            return false;
        }

        foreach (var prefix in ItemPrefixes) {
            if (id.StartsWith(prefix, StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    private static string Key(string scene, string id) => scene + "/" + id;

    // =====================================================================================================
    // Lo propio
    // =====================================================================================================

    /// <summary>Cada frame (barato: compara cada medio segundo).</summary>
    /// <summary>Compara ya, antes de que otra parte del mod dé un objeto por su lado (<see cref="ItemChangerSync"/>).</summary>
    public static void FlushNow() {
        if (_active is { _hasSnapshot: true, _session: not null } items && PlayerData.instance is { } pd && pd == items._snapshotOf) {
            items.Compare(pd);
            items.Flush();
        }
    }

    /// <summary>Lo ganado desde <see cref="FlushNow"/> ya se compartió: pasa a ser el punto de partida.</summary>
    public static void Rebase() {
        if (_active is { _hasSnapshot: true } items && PlayerData.instance is { } pd && pd == items._snapshotOf) {
            items.TakeSnapshot(pd, items._snapshotWorld);
        }
    }

    public void Update() {
        var pd = PlayerData.instance;
        if (_session == null || pd == null) {
            return;
        }

        var now = Time.unscaledTime;
        if (now < _nextCheck) {
            return;
        }

        _nextCheck = now + CheckInterval;
        var world = CoopSaves.ActiveWorld?.Id;
        if (Knight.Instance == null || world == null) {
            // En el menú o sin mundo: al volver se toma de nuevo el punto de partida
            _hasSnapshot = false;
            return;
        }

        NoticeWhenTurnedOn();
        if (_pending.Count > 0) {
            ApplyPending(pd);
        }

        if (!_hasSnapshot || _snapshotOf != pd || _snapshotWorld != world) {
            TakeSnapshot(pd, world);
            return;
        }

        Compare(pd);
        Flush();
    }

    /// <summary>
    /// Al activarse a mitad de partida, dice que solo cuenta lo que se recoja desde ahora y cómo recibir lo que el host ya
    /// tenía (<see cref="Features.MatchHostLevel"/>): un jugador lo activó en un mundo avanzado y creyó que no funcionaba,
    /// porque su amigo seguía sin nada.
    /// </summary>
    private void NoticeWhenTurnedOn() {
        var turnedOn = _wasEnabled == false && Enabled;
        _wasEnabled = Enabled;
        if (!turnedOn) {
            return;
        }

        var text = Lang.T("Compartir objetos: lo que recoja uno desde ahora es de todos.",
            "Shared items: from now on, what one player picks up is everyone's.");
        if (Features.HostSettings.Current.AllowMatchHost) {
            text += "\n" + (_session.IsHost
                ? Lang.T("Para lo que ya tenías, tu amigo, en un banco: Pausa › Multijugador › Compañeros",
                    "For what you already had, your friend, on a bench: Pause › Multiplayer › Partners")
                : Lang.T("Para lo que el host ya tenía, siéntate en un banco: Pausa › Multijugador › Compañeros",
                    "For what the host already had, sit on a bench: Pause › Multiplayer › Partners"));
        }

        Notice.Show(text, 10f);
    }

    private void TakeSnapshot(PlayerData pd, string world) {
        for (var i = 0; i < Entries.Length; i++) {
            _seen[i] = Read(Entries[i], pd);
        }

        _hasSnapshot = true;
        _snapshotOf = pd;
        _snapshotWorld = world;
        _outFields.Clear();
    }

    private void Compare(PlayerData pd) {
        _outFields.Clear();
        var changes = 0;
        for (var i = 0; i < Entries.Length; i++) {
            var entry = Entries[i];
            var value = Read(entry, pd);
            var before = _seen[i];
            if (value == before) {
                continue;
            }

            changes++;
            switch (entry.Kind) {
                case Kind.Flag:
                    _seen[i] = value;
                    if (value != 0) {
                        _outFields.Add((i, 1));
                    }

                    break;
                case Kind.Counter:
                    _seen[i] = value;
                    if (value > before) {
                        _outFields.Add((i, value - before));
                    }

                    break;
                case Kind.Level:
                    _seen[i] = value;
                    if (value > before) {
                        _outFields.Add((i, value));
                    }

                    break;
                default:
                    // El total de fragmentos baja un momento al juntarse una máscara (los fragmentos vuelven a 0 antes de
                    // sumar la máscara): solo cuenta lo que pasa del más alto visto
                    if (value > before) {
                        _seen[i] = value;
                        _outFields.Add((i, value - before));
                    } else {
                        changes--;
                    }

                    break;
            }
        }

        if (changes > MaxChangesPerPickup) {
            // Una carga del personaje, no una recogida
            Log.Info($"Compartir objetos: {changes} cambios de una vez en el inventario, se toman como punto de partida");
            _outFields.Clear();
            return;
        }

        if (_outFields.Count > 0) {
            // Lo ganado ahora: el objeto de la sala que se acaba de recoger también
            NoteCollectedRoomItems();
        }
    }

    /// <summary>Objetos de la sala que estaban sin recoger al entrar y ya no están, o cuya FSM dice que se recogieron.</summary>
    private void NoteCollectedRoomItems() {
        for (var i = _roomItems.Count - 1; i >= 0; i--) {
            var item = _roomItems[i];
            // Destruido (el objeto se va al recogerlo) o con su FSM en «recogido». Uno solo apagado no cuenta: puede ser
            // uno que aún no aparece
            var destroyed = item == null;
            if (destroyed || IsActivated(item)) {
                if ((object) item != null) {
                    QueueItem(item.persistentBoolData.sceneName, item.persistentBoolData.id);
                }

                _roomItems.RemoveAt(i);
            }
        }
    }

    private static bool IsActivated(PersistentBoolItem item) {
        foreach (var fsm in item.GetComponents<PlayMakerFSM>()) {
            var activated = fsm.FsmVariables.FindFsmBool("Activated");
            if (activated != null) {
                return activated.Value;
            }
        }

        return item.persistentBoolData.activated;
    }

    private void OnSaved(PersistentBoolData data) {
        if (_applying || _session == null || data == null || !data.activated || data.semiPersistent || !IsItem(data.id)) {
            return;
        }

        // Solo los que estaban sin recoger al entrar en la sala: los ya recogidos de antes se guardan igual al salir
        for (var i = _roomItems.Count - 1; i >= 0; i--) {
            var item = _roomItems[i];
            if (item != null && item.persistentBoolData.id == data.id && item.persistentBoolData.sceneName == data.sceneName) {
                _roomItems.RemoveAt(i);
                QueueItem(data.sceneName, data.id);
                Flush();
                return;
            }
        }
    }

    private void QueueItem(string scene, string id) {
        if (!string.IsNullOrEmpty(scene) && !string.IsNullOrEmpty(id) && _sentItems.Add(Key(scene, id))) {
            _outItems.Add((scene, id));
        }
    }

    private void Flush() {
        if (_outFields.Count == 0 && _outItems.Count == 0) {
            return;
        }

        if (!Enabled || _session == null || !_session.CanSend) {
            _outFields.Clear();
            _outItems.Clear();
            return;
        }

        var fields = Math.Min(_outFields.Count, MaxEntries);
        var items = Math.Min(_outItems.Count, MaxEntries);
        var writer = _session.Begin(Gained);
        writer.WriteByte(FormatVersion);
        writer.WriteByte((byte) fields);
        for (var i = 0; i < fields; i++) {
            writer.WriteUShort((ushort) _outFields[i].Index);
            writer.WriteInt(_outFields[i].Value);
        }

        writer.WriteByte((byte) items);
        for (var i = 0; i < items; i++) {
            writer.WriteString(_outItems[i].Scene);
            writer.WriteString(_outItems[i].Id);
        }

        _session.End();
        Log.Info($"Compartir objetos: enviado lo ganado ({Describe(_outFields)}; {items} objetos de sala)");
        _outFields.Clear();
        _outItems.Clear();
    }

    private static string Describe(List<(int Index, int Value)> fields) =>
        string.Join(", ", fields.Select(f => $"{Entries[f.Index].Name}+{f.Value}"));

    // =====================================================================================================
    // Lo de los demás
    // =====================================================================================================

    private void OnGained(SessionPlayer from, PacketReader reader) {
        if (_session == null || from == null || from.IsLocal) {
            return;
        }

        if (reader.ReadByte() != FormatVersion) {
            Log.Warn("Compartir objetos: mensaje con otro formato, se ignora");
            return;
        }

        var fields = new List<(int Index, int Value)>();
        var count = reader.ReadByte();
        for (var i = 0; i < count; i++) {
            var index = reader.ReadUShort();
            var value = reader.ReadInt();
            if (i < MaxEntries && index < Entries.Length && Valid(Entries[index], value)) {
                fields.Add((index, value));
            }
        }

        var items = new List<(string Scene, string Id)>();
        count = reader.ReadByte();
        for (var i = 0; i < count; i++) {
            var scene = reader.ReadString(128);
            var id = reader.ReadString(256);
            if (i < MaxEntries && !string.IsNullOrEmpty(scene) && IsItem(id)) {
                items.Add((scene, id));
            }
        }

        if (!Enabled) {
            // Puede llegar justo después de que el host lo apague
            return;
        }

        // ¿Compraron los dos lo mismo a la vez? (SharedItems.Shop.cs)
        CheckSamePurchase(from, fields);
        _pending.Add((from.Name, fields, items));
        if (Knight.Instance != null && PlayerData.instance != null && _hasSnapshot) {
            ApplyPending(PlayerData.instance);
        }
    }

    /// <summary>
    /// El nivel más alto que tiene el juego para cada dato de <see cref="LevelNames"/>. Con más, su interfaz se queda a
    /// medias: con 5 mejoras del aguijón el inventario no enciende el cursor (ver <c>NailsmithDeparture</c>).
    /// </summary>
    private static readonly Dictionary<string, int> LevelCaps = new() {
        ["fireballLevel"] = 2, ["quakeLevel"] = 2, ["screamLevel"] = 2, ["nailSmithUpgrades"] = 4, ["nailDamage"] = 21,
        ["royalCharmState"] = 4
    };

    /// <summary>Lo que llega de otro PC puede venir manipulado: solo valores posibles.</summary>
    private static bool Valid(Entry entry, int value) => entry.Kind switch {
        Kind.Flag => value == 1,
        Kind.Counter => value is > 0 and <= MaxCounterGain,
        Kind.Level => value > 0 && value <= (LevelCaps.TryGetValue(entry.Name, out var cap) ? cap : 100),
        _ => value is > 0 and <= 8
    };

    private void ApplyPending(PlayerData pd) {
        if (!Enabled) {
            _pending.Clear();
            return;
        }

        var hero = Knight.Instance;
        for (var i = 0; i < Entries.Length; i++) {
            _before[i] = Read(Entries[i], pd);
        }

        foreach (var (from, fields, items) in _pending) {
            var gained = 0;
            _applying = true;
            try {
                _newFlags.Clear();
                var addsAmount = false;
                foreach (var (index, value) in fields) {
                    if (Apply(pd, hero, Entries[index], value)) {
                        gained++;
                        addsAmount |= Entries[index].Kind == Kind.Counter;
                        if (Entries[index].Kind == Kind.Flag) {
                            _newFlags.Add(Entries[index].Name);
                        }
                    }
                }

                if (addsAmount && _newFlags.Count > 0) {
                    RemoveCountedItems(hero);
                }

                foreach (var (scene, id) in items) {
                    MarkCollected(scene, id);
                }
            } catch (Exception e) {
                Log.Error($"Compartir objetos: no se pudo aplicar lo recibido de {from}: {e.Message}");
            } finally {
                _applying = false;
            }

            if (gained > 0) {
                Log.Info($"Compartir objetos: {from} recogió algo ({Describe(fields)})");
                if (Features.HostSettings.Current.ShowNotices) {
                    Notice.Show(Lang.F("{0} recogió algo y también es tuyo", "{0} picked something up and it's yours too", from), 4f);
                }
            }
        }

        _pending.Clear();
        // Lo aplicado no se vuelve a enviar como propio. Solo se corre lo que cambió al aplicar: lo que este jugador
        // recogió en este medio segundo (aún sin comparar) se sigue enviando
        if (_hasSnapshot) {
            for (var i = 0; i < Entries.Length; i++) {
                _after[i] = Read(Entries[i], pd);
                _seen[i] += _after[i] - _before[i];
            }
        }
    }

    /// <summary>Suma un dato recibido. True si cambió algo.</summary>
    private static bool Apply(PlayerData pd, HeroController hero, Entry entry, int value) {
        switch (entry.Kind) {
            case Kind.Flag: {
                if (entry.Get(pd) != 0) {
                    return false;
                }

                entry.Set(pd, 1);
                if (entry.Name.StartsWith("gotCharm_", StringComparison.Ordinal)) {
                    // Amuleto nuevo: con su aviso de «nuevo» en el inventario y la cuenta de amuletos al día
                    var newCharm = typeof(PlayerData).GetField("newCharm_" + entry.Name.Substring("gotCharm_".Length));
                    newCharm?.SetValue(pd, true);
                    pd.hasCharm = true;
                    pd.CountCharms();
                }

                return true;
            }
            case Kind.Counter:
                entry.Set(pd, entry.Get(pd) + value);
                return true;
            case Kind.Level:
                if (entry.Get(pd) >= value) {
                    return false;
                }

                entry.Set(pd, value);
                if (entry.Name is "nailDamage" or "nailSmithUpgrades") {
                    PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");
                }

                return true;
            case Kind.MaskShards: {
                var changed = false;
                pd.heartPieces += value;
                while (pd.heartPieces >= 4 && pd.maxHealthBase < pd.maxHealthCap) {
                    pd.heartPieces -= 4;
                    if (hero != null) {
                        hero.AddToMaxHealth(1);
                    } else {
                        pd.AddToMaxHealth(1);
                    }

                    changed = true;
                }

                if (pd.maxHealthBase >= pd.maxHealthCap) {
                    pd.heartPieces = 0;
                }

                if (changed) {
                    PlayMakerFSM.BroadcastEvent("MAX HP UP");
                }

                return true;
            }
            case Kind.VesselShards: {
                var changed = false;
                pd.vesselFragments += value;
                while (pd.vesselFragments >= 3 && pd.MPReserveMax < pd.MPReserveCap) {
                    pd.vesselFragments -= 3;
                    if (hero != null) {
                        hero.AddToMaxMPReserve(33);
                    } else {
                        pd.AddToMaxMPReserve(33);
                    }

                    changed = true;
                }

                if (pd.MPReserveMax >= pd.MPReserveCap) {
                    pd.vesselFragments = 0;
                }

                if (changed) {
                    PlayMakerFSM.BroadcastEvent("NEW SOUL ORB");
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>El objeto de sala que recogió otro queda recogido para este personaje; si está en la sala, desaparece.</summary>
    private void MarkCollected(string scene, string id) {
        _sentItems.Add(Key(scene, id));
        SceneData.instance?.SaveMyState(new PersistentBoolData {
            sceneName = scene, id = id, activated = true, semiPersistent = false
        });
        var hero = Knight.Instance;
        for (var i = _roomItems.Count - 1; i >= 0; i--) {
            var item = _roomItems[i];
            if (item == null) {
                continue;
            }

            if (item.persistentBoolData.id != id || item.persistentBoolData.sceneName != scene) {
                continue;
            }

            _roomItems.RemoveAt(i);
            // Si este jugador lo está recogiendo justo ahora, se deja: quitarlo a mitad lo dejaría sin control
            if (hero != null && hero.controlReqlinquished) {
                Log.Info($"Compartir objetos: {id} lo recogió otro mientras este jugador también lo recogía");
                continue;
            }

            item.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Quita de la sala el brillante que ya cobró otro cuando el juego lo recuerda con un dato de la partida y no como
    /// objeto de la sala: la llave que suelta el Acechador Pálido y las muescas que dan una cantidad. Se quedaba en el suelo
    /// y, al cogerlo también este jugador, los dos recibían dos. Los que solo son un sí/no se dejan: cogerlos otra vez no
    /// suma nada, y algunos ponen en marcha algo de la sala.
    /// </summary>
    private void RemoveCountedItems(HeroController hero) {
        for (var i = PlayMakerFSM.FsmList.Count - 1; i >= 0; i--) {
            var fsm = PlayMakerFSM.FsmList[i];
            if (fsm == null || fsm.FsmName != "Shiny Control") {
                continue;
            }

            var flag = fsm.FsmVariables.FindFsmString("PD Bool Name")?.Value;
            if (string.IsNullOrEmpty(flag) || !_newFlags.Contains(flag)) {
                continue;
            }

            // Si este jugador lo está recogiendo justo ahora, se deja: quitarlo a mitad lo dejaría sin control
            if (hero != null && hero.controlReqlinquished && fsm.ActiveStateName != "Idle") {
                Log.Info($"Compartir objetos: {fsm.name} lo recogió otro mientras este jugador también lo recogía");
                continue;
            }

            Log.Info($"Compartir objetos: {fsm.name} ({flag}) ya lo recogió otro, se quita de la sala");
            fsm.gameObject.SetActive(false);
        }
    }

    // =====================================================================================================
    // Lectura
    // =====================================================================================================

    private static int Read(Entry entry, PlayerData pd) => entry.Kind switch {
        Kind.MaskShards => pd.maxHealthBase * 4 + pd.heartPieces,
        Kind.VesselShards => pd.MPReserveMax / 33 * 3 + pd.vesselFragments,
        _ => entry.Get(pd)
    };

    /// <summary>Resumen en texto de su estado.</summary>
    public string Describe() =>
        $"activo={Enabled} punto={_hasSnapshot} salaPorRecoger={_roomItems.Count} pendientes={_pending.Count} enviados={_sentItems.Count}";
}
