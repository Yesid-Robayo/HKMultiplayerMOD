using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Progreso compartido en directo dentro de un mundo coop:
/// <list type="bullet">
/// <item>Campos de la partida (habilidades, objetos, jefes, puertas, diarios...): cada 0,2 s se comparan con una copia
/// mediante lectores compilados (sin reflexión ni memoria por lectura) y lo que cambió se envía.</item>
/// <item>Listas de salas (visitadas, mapeadas, larvas rescatadas...): se envían las entradas nuevas.</item>
/// <item>Objetos de las salas (paredes, palancas, piedras de geo): se envían cuando el juego los guarda. Nunca
/// retroceden: un objeto activado sigue activado, un contador solo sube y una piedra de geo solo baja. Los que el juego
/// reinicia al descansar (semipersistentes) no se comparten.</item>
/// </list>
/// Los cambios van al host, que los aplica y los reenvía a los demás. El personaje y su inventario
/// (<see cref="CharacterData"/>) y los objetos que recoge cada uno quedan fuera.
/// </summary>
internal sealed partial class SharedProgress {
    /// <summary>Un cambio del mundo (jugador → host → los demás).</summary>
    public const MessageType WorldChange = (MessageType) 41;

    private const float DiffInterval = 0.2f;

    private enum Kind : byte {
        Bool = 1,
        Int = 2,
        ListAdd = 3,
        SceneBool = 4,
        SceneInt = 5,
        GeoRock = 6,

        /// <summary>Suma a un contador (ver <see cref="AdditiveInts"/>).</summary>
        IntAdd = 7
    }

    /// <summary>
    /// Contadores que se envían como suma y no como valor: los cambia solo el PC donde pasa (una larva liberada no toca los
    /// datos en los demás) y, como valor, si los dos sumaban a la vez se perdía una suma (las recompensas del Padre de las
    /// Larvas). No los del diario (`kills*`, `journalEntriesCompleted`): los cambian los dos PCs con la misma muerte y,
    /// como valor, coinciden; sumados contarían doble.
    /// </summary>
    private static readonly HashSet<string> AdditiveInts = new() { "grubsCollected" };

    private struct Change {
        public Kind Kind;
        public ushort Index;
        public int Value;
        public string Scene;
        public string Id;

        /// <summary>
        /// Quién lo cambió. El host lo pone al reenviarlo: con 3 o más jugadores, quien lo recibe no puede suponer que fue
        /// el compañero de su sala (<see cref="QuestNpcSync"/>).
        /// </summary>
        public ushort Origin;
    }

    /// <summary>Campos de la partida que no se comparten aunque no sean del personaje (datos de la sesión).</summary>
    private static readonly HashSet<string> Excluded = new() {
        "version", "profileID", "awardAllAchievements", "playTime", "completionPercent", "completionPercentage",
        "showGeoUI", "showHealthUI", "lastJournalItem", "infiniteAirJump", "invinciTest", "environmentTypeDefault",
        "isFirstGame", "playerStory",
        // Del momento de cada jugador: viajando en ciervo o tranvía, ante el aviso del mapa, llegando en un ascensor grande
        // (`Lift Move` lo pone justo antes de cambiar de sala: compartido, el otro PC que cargara esa sala en ese momento
        // hacía la llegada y sujetaba a su caballero a la cabina)
        "travelling", "atMapPrompt", "liftArrival",
        // Preferencias de interfaz y avisos de tutorial de cada uno: lo que elegía o veía uno cambiaba al otro
        "mapKeyPref", "promptFocus", "seenJournalMsg", "seenHunterMsg", "bossDoorEntranceTextSeen", "firstGeo"
    };

    private static readonly FieldInfo[] BoolFields;
    private static readonly Func<PlayerData, bool>[] BoolGetters;
    private static readonly Action<PlayerData, bool>[] BoolSetters;
    private static readonly FieldInfo[] IntFields;
    private static readonly Func<PlayerData, int>[] IntGetters;
    private static readonly Action<PlayerData, int>[] IntSetters;
    private static readonly FieldInfo[] ListFields;

    /// <summary>Qué listas son las del mapa (<see cref="CharacterData.MapLists"/>): se comparten solo con el mapa compartido.</summary>
    private static readonly bool[] MapListFlags;

    private static bool IsMapList(int index) => index < MapListFlags.Length && MapListFlags[index];

    /// <summary>Si el mapa se compartía en la última comparación (para notar cuando el host lo vuelve a compartir).</summary>
    private bool _mapShared = true;

    private GameSession _session;
    private readonly MessageHandler _onChange;
    private bool _active;
    private PlayerData _snapshotOwner;
    private bool[] _bools = Array.Empty<bool>();
    private int[] _ints = Array.Empty<int>();
    private int[] _listCounts = Array.Empty<int>();
    private float _nextDiff;
    private bool _applying;

    // Lo que ya se sabe de los objetos de las salas (para enviar solo lo nuevo)
    private readonly HashSet<string> _knownActivated = new();
    private readonly Dictionary<string, int> _knownInts = new();
    private readonly Dictionary<string, int> _knownRocks = new();

    /// <summary>Cambios que llegaron mientras aún se cargaba el mundo (se aplican al entrar).</summary>
    private readonly List<Change> _pending = new();

    private static SharedProgress _hooked;

    /// <summary>
    /// Se puso un dato del mundo (sí/no o número) con lo que llegó de otro PC, ya en la partida, con el valor que tenía
    /// antes (los sí/no, 0 o 1) y si es un sí/no: los personajes de misión de la sala que lo miran vuelven a comprobarlo
    /// (<see cref="QuestNpcSync"/>).
    /// </summary>
    public Action<string, int, bool, ushort> RemoteFieldChanged;

    static SharedProgress() {
        MessageRoutes.Register(WorldChange, Route.Server, reliable: true);
        RegisterCheckRoutes();
        var fields = typeof(PlayerData).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => !Excluded.Contains(f.Name) && !CharacterData.IsCharacterField(f.Name))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToArray();
        BoolFields = fields.Where(f => f.FieldType == typeof(bool)).ToArray();
        IntFields = fields.Where(f => f.FieldType == typeof(int)).ToArray();
        ListFields = fields.Where(f => f.FieldType == typeof(List<string>)).ToArray();
        MapListFlags = ListFields.Select(f => Array.IndexOf(CharacterData.MapLists, f.Name) >= 0).ToArray();
        BoolGetters = BoolFields.Select(Getter<bool>).ToArray();
        BoolSetters = BoolFields.Select(Setter<bool>).ToArray();
        IntGetters = IntFields.Select(Getter<int>).ToArray();
        IntSetters = IntFields.Select(Setter<int>).ToArray();
        foreach (var field in BoolFields) {
            Kinds[field.Name] = FieldKind.Bool;
        }

        foreach (var field in IntFields) {
            Kinds[field.Name] = FieldKind.Int;
        }

        foreach (var field in ListFields) {
            Kinds[field.Name] = FieldKind.List;
        }
    }

    /// <summary>Clase de cada campo compartido de la partida (solo se lee tras crearse: se puede usar desde otro hilo).</summary>
    private static readonly Dictionary<string, FieldKind> Kinds = new(StringComparer.Ordinal);

    /// <summary>
    /// Las reglas de lo que se junta al fundir dos ramas de un mundo (<see cref="WorldMerge"/>): los mismos campos y
    /// exclusiones que se comparten en directo. Llamar en el hilo del juego (crea la clase la primera vez).
    /// </summary>
    public static MergeRules MergeRulesFor(bool sharedMap) => new() {
        Kind = name => Kinds.TryGetValue(name, out var kind) ? kind : FieldKind.None,
        IsMapList = name => Array.IndexOf(CharacterData.MapLists, name) >= 0,
        IsIndividualItem = CharacterData.IsIndividualItem,
        SharedMap = sharedMap
    };

    public SharedProgress() {
        _onChange = OnChange;
    }

    private static Func<PlayerData, T> Getter<T>(FieldInfo field) {
        var target = Expression.Parameter(typeof(PlayerData));
        return Expression.Lambda<Func<PlayerData, T>>(Expression.Field(target, field), target).Compile();
    }

    private static Action<PlayerData, T> Setter<T>(FieldInfo field) {
        var target = Expression.Parameter(typeof(PlayerData));
        var value = Expression.Parameter(typeof(T));
        return Expression.Lambda<Action<PlayerData, T>>(Expression.Assign(Expression.Field(target, field), value),
            target, value).Compile();
    }

    /// <summary>Número de campos compartidos (para el registro).</summary>
    public static string Describe() =>
        $"{BoolFields.Length} sí/no, {IntFields.Length} números y {ListFields.Length} listas compartidos";

    public void Attach(GameSession session) {
        _session = session;
        session.On(WorldChange, _onChange);
        AttachCheck(session);
        _active = false;
        _snapshotOwner = null;
        _pending.Clear();
        _hooked = this;
        InstallHooks();
    }

    public void Detach() {
        _session?.On(WorldChange, null);
        DetachCheck();
        _session = null;
        _active = false;
        _snapshotOwner = null;
        _pending.Clear();
        if (_hooked == this) {
            _hooked = null;
        }
    }

    // =====================================================================================================
    // Detección
    // =====================================================================================================

    /// <summary>
    /// Lo que cambió desde la última comparación no se envía: lo cambia cada PC por su lado (los objetos de
    /// <see cref="ItemChangerSync"/>).
    /// </summary>
    public static void Rebase() {
        var progress = _hooked;
        var playerData = PlayerData.instance;
        if (progress == null || !progress._active || playerData == null || playerData != progress._snapshotOwner) {
            return;
        }

        for (var i = 0; i < BoolGetters.Length; i++) {
            progress._bools[i] = BoolGetters[i](playerData);
        }

        for (var i = 0; i < IntGetters.Length; i++) {
            progress._ints[i] = IntGetters[i](playerData);
        }
    }

    /// <summary>
    /// Hace algo que da un objeto a este personaje sin tocar los datos del mundo, que ya lo tienen contado (una larva, una
    /// estación): lo que cambie de ellos vuelve a como estaba.
    /// </summary>
    public static void KeepWorldFields(Action action) {
        var playerData = PlayerData.instance;
        var bools = Array.ConvertAll(BoolGetters, g => g(playerData));
        var ints = Array.ConvertAll(IntGetters, g => g(playerData));
        try {
            action();
        } finally {
            for (var i = 0; i < bools.Length; i++) {
                if (BoolGetters[i](playerData) != bools[i]) {
                    BoolSetters[i](playerData, bools[i]);
                }
            }

            for (var i = 0; i < ints.Length; i++) {
                if (IntGetters[i](playerData) != ints[i]) {
                    IntSetters[i](playerData, ints[i]);
                }
            }
        }
    }

    /// <summary>
    /// Compara ya, sin esperar a los 0,2 s (antes de guardar): al salir al menú el juego llama a `TimePasses`, que cambia
    /// datos del mundo que solo este PC puede calcular (el Rey Larva gordo, la flor de la tumba, el cadáver del
    /// Forjaguijones), y la siguiente comparación ya no llegaba.
    /// </summary>
    public static void FlushNow() {
        var progress = _hooked;
        var playerData = PlayerData.instance;
        if (progress != null && progress._active && playerData != null && playerData == progress._snapshotOwner) {
            progress.Diff(playerData);
        }
    }

    public void Update() {
        _active = IsActive();
        if (!_active) {
            return;
        }

        var playerData = PlayerData.instance;
        if (playerData != _snapshotOwner) {
            // Partida recién cargada: lo pendiente se aplica y lo actual pasa a ser la referencia (no se envía)
            _snapshotOwner = playerData;
            foreach (var change in _pending) {
                Apply(change);
            }

            _pending.Clear();
            TakeSnapshot(playerData);
            Log.Info($"Progreso compartido activo ({Describe()})");
            return;
        }

        UpdateCheck(playerData);
        if (Time.unscaledTime < _nextDiff) {
            return;
        }

        _nextDiff = Time.unscaledTime + DiffInterval;
        Diff(playerData);
    }

    /// <summary>La partida que se compara se va a vaciar (ver <see cref="InstallHooks"/>).</summary>
    private void OnReset(PlayerData playerData) {
        if (playerData == null || playerData != _snapshotOwner) {
            return;
        }

        if (_active) {
            Diff(playerData);
        }

        _snapshotOwner = null;
        _active = false;
        Log.Info("La partida se vació (vuelta al menú o mundo nuevo): no se envía al mundo");
    }

    private bool IsActive() {
        var session = _session;
        // Volviendo al menú: la partida se vacía en cualquier momento
        if (session == null || CoopSaves.ActiveWorld == null || Util.Compat.IsQuitting ||
            Knight.Instance == null || PlayerData.instance == null) {
            return false;
        }

        return session.IsHost ? CoopSaves.IsHostWorld : session.IsActive && !CoopSaves.IsHostWorld;
    }

    private void TakeSnapshot(PlayerData playerData) {
        if (_bools.Length != BoolGetters.Length) {
            _bools = new bool[BoolGetters.Length];
            _ints = new int[IntGetters.Length];
            _listCounts = new int[ListFields.Length];
        }

        for (var i = 0; i < BoolGetters.Length; i++) {
            _bools[i] = BoolGetters[i](playerData);
        }

        for (var i = 0; i < IntGetters.Length; i++) {
            _ints[i] = IntGetters[i](playerData);
        }

        for (var i = 0; i < ListFields.Length; i++) {
            _listCounts[i] = (ListFields[i].GetValue(playerData) as List<string>)?.Count ?? 0;
        }

        _mapShared = Features.HostSettings.Current.SharedMap;

        _knownActivated.Clear();
        _knownInts.Clear();
        _knownRocks.Clear();
        var scenes = SceneData.instance;
        foreach (var item in scenes.persistentBoolItems) {
            if (item.activated) {
                _knownActivated.Add(Key(item.sceneName, item.id));
            }
        }

        foreach (var item in scenes.persistentIntItems) {
            _knownInts[Key(item.sceneName, item.id)] = item.value;
        }

        foreach (var rock in scenes.geoRocks) {
            _knownRocks[Key(rock.sceneName, rock.id)] = rock.hitsLeft;
        }
    }

    private void Diff(PlayerData playerData) {
        for (var i = 0; i < BoolGetters.Length; i++) {
            var value = BoolGetters[i](playerData);
            if (value != _bools[i]) {
                _bools[i] = value;
                Send(new Change { Kind = Kind.Bool, Index = (ushort) i, Value = value ? 1 : 0 });
            }
        }

        for (var i = 0; i < IntGetters.Length; i++) {
            var value = IntGetters[i](playerData);
            if (value != _ints[i]) {
                var delta = value - _ints[i];
                _ints[i] = value;
                Send(AdditiveInts.Contains(IntFields[i].Name)
                    ? new Change { Kind = Kind.IntAdd, Index = (ushort) i, Value = delta }
                    : new Change { Kind = Kind.Int, Index = (ushort) i, Value = value });
            }
        }

        CheckMapSharing();
        for (var i = 0; i < ListFields.Length; i++) {
            if (ListFields[i].GetValue(playerData) is not List<string> list) {
                continue;
            }

            if (list.Count < _listCounts[i] || IsMapList(i) && !_mapShared) {
                // El mapa de cada uno no se envía
                _listCounts[i] = list.Count;
                continue;
            }

            for (var j = _listCounts[i]; j < list.Count; j++) {
                Send(new Change { Kind = Kind.ListAdd, Index = (ushort) i, Id = list[j] ?? string.Empty });
            }

            _listCounts[i] = list.Count;
        }
    }

    /// <summary>
    /// Si el host acaba de volver a compartir el mapa, cada PC envía todas sus salas del mapa (las cuentas a 0): quien las
    /// recibe añade las que le faltan y todos acaban con la unión de lo que exploró cada uno por su cuenta.
    /// </summary>
    private void CheckMapSharing() {
        var shared = Features.HostSettings.Current.SharedMap;
        if (shared && !_mapShared) {
            for (var i = 0; i < _listCounts.Length; i++) {
                if (IsMapList(i)) {
                    _listCounts[i] = 0;
                }
            }

            Log.Info("El mapa vuelve a ser compartido: se envían las salas de este jugador para juntar los mapas");
        }

        _mapShared = shared;
    }

    private static void InstallHooks() {
        if (_hookInstalled) {
            return;
        }

        _hookInstalled = true;
        // El juego vacía la partida en el mismo objeto al volver al menú (`QuitToMenu`) y al borrar una ranura; el mod, al
        // crear un mundo nuevo. Comparado con la copia de antes, todo lo del mundo había "cambiado" a su valor inicial y se
        // enviaba: el host lo aplicaba y lo guardaba (reporte de Discord del 10/12 y issue #33: al irse un invitado, la
        // tienda de Sly, la de Iselda, los ciervos... volvían a estar cerrados). Lo pendiente se envía antes y la copia se
        // olvida: la siguiente comparación toma lo vaciado como punto de partida y no envía nada.
        On.PlayerData.Reset += (orig, self) => {
            _hooked?.OnReset(self);
            orig(self);
        };
        On.SceneData.SaveMyState_PersistentBoolData += (orig, self, data) => {
            _hooked?.KeepActivated(data);
            orig(self, data);
            _hooked?.OnSceneBool(data);
        };
        On.SceneData.SaveMyState_PersistentIntData += (orig, self, data) => {
            orig(self, data);
            _hooked?.OnSceneInt(data);
        };
        On.SceneData.SaveMyState_GeoRockData += (orig, self, data) => {
            _hooked?.KeepRockHits(data);
            orig(self, data);
            _hooked?.OnGeoRock(data);
        };
    }

    /// <summary>
    /// El objeto se guarda tal como está en esta sala, que puede ser anterior a lo que hizo otro jugador (entró antes de
    /// que llegara): lo ya activado en el mundo no vuelve atrás.
    /// </summary>
    private void KeepActivated(PersistentBoolData data) {
        if (!_applying && _active && data != null && !data.activated && !data.semiPersistent &&
            !CharacterData.IsIndividualItem(data.id) && _knownActivated.Contains(Key(data.sceneName, data.id))) {
            data.activated = true;
        }
    }

    /// <summary>Igual con las piedras de geo: no recuperan golpes que ya recibieron en otro PC.</summary>
    private void KeepRockHits(GeoRockData data) {
        if (!_applying && _active && data != null && _knownRocks.TryGetValue(Key(data.sceneName, data.id), out var known) &&
            data.hitsLeft > known) {
            data.hitsLeft = known;
        }
    }

    private static bool _hookInstalled;

    private void OnSceneBool(PersistentBoolData data) {
        // Lo que recoge cada uno (objetos, fragmentos, cofres...) no se comparte
        if (_applying || !_active || data.semiPersistent || !data.activated || CharacterData.IsIndividualItem(data.id)) {
            return;
        }

        if (_knownActivated.Add(Key(data.sceneName, data.id))) {
            Send(new Change { Kind = Kind.SceneBool, Scene = data.sceneName, Id = data.id, Value = 1 });
        }
    }

    private void OnSceneInt(PersistentIntData data) {
        if (_applying || !_active || data.semiPersistent) {
            return;
        }

        var key = Key(data.sceneName, data.id);
        if (!_knownInts.TryGetValue(key, out var known) || Replaces(data.id, data.value, known)) {
            _knownInts[key] = data.value;
            Send(new Change { Kind = Kind.SceneInt, Scene = data.sceneName, Id = data.id, Value = data.value });
        }
    }

    /// <summary>
    /// Si un número guardado de la sala sustituye al conocido: gana el último cambio. Los únicos que se comparten son los
    /// ascensores de la Ciudad (`Ruins Lift`), cuyo número es el piso y sube y baja; antes ganaba siempre el mayor y no
    /// guardaban una bajada. Los tótems de alma son semipersistentes (se rellenan al descansar) y no se comparten.
    /// </summary>
    private static bool Replaces(string id, int value, int known) => value != known;

    private void OnGeoRock(GeoRockData data) {
        if (_applying || !_active) {
            return;
        }

        var key = Key(data.sceneName, data.id);
        if (!_knownRocks.TryGetValue(key, out var known) || data.hitsLeft < known) {
            _knownRocks[key] = data.hitsLeft;
            Send(new Change { Kind = Kind.GeoRock, Scene = data.sceneName, Id = data.id, Value = data.hitsLeft });
        }
    }

    /// <summary>
    /// Un objeto de sala que entró en la partida sin pasar por <c>SaveMyState</c> (al juntar dos ramas del mundo): se
    /// apunta y se envía a los demás como si lo acabara de guardar el juego.
    /// </summary>
    public static void NoteMerged(PersistentBoolData data) => _hooked?.OnSceneBool(data);

    public static void NoteMerged(PersistentIntData data) => _hooked?.OnSceneInt(data);

    public static void NoteMerged(GeoRockData data) => _hooked?.OnGeoRock(data);

    private static string Key(string scene, string id) => (scene ?? string.Empty) + "|" + id;

    // =====================================================================================================
    // Red
    // =====================================================================================================

    /// <summary>Un cambio local: al host (o, si somos el host, a todos).</summary>
    private void Send(in Change change) {
        // Sin conexión (el host acaba de cerrar y este PC guarda al salir) no hay a quién enviarlo (issue #8)
        if (_session == null || !_session.CanSend) {
            return;
        }

        var local = change;
        local.Origin = _session.LocalId;
        if (_session.IsHost) {
            Broadcast(local, null);
            return;
        }

        var writer = _session.Begin(WorldChange);
        Write(writer, local);
        _session.End();
    }

    /// <summary>El host envía un cambio a todos los jugadores remotos menos al que lo originó.</summary>
    private void Broadcast(in Change change, SessionPlayer except) {
        foreach (var player in _session.Players) {
            if (player.IsLocal || player == except) {
                continue;
            }

            var writer = _session.BeginTo(player, WorldChange);
            Write(writer, change);
            _session.EndTo();
        }
    }

    private static void Write(PacketWriter writer, in Change change) {
        writer.WriteUShort(change.Origin);
        writer.WriteByte((byte) change.Kind);
        switch (change.Kind) {
            case Kind.Bool:
            case Kind.Int:
            case Kind.IntAdd:
                writer.WriteUShort(change.Index);
                writer.WriteInt(change.Value);
                break;
            case Kind.ListAdd:
                writer.WriteUShort(change.Index);
                writer.WriteString(change.Id);
                break;
            default:
                writer.WriteString(change.Scene ?? string.Empty);
                writer.WriteString(change.Id ?? string.Empty);
                writer.WriteInt(change.Value);
                break;
        }
    }

    private static bool TryRead(PacketReader reader, out Change change) {
        var origin = reader.ReadUShort();
        change = new Change { Origin = origin, Kind = (Kind) reader.ReadByte() };
        switch (change.Kind) {
            case Kind.Bool:
            case Kind.Int:
            case Kind.IntAdd:
                change.Index = reader.ReadUShort();
                change.Value = reader.ReadInt();
                return change.Kind == Kind.Bool ? change.Index < BoolFields.Length : change.Index < IntFields.Length;
            case Kind.ListAdd:
                change.Index = reader.ReadUShort();
                change.Id = reader.ReadString(256);
                return change.Index < ListFields.Length;
            case Kind.SceneBool:
            case Kind.SceneInt:
            case Kind.GeoRock:
                change.Scene = reader.ReadString(128);
                change.Id = reader.ReadString(256);
                change.Value = reader.ReadInt();
                return true;
            default:
                return false;
        }
    }

    private void OnChange(SessionPlayer from, PacketReader reader) {
        if (!TryRead(reader, out var change)) {
            Log.Warn($"Cambio del mundo no válido de {from.Name}");
            return;
        }

        if (_session.IsHost) {
            // Solo se acepta si el host está en su mundo; luego se reenvía a los demás. Quién lo cambió lo pone el host
            // (no lo que diga el mensaje)
            if (!CoopSaves.IsHostWorld || CoopSaves.ActiveWorld == null) {
                return;
            }

            change.Origin = from.Id;
            if (change.Kind == Kind.ListAdd && IsMapList(change.Index) && !Features.HostSettings.Current.SharedMap) {
                // Llegó justo al dejar de compartir el mapa: ni se reenvía ni se aplica
                return;
            }

            Broadcast(change, from);
        }

        if (_active && PlayerData.instance == _snapshotOwner) {
            Apply(change);
        } else {
            _pending.Add(change);
        }
    }

    /// <summary>Aplica un cambio recibido y lo apunta como ya conocido (para no reenviarlo).</summary>
    private void Apply(in Change change) {
        var playerData = PlayerData.instance;
        _applying = true;
        try {
            switch (change.Kind) {
                case Kind.Bool:
                    var flag = change.Value != 0;
                    var wasSet = BoolGetters[change.Index](playerData);
                    BoolSetters[change.Index](playerData, flag);
                    if (_bools.Length > change.Index) {
                        _bools[change.Index] = flag;
                    }

                    if (wasSet != flag) {
                        RemoteFieldChanged?.Invoke(BoolFields[change.Index].Name, wasSet ? 1 : 0, true, change.Origin);
                    }

                    break;
                case Kind.Int:
                    var previous = IntGetters[change.Index](playerData);
                    IntSetters[change.Index](playerData, change.Value);
                    if (_ints.Length > change.Index) {
                        _ints[change.Index] = change.Value;
                    }

                    if (previous != change.Value) {
                        RemoteFieldChanged?.Invoke(IntFields[change.Index].Name, previous, false, change.Origin);
                    }

                    break;
                case Kind.IntAdd: {
                    var before = IntGetters[change.Index](playerData);
                    var after = before + change.Value;
                    IntSetters[change.Index](playerData, after);
                    // Lo local que aún no se comparó sigue pendiente: se apunta solo la suma recibida
                    if (_ints.Length > change.Index) {
                        _ints[change.Index] += change.Value;
                    }

                    RemoteFieldChanged?.Invoke(IntFields[change.Index].Name, before, false, change.Origin);
                    break;
                }
                case Kind.ListAdd:
                    if (IsMapList(change.Index) && !Features.HostSettings.Current.SharedMap) {
                        // Mapa de cada uno: lo que explora el otro no sale en el de este jugador
                        break;
                    }

                    if (ListFields[change.Index].GetValue(playerData) is List<string> list && !list.Contains(change.Id)) {
                        var before = list.Count;
                        list.Add(change.Id);
                        // Solo si no había nada local sin enviar: si este PC añadió algo hace menos de 0,2 s (aún sin comparar),
                        // la cuenta se queda y la comparación lo envía (quien lo recibe quita los repetidos). Antes la cuenta
                        // saltaba al final y eso local no se enviaba nunca
                        if (_listCounts.Length > change.Index && _listCounts[change.Index] == before) {
                            _listCounts[change.Index] = list.Count;
                        }
                    }

                    break;
                case Kind.SceneBool:
                    if (CharacterData.IsIndividualItem(change.Id)) {
                        break;
                    }

                    _knownActivated.Add(Key(change.Scene, change.Id));
                    SceneData.instance.SaveMyState(new PersistentBoolData {
                        sceneName = change.Scene, id = change.Id, activated = true, semiPersistent = false
                    });
                    break;
                case Kind.SceneInt: {
                    var key = Key(change.Scene, change.Id);
                    if (!_knownInts.TryGetValue(key, out var known) || Replaces(change.Id, change.Value, known)) {
                        _knownInts[key] = change.Value;
                        SceneData.instance.SaveMyState(new PersistentIntData {
                            sceneName = change.Scene, id = change.Id, value = change.Value, semiPersistent = false
                        });
                    }

                    break;
                }
                case Kind.GeoRock: {
                    var key = Key(change.Scene, change.Id);
                    if (!_knownRocks.TryGetValue(key, out var known) || change.Value < known) {
                        _knownRocks[key] = change.Value;
                        SceneData.instance.SaveMyState(new GeoRockData {
                            sceneName = change.Scene, id = change.Id, hitsLeft = change.Value
                        });
                    }

                    break;
                }
            }
        } finally {
            _applying = false;
        }
    }

    /// <summary>Nombre de un campo compartido (diagnóstico y registro).</summary>
    public static int IndexOfBool(string name) => Array.FindIndex(BoolFields, f => f.Name == name);
}
