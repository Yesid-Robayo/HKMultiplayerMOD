using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Un mundo de Randomizer (o de cualquier mod hecho con ItemChanger) entre todos: lo que encuentra uno en un sitio lo
/// reciben todos, y el sitio queda vacío para todos. Siempre, sin ajuste: con la lógica de Randomizer un objeto que solo
/// tuviera uno dejaría a los demás sin poder avanzar.
/// <para>
/// Cada personaje lleva apuntado lo que ya recibió (<see cref="ReceivedItems"/>). Al entrar se le da lo que el mundo dice
/// que está recogido y él no tiene: lo que encontraron los demás sin él, o todo si es nuevo.
/// </para>
/// <para>ItemChanger se usa por reflexión: el mod funciona igual sin él.</para>
/// </summary>
internal sealed class ItemChangerSync {
    /// <summary>Lo encontrado por un jugador (jugador → todos).</summary>
    public const MessageType Found = (MessageType) 153;

    private const byte FormatVersion = 1;
    private const int MaxPerMessage = 16;
    private const int MaxMessageBytes = NetConstants.MaxMessageSize - 100;
    private const int MaxQueue = 20000;

    /// <summary>Tiempo por fotograma para dar lo pendiente al entrar.</summary>
    private const double BudgetMs = 2.0;

    /// <summary>Lo que se ve de un sitio y se comparte; «ya dio algo» lo pone cada PC al recibir el objeto.</summary>
    private const int ObtainedFlag = 1;

    private enum Kind : byte {
        Item,

        /// <summary>Un objeto cuyos datos del mundo (larvas, estaciones...) ya llegaron por otro lado.</summary>
        ItemWorldKnown,
        Visit,
        Transition
    }

    private struct Entry {
        public Kind Kind;
        public string Name;
        public int Value;
        public string Item;
        public string From;
        public ushort FromId;
    }

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static ItemChangerSync _active;
    private static bool _installed;
    private static bool _receiving;

    /// <summary>Lo recibido por el personaje de este PC («sitio|número»); null si nunca se apuntó.</summary>
    private static HashSet<string> _received;

    /// <summary>Lo que cambió desde que se pidieron los datos a ItemChanger (<see cref="ModWorldData.Changes"/>).</summary>
    private static readonly List<string> ChangeList = new();

    /// <summary>De ellos, los que venían con el mundo y falta contar a sus sitios y a Randomizer.</summary>
    private static readonly List<string> Unannounced = new();

    private static bool _isHost;
    private static bool _started;

    private GameSession _session;
    private readonly MessageHandler _onFound;
    private readonly List<Entry> _out = new();
    private readonly Queue<Entry> _in = new();
    private int _caughtUp;

    static ItemChangerSync() => MessageRoutes.Register(Found, Route.Everyone, reliable: true);

    public ItemChangerSync() => _onFound = OnFound;

    public void Attach(GameSession session) {
        _session = session;
        _active = this;
        _out.Clear();
        _in.Clear();
        session.On(Found, _onFound);
    }

    public void Detach() {
        _session?.On(Found, null);
        _session = null;
        _out.Clear();
        _in.Clear();
        if (_active == this) {
            _active = null;
        }
    }

    // =====================================================================================================
    // ItemChanger
    // =====================================================================================================

    private static Type _refType, _giveInfoType, _giveArgsType, _readOnlyArgsType, _trackerType, _infoType, _voidType;
    private static MethodInfo _give, _giveNow, _resolve, _setObtained, _everObtained, _afterGive, _previewName, _onObtained, _addVisit, _allObtained;
    private static PropertyInfo _settings;

    private static Type Find(string name) =>
        AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);

    /// <summary>Cuando todos los mods están cargados. Sin ItemChanger no hace nada.</summary>
    public static void InstallHooks() {
        if (_installed) {
            return;
        }

        _refType = Find("ItemChanger.Internal.Ref");
        if (_refType == null) {
            return;
        }

        _installed = true;
        try {
            var item = Find("ItemChanger.AbstractItem");
            var placement = Find("ItemChanger.AbstractPlacement");
            _giveInfoType = Find("ItemChanger.GiveInfo");
            _giveArgsType = Find("ItemChanger.GiveEventArgs");
            _readOnlyArgsType = Find("ItemChanger.ReadOnlyGiveEventArgs");
            _settings = _refType.GetProperty("Settings", Any) ?? throw new MissingMemberException("Ref.Settings");
            _give = Method(item, "Give");
            _giveNow = Method(item, "GiveImmediate");
            _resolve = Method(item, "ResolveItem");
            _setObtained = Method(item, "SetObtained");
            _everObtained = Method(item, "WasEverObtained");
            _afterGive = Method(item, "AfterGiveInvoke");
            _previewName = Method(item, "GetPreviewName");
            _onObtained = Method(placement, "OnObtainedItem");
            _addVisit = Method(placement, "AddVisitFlag");
            _allObtained = Method(placement, "AllObtained");
            _infoType = Find("ItemChanger.Components.ContainerInfoComponent");
            Listen(item, "BeforeGiveGlobal", nameof(OnBeforeGive));
            Listen(item, "AfterGiveGlobal", nameof(OnAfterGive));
            Listen(item, "ModifyItemGlobal", nameof(OnResolve));
            _voidType = Find("ItemChanger.Items.VoidItem") ?? throw new MissingMemberException("VoidItem");
            Listen(placement, "OnVisitStateChangedGlobal", nameof(OnVisit));
            _trackerType = Find("RandomizerMod.IC.TrackerUpdate");
            if (_trackerType != null) {
                Listen(_trackerType, "OnTransitionVisited", nameof(OnTransition));
            }

            HookPay();
            Log.Info($"ItemChanger enlazado{(_trackerType != null ? ", con Randomizer" : string.Empty)}: lo encontrado se comparte");
        } catch (Exception e) {
            _settings = null;
            Log.Error($"ItemChanger está pero no se pudo enlazar, lo encontrado no se compartirá: {e.GetBaseException().Message}");
        }
    }

    private static void HookPay() {
        try {
            _payHook = new MonoMod.RuntimeDetour.Hook(Method(Find("ItemChanger.Cost"), "Pay"), typeof(ItemChangerSync).GetMethod(nameof(OnPay), Any)!);
        } catch (Exception e) {
            Log.Error($"ItemChanger: no se pudo enlazar el cobro; dos jugadores pueden pagar lo mismo: {e.GetBaseException().Message}");
        }
    }

    private static MethodInfo Method(Type type, string name) => type.GetMethod(name, Any) ?? throw new MissingMethodException(type.Name, name);

    private static void Listen(Type type, string eventName, string handler) {
        var target = type.GetEvent(eventName, Any) ?? throw new MissingMemberException(type.Name, eventName);
        target.AddEventHandler(null, Delegate.CreateDelegate(target.EventHandlerType, typeof(ItemChangerSync).GetMethod(handler, Any)!));
    }

    private static object Get(object target, string name) => target?.GetType().GetProperty(name, Any)?.GetValue(target, null);

    /// <summary>Los sitios de la partida; null si no es una partida de ItemChanger.</summary>
    private static IDictionary Placements() {
        if (_settings?.GetValue(null, null) is not { } settings) {
            return null;
        }

        var value = settings.GetType().GetField("Placements", Any)?.GetValue(settings) ?? Get(settings, "Placements");
        return value is IDictionary { Count: > 0 } placements ? placements : null;
    }

    /// <summary>Si el mundo que se juega es de ItemChanger.</summary>
    /// <summary>Si en esta partida ItemChanger puede cambiar a dónde lleva una puerta (Randomizer con puertas sorteadas).</summary>
    public static bool MayMoveDoors => InWorld;

    private static bool InWorld => CoopSaves.ActiveWorld != null && Placements() != null;

    private static IList Items(object placement) => (IList) Get(placement, "Items");

    private static string NameOf(object item) => (string) item.GetType().GetField("name", Any)?.GetValue(item) ?? string.Empty;

    private static bool IsGeo(object item) => item.GetType().Name.IndexOf("Geo", StringComparison.Ordinal) >= 0;

    private static bool EverObtained(object item) => (bool) _everObtained.Invoke(item, null);

    private static string Key(string placement, int index) => placement + "|" + index;

    // =====================================================================================================
    // Lo que pasa en este PC
    // =====================================================================================================

    private static void OnBeforeGive(object args) {
        // Lo cambiado hasta aquí se envía aparte; lo que cambie el objeto lo cambia cada PC al recibirlo
        SharedProgress.FlushNow();
        SharedItems.FlushNow();
        // Una tienda abierta sigue ofreciendo lo que un compañero acaba de comprar: repetirlo no puede darlo otra vez
        _repeated = !_receiving && CoopSaves.ActiveWorld != null && Convert.ToInt32(Get(args, "OriginalState")) == ObtainedState;
    }

    /// <summary>ItemChanger decide qué da: nada si es algo que ya se tenía (ver <see cref="OnBeforeGive"/>).</summary>
    private static void OnResolve(object args) {
        if (_repeated) {
            args.GetType().GetProperty("Item", Any)!.SetValue(args, Activator.CreateInstance(_voidType), null);
        }
    }

    private static void OnAfterGive(object args) {
        SharedProgress.Rebase();
        SharedItems.Rebase();
        if (_repeated) {
            _repeated = false;
            Log.Info($"ItemChanger: {NameOf(Get(args, "Orig"))} ya se tenía, no se da otra vez");
            Notice.Show(Lang.T("Ya lo tenías: lo consiguió tu compañero. No se te cobró",
                "You already had it: your partner got it. You weren't charged"), 5f);
            return;
        }

        if (CoopSaves.ActiveWorld == null || Get(args, "Placement") is not { } placement || Get(args, "Orig") is not { } item) {
            return;
        }

        var name = (string) Get(placement, "Name");
        var index = Items(placement)?.IndexOf(item) ?? -1;
        // Los que se renuevan (tótems de alma, capullos) solo cuentan la primera vez
        if (index < 0 || Placements()?[name] != placement || Convert.ToInt32(Get(args, "OriginalState")) != 0) {
            return;
        }

        Note('I', index, name);
        if (_receiving) {
            return;
        }

        (_received ??= new HashSet<string>(StringComparer.Ordinal)).Add(Key(name, index));
        if (GeoCostOf(placement, item, index) is > 0 and var paid) {
            Bought[Key(name, index)] = (paid, UnityEngine.Time.unscaledTime);
        }

        _active?._out.Add(new Entry { Kind = Kind.Item, Name = name, Value = index, Item = NameOf(item) });
    }

    private static void OnVisit(object args) {
        if (CoopSaves.ActiveWorld == null || Get(args, "Placement") is not { } placement) {
            return;
        }

        var added = Convert.ToInt32(Get(args, "NewFlags")) & ~Convert.ToInt32(Get(args, "Orig")) & ~ObtainedFlag;
        if (added == 0) {
            return;
        }

        var name = (string) Get(placement, "Name");
        Note('V', added, name);
        if (!_receiving) {
            _active?._out.Add(new Entry { Kind = Kind.Visit, Name = name, Value = added });
        }
    }

    private static void OnTransition(string source, string target) {
        if (CoopSaves.ActiveWorld == null) {
            return;
        }

        Note('T', 0, source);
        if (!_receiving) {
            _active?._out.Add(new Entry { Kind = Kind.Transition, Name = source });
        }
    }

    // =====================================================================================================
    // Tiendas
    // =====================================================================================================

    /// <summary>El valor de <c>ObtainState.Obtained</c> (los que se renuevan pasan a otro).</summary>
    private const int ObtainedState = 1;

    /// <summary>Cuánto se espera lo del compañero para ver si compró lo mismo a la vez.</summary>
    private const float SamePurchaseSeconds = 15f;

    /// <summary>Se está dando otra vez algo que ya se tenía.</summary>
    private static bool _repeated;

    /// <summary>Compras propias recientes: lo pagado y cuándo.</summary>
    private static readonly Dictionary<string, (int Geo, float At)> Bought = new(StringComparer.Ordinal);

    private static MonoMod.RuntimeDetour.Hook _payHook;

    /// <summary>
    /// Con la pregunta «¿pagar?» abierta, un compañero puede pagar ese mismo sitio: al aceptar, ItemChanger cobraba sin mirar
    /// si ya estaba pagado, y el sitio ya no tenía nada que dar.
    /// </summary>
    private static void OnPay(Action<object> orig, object cost) {
        if (CoopSaves.ActiveWorld == null || !(bool) Get(cost, "Paid") || (bool) Get(cost, "Recurring")) {
            orig(cost);
            return;
        }

        Log.Info("ItemChanger: ya estaba pagado por un compañero, no se cobra");
        Notice.Show(Lang.T("Ya lo tenías: lo consiguió tu compañero. No se te cobró",
            "You already had it: your partner got it. You weren't charged"), 5f);
    }

    private static IEnumerable<object> CostsOf(object item) {
        for (var type = item.GetType(); type != null; type = type.BaseType) {
            if (type.GetField("tags", Any | BindingFlags.DeclaredOnly) is { } field) {
                return ((field.GetValue(item) as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
                    .Where(t => t.GetType().Name == "CostTag").Select(t => Get(t, "Cost")).Where(c => c != null);
            }
        }

        return Enumerable.Empty<object>();
    }

    /// <summary>El geo que costó un objeto. El precio del sitio entero (estaciones, peajes) se apunta al primero que da.</summary>
    private static int GeoCostOf(object placement, object item, int index) {
        var total = 0;
        var pending = new Stack<object>(CostsOf(item));
        if (index == 0 && Get(placement, "Cost") is { } shared) {
            pending.Push(shared);
        }

        while (pending.Count > 0) {
            var cost = pending.Pop();
            if (cost.GetType().Name == "GeoCost") {
                total += (int) (Convert.ToInt32(Get(cost, "amount")) * Convert.ToSingle(Get(cost, "DiscountRate")));
            } else if (cost is IEnumerable parts) {
                foreach (var part in parts) {
                    pending.Push(part);
                }
            }
        }

        return total;
    }

    /// <summary>Lo que ya pagó un compañero no se cobra aquí: ItemChanger se salta lo que está pagado.</summary>
    private static void MarkPaid(object placement, object item) {
        var costs = CostsOf(item).ToList();
        if ((bool) _allObtained.Invoke(placement, null) && Get(placement, "Cost") is { } shared) {
            costs.Add(shared);
        }

        foreach (var cost in costs) {
            if (!(bool) Get(cost, "Recurring")) {
                cost.GetType().GetProperty("Paid", Any)?.SetValue(cost, true, null);
            }
        }
    }

    /// <summary>Los dos compraron lo mismo a la vez: paga el de número más bajo y al otro se le devuelve. Los dos PC deciden igual.</summary>
    private void RefundSamePurchase(string key, Entry entry) {
        if (entry.Kind != Kind.Item || !Bought.TryGetValue(key, out var purchase)) {
            return;
        }

        // Con tres o más, la compra sigue apuntada: después puede llegar la de uno de número más bajo
        if (UnityEngine.Time.unscaledTime - purchase.At > SamePurchaseSeconds || _session.LocalId < entry.FromId) {
            return;
        }

        Bought.Remove(key);

        Knight.Instance.AddGeo(purchase.Geo);
        Notice.Show(Lang.F("{0} compró lo mismo a la vez: se te devolvieron {1} geo",
            "{0} bought the same at the same time: {1} geo refunded", entry.From, purchase.Geo), 5f);
    }

    // =====================================================================================================
    // Entrar
    // =====================================================================================================

    /// <summary>Se carga un mundo: lo que ya recibió el personaje con el que se entra.</summary>
    public static void OnWorldLoading(JArray items, bool isHost, JArray changes) {
        InstallHooks();
        ChangeList.Clear();
        Unannounced.Clear();
        if (changes != null) {
            ChangeList.AddRange(changes.Select(c => (string) c));
            Unannounced.AddRange(ChangeList);
        }

        _received = items == null ? null : new HashSet<string>(ModWorldData.CleanItems(items).Select(i => (string) i), StringComparer.Ordinal);
        _isHost = isHost;
        _started = false;
    }

    /// <summary>Lo recibido por el personaje de este PC, para guardarlo con él; null si no se apunta nada.</summary>
    public static JArray ReceivedItems() => _received == null ? null : new JArray(_received.Cast<object>().ToArray());

    private static void Note(char kind, int value, string name) => ChangeList.Add(kind + "|" + value + "|" + name);

    public static JArray Changes() => new(ChangeList.Cast<object>().ToArray());

    public static void ForgetChanges() => ChangeList.Clear();

    /// <summary>
    /// Los datos del mundo ya se dieron a ItemChanger: lo que se recogió después de pedírselos queda como recogido antes de
    /// que empiece la partida (los objetos del principio se dan al entrar en la sala).
    /// </summary>
    public static void MarkChanges() {
        if (Unannounced.Count == 0 || Placements() is not { } placements) {
            return;
        }

        foreach (var change in Unannounced) {
            if (ModWorldData.TryReadChange(change, out var kind, out var value, out var name) && kind == 'I' &&
                Lookup(placements, name, value) is { } item && !EverObtained(item)) {
                _setObtained.Invoke(item, null);
            }
        }
    }

    /// <summary>Ya con los sitios cargados: lo mismo para sus marcas y para el registro de Randomizer.</summary>
    private void AnnounceChanges(IDictionary placements) {
        foreach (var change in Unannounced) {
            if (!ModWorldData.TryReadChange(change, out var kind, out var value, out var name)) {
                continue;
            }

            if (kind == 'I' && Lookup(placements, name, value) is { } item) {
                MarkObtained(placements[name], item);
            } else if (kind != 'I') {
                Receive(placements, new Entry { Kind = kind == 'V' ? Kind.Visit : Kind.Transition, Name = name, Value = value });
            }
        }

        if (Unannounced.Count > 0) {
            // Al contarlos se volvieron a apuntar
            var unique = ChangeList.Distinct().ToList();
            ChangeList.Clear();
            ChangeList.AddRange(unique);
            Unannounced.Clear();
        }
    }

    private void Start(IDictionary placements) {
        _started = true;
        AnnounceChanges(placements);
        _caughtUp = 0;
        var known = _received;
        _received ??= new HashSet<string>(StringComparer.Ordinal);
        var pending = 0;
        var lost = 0;
        foreach (DictionaryEntry pair in placements) {
            var items = Items(pair.Value);
            for (var i = 0; i < items.Count; i++) {
                var key = Key((string) pair.Key, i);
                var obtained = EverObtained(items[i]);
                if (known == null && _isHost) {
                    // Un mundo hecho desde una partida normal: lo recogido lo recogió este personaje
                    if (obtained) {
                        _received.Add(key);
                    }
                } else if (obtained && !_received.Contains(key)) {
                    _in.Enqueue(new Entry { Kind = Kind.ItemWorldKnown, Name = (string) pair.Key, Value = i, Item = NameOf(items[i]) });
                    pending++;
                } else if (!obtained && _received.Contains(key)) {
                    // El personaje lo tiene y el mundo no lo sabe (el último guardado del anfitrión es anterior)
                    MarkObtained(pair.Value, items[i]);
                    _out.Add(new Entry { Kind = Kind.Item, Name = (string) pair.Key, Value = i, Item = NameOf(items[i]) });
                    lost++;
                }
            }
        }

        Log.Info($"Mundo de ItemChanger: {placements.Count} sitios, {_received.Count} objetos ya recibidos, {pending} por recibir" +
                 (lost > 0 ? $", {lost} que el mundo no tenía apuntados" : string.Empty));
    }

    /// <summary>Al juntar la rama de un invitado: lo que se encontró en ella y aquí no.</summary>
    public void Merge(List<string> items, List<string> transitions) {
        if (Placements() is not { } placements) {
            return;
        }

        var added = 0;
        foreach (var key in items) {
            var split = key.LastIndexOf('|');
            if (split <= 0 || !int.TryParse(key.Substring(split + 1), out var index) || Lookup(placements, key.Substring(0, split), index) is not { } item ||
                EverObtained(item)) {
                continue;
            }

            var entry = new Entry { Kind = Kind.ItemWorldKnown, Name = key.Substring(0, split), Value = index, Item = NameOf(item) };
            _in.Enqueue(entry);
            _out.Add(entry);
            added++;
        }

        foreach (var transition in transitions) {
            _in.Enqueue(new Entry { Kind = Kind.Transition, Name = transition });
        }

        Log.Info($"Objetos de ItemChanger juntados de la copia del invitado: {added}");
    }

    private static object Lookup(IDictionary placements, string name, int index) =>
        placements[name] is { } placement && Items(placement) is { } items && index >= 0 && index < items.Count ? items[index] : null;

    // =====================================================================================================
    // Cada fotograma
    // =====================================================================================================

    private static bool Ready() {
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        return gm != null && hero != null && !Compat.IsQuitting && gm.gameState == GlobalEnums.GameState.PLAYING &&
               hero.transitionState == GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION && !hero.cState.dead;
    }

    public void Update() {
        if (_settings == null || _session == null || _started && _in.Count == 0 && _out.Count == 0 || CoopSaves.ActiveWorld == null) {
            return;
        }

        if (!Ready()) {
            return;
        }

        if (Placements() is not { } placements) {
            _started = true;
            _in.Clear();
            _out.Clear();
            return;
        }

        if (!_started) {
            Start(placements);
        }

        if (_in.Count > 0) {
            var watch = Stopwatch.StartNew();
            while (_in.Count > 0 && watch.Elapsed.TotalMilliseconds < BudgetMs) {
                Receive(placements, _in.Dequeue());
            }

            if (_in.Count == 0 && _caughtUp > 0) {
                Notice.Show(Lang.F("Recibes {0} objetos que ya se habían encontrado en este mundo",
                    "You receive {0} items that had already been found in this world", _caughtUp), 6f);
                Log.Info($"Recibidos {_caughtUp} objetos que ya estaban encontrados");
                _caughtUp = 0;
            }
        }

        Flush();
    }

    private static void MarkObtained(object placement, object item) {
        _receiving = true;
        try {
            _setObtained.Invoke(item, null);
            _onObtained.Invoke(placement, new[] { item });
            _afterGive.Invoke(item, new[] {
                Activator.CreateInstance(_readOnlyArgsType, item, item, placement, NewInfo(), Enum.ToObject(_giveArgsType.GetProperty("OriginalState")!.PropertyType, 0))
            });
        } finally {
            _receiving = false;
        }
    }

    /// <summary>Cómo se da: el geo directo al contador y el aviso pequeño de la esquina, sin parar al jugador.</summary>
    private static object NewInfo() {
        var info = Activator.CreateInstance(_giveInfoType);
        void Set(string name, object value) {
            var property = _giveInfoType.GetProperty(name, Any)!;
            property.SetValue(info, property.PropertyType.IsEnum ? Enum.Parse(property.PropertyType, (string) value) : value, null);
        }

        Set("Container", "HKMultiplayer");
        Set("FlingType", "DirectDeposit");
        Set("MessageType", "Corner");
        return info;
    }

    private void Receive(IDictionary placements, Entry entry) {
        try {
            switch (entry.Kind) {
                case Kind.Visit:
                    if (placements[entry.Name] is { } visited) {
                        _receiving = true;
                        _addVisit.Invoke(visited, new[] { Enum.ToObject(_addVisit.GetParameters()[0].ParameterType, entry.Value & ~ObtainedFlag) });
                    }

                    return;
                case Kind.Transition:
                    _receiving = true;
                    ReceiveTransition(entry.Name);
                    return;
            }

            if (Lookup(placements, entry.Name, entry.Value) is not { } item || NameOf(item) != entry.Item) {
                Log.Warn($"ItemChanger: {entry.From} encontró algo que aquí no está en ese sitio ({WorldCopyPacket.CleanText(entry.Name, 60)}): ¿otro reparto?");
                return;
            }

            var key = Key(entry.Name, entry.Value);
            if (_received.Contains(key)) {
                RefundSamePurchase(key, entry);
                return;
            }

            var placement = placements[entry.Name];
            var isNew = !EverObtained(item);
            // Si dar el objeto falla, no se intenta en cada fotograma
            _received.Add(key);
            if (isNew && entry.Kind == Kind.Item) {
                var label = _previewName.Invoke(item, new[] { placement }) as string;
                _receiving = true;
                _give.Invoke(item, new[] { placement, NewInfo() });
                MarkPaid(placement, item);
                HideEmptyShiny(placement);
                Log.Info($"ItemChanger: {entry.From} encontró {entry.Item} en {entry.Name}");
                if (Features.HostSettings.Current.ShowNotices && !string.IsNullOrEmpty(entry.From)) {
                    Notice.Show(Lang.F("{0} encontró: {1}", "{0} found: {1}", entry.From, label ?? entry.Item), 4f);
                }

                return;
            }

            _receiving = true;
            SharedProgress.FlushNow();
            SharedItems.FlushNow();
            SharedProgress.KeepWorldFields(() => {
                var args = Activator.CreateInstance(_giveArgsType, item, item, placement, NewInfo(),
                    Enum.ToObject(_giveArgsType.GetProperty("OriginalState")!.PropertyType, 0));
                _resolve.Invoke(item, new[] { args });
                // Lo que ya se tiene (una estación abierta en el mundo) ItemChanger lo cambia por geo: al ponerse al día no toca
                if (Get(args, "Item") is { } resolved && (IsGeo(item) || !IsGeo(resolved))) {
                    _giveNow.Invoke(resolved, new[] { Get(args, "Info") });
                }
            });
            SharedItems.Rebase();
            _caughtUp++;
            if (isNew) {
                MarkObtained(placement, item);
            }
        } catch (Exception e) {
            Log.Error($"ItemChanger: no se pudo dar {entry.Item} de {entry.Name}: {e.GetBaseException()}");
        } finally {
            _receiving = false;
        }
    }

    /// <summary>El brillo de esta sala cuyo sitio acaba de vaciar otro jugador: al tocarlo ya no daría nada.</summary>
    private static void HideEmptyShiny(object placement) {
        if (_infoType == null || !(bool) _allObtained.Invoke(placement, null)) {
            return;
        }

        var hero = Knight.Instance;
        foreach (var component in UnityEngine.Object.FindObjectsOfType(_infoType)) {
            var info = _infoType.GetField("info", Any)?.GetValue(component);
            var give = info?.GetType().GetField("giveInfo", Any)?.GetValue(info);
            if (give == null || give.GetType().GetField("placement", Any)?.GetValue(give) != placement ||
                info.GetType().GetField("containerType", Any)?.GetValue(info) as string != "Shiny") {
                continue;
            }

            // Si este jugador lo está recogiendo justo ahora, se deja: quitarlo a mitad lo dejaría sin control
            if (hero == null || !hero.controlReqlinquished) {
                ((UnityEngine.Component) component).gameObject.SetActive(false);
            }
        }
    }

    /// <summary>Un paso entre salas visto por otro: para el registro de Randomizer. Uno que no existe no hace nada.</summary>
    private static void ReceiveTransition(string source) {
        if (_trackerType == null || _settings.GetValue(null, null) is not { } settings) {
            return;
        }

        var modules = settings.GetType().GetField("mods", Any)?.GetValue(settings);
        var tracker = modules?.GetType().GetMethods(Any).FirstOrDefault(m => m.Name == "Get" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
            ?.MakeGenericMethod(_trackerType).Invoke(modules, null);
        if (tracker != null) {
            _trackerType.GetMethod("OnTransitionFound", Any)?.Invoke(tracker, new object[] { source });
        }
    }

    // =====================================================================================================
    // Red
    // =====================================================================================================

    private void Flush() {
        while (_out.Count > 0 && _session is { CanSend: true }) {
            // Los que caben: los nombres de los sitios son largos
            var count = 0;
            for (var size = 2; count < _out.Count && count < MaxPerMessage; count++) {
                size += 9 + Encoding.UTF8.GetByteCount(_out[count].Name) + Encoding.UTF8.GetByteCount(_out[count].Item ?? string.Empty);
                if (count > 0 && size > MaxMessageBytes) {
                    break;
                }
            }

            var writer = _session.Begin(Found);
            writer.WriteByte(FormatVersion);
            writer.WriteByte((byte) count);
            for (var i = 0; i < count; i++) {
                var entry = _out[i];
                writer.WriteByte((byte) entry.Kind);
                writer.WriteString(entry.Name);
                writer.WriteInt(entry.Value);
                writer.WriteString(entry.Item ?? string.Empty);
            }

            _session.End();
            _out.RemoveRange(0, count);
        }
    }

    private void OnFound(SessionPlayer from, PacketReader reader) {
        if (from == null || from.IsLocal || reader.ReadByte() != FormatVersion) {
            return;
        }

        var count = reader.ReadByte();
        for (var i = 0; i < count && i < MaxPerMessage; i++) {
            var entry = new Entry {
                Kind = (Kind) reader.ReadByte(), Name = reader.ReadString(200), Value = reader.ReadInt(), Item = reader.ReadString(200), From = from.Name, FromId = from.Id
            };
            if (_settings != null && entry.Kind <= Kind.Transition && !string.IsNullOrEmpty(entry.Name) && _in.Count < MaxQueue) {
                _in.Enqueue(entry);
            }
        }
    }
}
