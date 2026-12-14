using System;
using System.Collections.Generic;
using System.Reflection;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using HutongGames.PlayMaker;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Puertas que se abren con una llave: las cuatro de la llave simple (Jiji, el ataúd del Buscador de Dioses, la alcantarilla
/// de la Ciudad y la Casa del Placer), la reja de la Ciudad (Emblema de la Ciudad), la del Santuario de Almas (Llave
/// Elegante) y la de la Torre del Amor (Llave del Amor).
/// <list type="bullet">
/// <item>Quien la abre pone el dato del mundo y le llega a todos, pero la puerta de la sala solo se movía en su PC: el
/// compañero que estaba al lado no veía meter el emblema ni subir la reja, y la seguía viendo cerrada hasta volver a
/// entrar. Ahora la apertura se repite en los demás PCs que tienen la sala cargada, sin el diálogo ni nada del caballero de
/// ese PC.</item>
/// <item>La llave se gasta en todos: si no, cada jugador conservaba la suya con la puerta ya abierta y en el grupo sobraban
/// llaves. La llave simple que no se tiene queda debida (la próxima que se consiga ya está gastada); el emblema, la Llave
/// Elegante y la del Amor se quitan a quien las tenga o las consiga después, como en una partida de un jugador tras
/// usarlas.</item>
/// <item>La reja de la Ciudad cae a la espalda de quien entra y deja el camino cerrado para siempre: ahora cae cuando han
/// pasado todos los jugadores de la partida, y a la vez en todos. Antes caía con el primero y el que se quedaba fuera no
/// podía entrar por ahí; y el que no estaba en la sala cuando otro pasaba la encontraba cerrada, con su emblema ya gastado
/// (reporte de Discord, 0.55.0).</item>
/// </list>
/// </summary>
internal sealed class KeyDoors {
    private enum KeyKind : byte {
        Simple,
        CityCrest,
        Elegant,
        Love
    }

    /// <summary>Dato del mundo que abre cada puerta y la llave que gasta.</summary>
    private static readonly Dictionary<string, KeyKind> DoorFlags = new() {
        ["jijiDoorUnlocked"] = KeyKind.Simple,
        ["godseekerUnlocked"] = KeyKind.Simple,
        ["openedWaterwaysManhole"] = KeyKind.Simple,
        ["bathHouseOpened"] = KeyKind.Simple,
        ["openedCityGate"] = KeyKind.CityCrest,
        ["openedMageDoor_v2"] = KeyKind.Elegant,
        ["openedLoveDoor"] = KeyKind.Love
    };

    /// <summary>Evento con el que la puerta en reposo empieza la conversación: el estado que lo atiende es su reposo.</summary>
    private const string ConvoStart = "CONVO START";

    /// <summary>Lo más que dura la repetición de una apertura (la de la reja de la Ciudad, la más larga, tarda unos 5 s).</summary>
    private const float ReplaySeconds = 20f;

    private const float ReconcileInterval = 1f;

    // ---- Reja de la Ciudad (Fungus2_21) ----
    private const string CityGateScene = "Fungus2_21";
    private const string CityGateName = "Ruins_gate_main";
    private const string CityGateFsm = "Open";
    private const string SlamRegionName = "Slam Region";
    private const string SlamEvent = "SLAM ENTER";
    private const string CityGateClosedField = "cityGateClosed";

    /// <summary>Estados de la reja abierta o abriéndose: en ellos atiende su cierre.</summary>
    private static readonly HashSet<string> GateOpenStates = new() { "Open 1", "Open 2", "Bump", "Opened", "To Opened", "Drop" };

    /// <summary>Acciones que cambian los datos del jugador: en la repetición no se hacen (llegan por el progreso compartido).</summary>
    private static readonly HashSet<string> PlayerDataActions = new() {
        "IncrementPlayerDataInt", "DecrementPlayerDataInt", "SetPlayerDataBool", "SetPlayerDataInt", "SetPlayerDataFloat",
        "SetPlayerDataString", "PlayerDataIntAdd"
    };

    private static KeyDoors _active;

    private GameSession _session;
    private PlayerSync _players;
    private string _scene = string.Empty;
    private float _reconcileAt;

    private sealed class Replay {
        public PlayMakerFSM Fsm;
        public string Flag;
        public string FromState;
        public float Until;
        public readonly List<FsmStateAction> Disabled = new();
    }

    private readonly List<Replay> _replays = new();

    /// <summary>Puertas abiertas en otro PC mientras este jugador hablaba con ellas: vuelven a empezar al acabar.</summary>
    private readonly List<PlayMakerFSM> _restartWhenIdle = new();

    /// <summary>Por FSM, si es la de una puerta de llave (pone su dato de abierta).</summary>
    private static readonly Dictionary<Fsm, string> DoorFsmFlag = new();

    // Reja de la Ciudad de la sala cargada
    private PlayMakerFSM _cityGate;
    private Collider2D _slamRegion;

    /// <summary>
    /// Borde de la zona de cierre del lado de la reja y hacia dónde queda la Ciudad (1 o -1), tomados al encontrarla: con el
    /// collider apagado Unity da sus límites a cero.
    /// </summary>
    private float _slamEdge;

    private int _insideSign;
    private bool _slamSent;

    /// <summary>Si ya se apuntó que la reja sigue abierta esperando a alguien de otra sala (una vez por visita).</summary>
    private bool _waitLogged;

    public void Attach(GameSession session, PlayerSync players) {
        _active = this;
        _session = session;
        _players = players;
        Clear();
    }

    public void Detach() {
        if (_active == this) {
            _active = null;
        }

        foreach (var replay in _replays) {
            Restore(replay);
        }

        Clear();
        _session = null;
        _players = null;
    }

    private void Clear() {
        _replays.Clear();
        _restartWhenIdle.Clear();
        _scene = string.Empty;
        _cityGate = null;
        _slamRegion = null;
        _slamSent = false;
        _waitLogged = false;
    }

    /// <summary>
    /// Si la FSM es la de una puerta de llave: la lleva esta clase (su apertura y su vuelta a empezar), no el repaso de
    /// <see cref="QuestNpcSync"/>, que con el compañero en la sala la dejaba cerrada hasta volver a entrar.
    /// <para>También la reja de la Ciudad (`Ruins_gate_main`): si no, al llegar su dato de cerrada de otro PC volvía a
    /// empezar a mitad de la caída y se quedaba arriba, abierta a la vista, mientras en el otro PC estaba abajo.</para>
    /// </summary>
    public static bool IsKeyDoorFsm(PlayMakerFSM fsm) =>
        fsm != null && fsm.Fsm != null && (DoorFlagOf(fsm.Fsm) != null || IsCityGate(fsm));

    private static bool IsCityGate(PlayMakerFSM fsm) => fsm.FsmName == CityGateFsm && fsm.gameObject.name == CityGateName;

    private static string DoorFlagOf(Fsm fsm) {
        if (DoorFsmFlag.TryGetValue(fsm, out var cached)) {
            return cached;
        }

        string flag = null;
        foreach (var state in fsm.States) {
            foreach (var action in state.Actions) {
                if (action is HutongGames.PlayMaker.Actions.SetPlayerDataBool set && set.value != null && set.value.Value &&
                    set.boolName?.Value is { } name && DoorFlags.ContainsKey(name)) {
                    flag = name;
                }
            }
        }

        DoorFsmFlag[fsm] = flag;
        return flag;
    }

    // =====================================================================================================
    // Cambios llegados de otro PC
    // =====================================================================================================

    /// <summary>El progreso compartido acaba de poner un dato del mundo con lo que llegó de otro PC.</summary>
    public void OnRemoteChange(string field, int before, bool isBool, ushort origin) {
        if (!isBool || before != 0 || PlayerData.instance?.GetBool(field) != true) {
            return;
        }

        if (field == CityGateClosedField) {
            SlamWithOthers();
            return;
        }

        if (!DoorFlags.TryGetValue(field, out var key)) {
            return;
        }

        var who = NameOf(origin);
        Log.Info($"Puerta de llave: {who} abrió {field} ({key})");
        if (key == KeyKind.Simple) {
            SpendSimpleKey(who);
        } else {
            Reconcile(true);
        }

        StartReplay(field);
    }

    private string NameOf(ushort id) {
        if (_session != null) {
            foreach (var player in _session.Players) {
                if (player.Id == id) {
                    return player.Name;
                }
            }
        }

        return Lang.T("Un compañero", "A partner");
    }

    /// <summary>
    /// Otro jugador gastó una llave simple: aquí también se gasta una. Sin ninguna, queda debida (el número baja de cero y la
    /// próxima que se consiga lo deja en cero). El juego solo abre una puerta con más de cero y en el inventario solo la
    /// enseña si hay alguna.
    /// </summary>
    private static void SpendSimpleKey(string who) {
        var pd = PlayerData.instance;
        var keys = pd.GetInt("simpleKeys");
        pd.SetInt("simpleKeys", keys - 1);
        Log.Info($"Llave simple: {who} gastó una; aquí {keys} → {keys - 1}");
        // El nombre de la llave, el oficial del juego en el idioma del jugador
        var key = Lang.GameText("UI", "INV_NAME_SIMPLEKEY", "Llave simple", "Simple Key");
        Notice.Show(keys > 0
            ? Lang.F("{0} abrió una puerta con: {1}. Se gasta también una de las tuyas",
                "{0} opened a door with: {1}. One of yours is used too", who, key)
            : Lang.F("{0} abrió una puerta con: {1}. La próxima que consigas ya estará gastada",
                "{0} opened a door with: {1}. The next one you get will already be used", who, key), 6f);
    }

    /// <summary>
    /// Las llaves únicas de puertas ya abiertas se quitan, como en una partida de un jugador tras usarlas: el emblema y la
    /// Llave del Amor desaparecen y la Llave Elegante queda usada. Vale para quien la tenía al abrirse la puerta en otro PC
    /// y para quien la consigue después (al comprarla, al igualarse al host).
    /// </summary>
    private static void Reconcile(bool notify) {
        var pd = PlayerData.instance;
        if (pd == null || CoopSaves.ActiveWorld == null) {
            return;
        }

        if (pd.GetBool("openedCityGate") && pd.GetBool("hasCityKey")) {
            pd.SetBool("hasCityKey", false);
            Spent(notify, DoorAlreadyOpen("CITY", "INV_NAME_CITYKEY", "Emblema de la Ciudad", "City Crest"), "hasCityKey");
        }

        if (pd.GetBool("openedLoveDoor") && pd.GetBool("hasLoveKey")) {
            pd.SetBool("hasLoveKey", false);
            Spent(notify, DoorAlreadyOpen("LOVE_TOWER", "INV_NAME_LOVEKEY", "Llave del Amor", "Love Key"), "hasLoveKey");
        }

        if (pd.GetBool("openedMageDoor_v2") && pd.GetBool("hasWhiteKey") && !pd.GetBool("usedWhiteKey")) {
            pd.SetBool("usedWhiteKey", true);
            Spent(notify, DoorAlreadyOpen("SOUL_SOCIETY", "INV_NAME_WHITEKEY", "Llave Elegante", "Elegant Key"), "usedWhiteKey");
        }
    }

    /// <summary>
    /// «Zona: la puerta ya está abierta y se usó tu llave», con los nombres oficiales del juego en el idioma del jugador
    /// (zona de «Map Zones» y llave de «UI»), para no traducir a mano los nombres de Hollow Knight.
    /// </summary>
    private static string DoorAlreadyOpen(string zone, string keyName, string spanishKey, string englishKey) =>
        Lang.F("{0}: la puerta ya está abierta y se usó con ella tu {1}", "{0}: the door is already open, so your {1} was used on it",
            HKMultiplayer.UI.MultiplayerMenu.AreaName(zone), Lang.GameText("UI", keyName, spanishKey, englishKey));

    private static void Spent(bool notify, string text, string field) {
        Log.Info($"Llave única ya gastada en el mundo: {field}");
        if (notify) {
            Notice.Show(text, 6f);
        }
    }

    // =====================================================================================================
    // Apertura repetida en este PC
    // =====================================================================================================

    /// <summary>
    /// Busca en las salas cargadas la puerta que pone ese dato y repite su apertura desde el estado que lo pone. Si este
    /// jugador está hablando con ella en ese momento, se deja y vuelve a empezar al acabar (ya abierta).
    /// </summary>
    private void StartReplay(string flag) {
        foreach (var fsm in PlayMakerFSM.FsmList.ToArray()) {
            if (fsm == null || fsm.Fsm == null || fsm.gameObject.scene.buildIndex < 0 || DoorFlagOf(fsm.Fsm) != flag ||
                IsHero(fsm.gameObject)) {
                continue;
            }

            if (_replays.Exists(r => r.Fsm == fsm)) {
                continue;
            }

            var from = FlagState(fsm.Fsm, flag);
            if (from == null) {
                continue;
            }

            if (!fsm.enabled || !fsm.gameObject.activeInHierarchy || !IsIdle(fsm.Fsm)) {
                Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: abierta en otro PC con la puerta ocupada aquí " +
                         $"({fsm.ActiveStateName}); vuelve a empezar al quedar libre");
                if (!_restartWhenIdle.Contains(fsm)) {
                    _restartWhenIdle.Add(fsm);
                }

                continue;
            }

            var replay = new Replay { Fsm = fsm, Flag = flag, FromState = from, Until = Time.unscaledTime + ReplaySeconds };
            DisableForeignActions(fsm, replay.Disabled);
            _replays.Add(replay);
            Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: se repite su apertura desde «{from}» " +
                     $"({replay.Disabled.Count} acciones del caballero, del diálogo o de datos apagadas)");
            Enter(fsm, from);
        }
    }

    private static string FlagState(Fsm fsm, string flag) {
        foreach (var state in fsm.States) {
            foreach (var action in state.Actions) {
                if (action is HutongGames.PlayMaker.Actions.SetPlayerDataBool set && set.boolName?.Value == flag &&
                    set.value != null && set.value.Value) {
                    return state.Name;
                }
            }
        }

        return null;
    }

    /// <summary>En reposo: su estado espera el comienzo de la conversación.</summary>
    private static bool IsIdle(Fsm fsm) => fsm.ActiveState != null && HasTransition(fsm.ActiveState, ConvoStart);

    private static bool HasTransition(FsmState state, string eventName) =>
        Array.Exists(state.Transitions, t => t.EventName == eventName);

    private static void Enter(PlayMakerFSM fsm, string state) {
        var inner = fsm.Fsm;
        Scene.FsmStateSync.ApplyingSavedState = true;
        FsmExecutionStack.PushFsm(inner);
        try {
            inner.SetState(state);
            inner.UpdateStateChanges();
        } catch (Exception e) {
            Log.Warn($"{fsm.gameObject.name}/{fsm.FsmName}: no se pudo poner en «{state}»: {e.Message}");
        } finally {
            FsmExecutionStack.PopFsm();
            Scene.FsmStateSync.ApplyingSavedState = false;
        }
    }

    /// <summary>
    /// Apaga, en toda la FSM de la puerta, lo que en el PC de origen era de quien la abrió: los datos del jugador (la llave
    /// ya se gastó aparte y el dato de abierta ya llegó), lo que mueve o anima a su caballero y el cuadro de diálogo. Lo
    /// demás (el emblema que se enciende, el sonido, el temblor y el aviso a la reja) se hace igual.
    /// </summary>
    private static void DisableForeignActions(PlayMakerFSM fsm, List<FsmStateAction> disabled) {
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                if (action.Enabled && (PlayerDataActions.Contains(action.GetType().Name) || TouchesHeroOrDialogue(action, fsm.Fsm))) {
                    action.Enabled = false;
                    disabled.Add(action);
                }
            }
        }
    }

    private static readonly Dictionary<Type, FieldInfo[]> TargetFields = new();

    /// <summary>Si la acción va al caballero de este PC, al gestor de diálogos o avisa a todos de un cuadro o un título de diálogo.</summary>
    private static bool TouchesHeroOrDialogue(FsmStateAction action, Fsm fsm) {
        var type = action.GetType();
        if (!TargetFields.TryGetValue(type, out var fields)) {
            fields = Array.FindAll(type.GetFields(BindingFlags.Public | BindingFlags.Instance),
                f => f.FieldType == typeof(FsmOwnerDefault) || f.FieldType == typeof(FsmGameObject) ||
                     f.FieldType == typeof(FsmEventTarget));
            TargetFields[type] = fields;
        }

        foreach (var field in fields) {
            var value = field.GetValue(action);
            GameObject target = null;
            switch (value) {
                case FsmOwnerDefault owner:
                    target = fsm.GetOwnerDefaultTarget(owner);
                    break;
                case FsmGameObject variable:
                    target = variable.Value;
                    break;
                case FsmEventTarget eventTarget:
                    if (eventTarget.target == FsmEventTarget.EventTarget.BroadcastAll && IsDialogueEvent(action)) {
                        return true;
                    }

                    if (eventTarget.target == FsmEventTarget.EventTarget.GameObject && eventTarget.gameObject != null) {
                        target = fsm.GetOwnerDefaultTarget(eventTarget.gameObject);
                    }

                    break;
            }

            if (target != null && (IsHero(target) || IsDialogue(target))) {
                return true;
            }
        }

        return false;
    }

    private static bool IsDialogueEvent(FsmStateAction action) =>
        action is HutongGames.PlayMaker.Actions.SendEventByName send && send.sendEvent?.Value is { } name &&
        (name.Contains("NPC TITLE") || name.Contains("BOX"));

    private static bool IsHero(GameObject target) {
        var hero = HeroController.instance;
        return hero != null && (target == hero.gameObject || target.transform.IsChildOf(hero.transform));
    }

    private static bool IsDialogue(GameObject target) {
        for (var t = target.transform; t != null; t = t.parent) {
            if (t.name.Contains("Dialogue") || t.name.StartsWith("Text YN", StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    private static void Restore(Replay replay) {
        foreach (var action in replay.Disabled) {
            if (action != null) {
                action.Enabled = true;
            }
        }

        replay.Disabled.Clear();
    }

    /// <summary>
    /// Vuelve a empezar la FSM como al cargar la sala: con la puerta ya abierta se queda como abierta (el emblema puesto,
    /// sin cartel de inspeccionar).
    /// </summary>
    private static void Restart(PlayMakerFSM fsm) {
        Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: vuelve a empezar con la puerta abierta ({fsm.ActiveStateName} → {fsm.Fsm.StartState})");
        Enter(fsm, fsm.Fsm.StartState);
    }

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    public void Update(string scene) {
        if (_session == null) {
            return;
        }

        if (scene != _scene) {
            foreach (var replay in _replays) {
                Restore(replay);
            }

            _replays.Clear();
            _restartWhenIdle.Clear();
            _scene = scene;
            _cityGate = null;
            _slamRegion = null;
            _slamSent = false;
        }

        if (Time.unscaledTime >= _reconcileAt) {
            _reconcileAt = Time.unscaledTime + ReconcileInterval;
            Reconcile(true);
        }

        UpdateReplays();
        UpdateRestarts();
        UpdateCityGate();
    }

    private void UpdateReplays() {
        for (var i = _replays.Count - 1; i >= 0; i--) {
            var replay = _replays[i];
            var fsm = replay.Fsm;
            if (fsm == null || fsm.Fsm == null) {
                _replays.RemoveAt(i);
                continue;
            }

            var state = fsm.Fsm.ActiveState;
            var backToRest = state != null && state.Name != replay.FromState && IsIdle(fsm.Fsm);
            var ended = state != null && state.Transitions.Length == 0 && state.Name != replay.FromState;
            var timedOut = Time.unscaledTime >= replay.Until;
            if (!backToRest && !ended && !timedOut) {
                continue;
            }

            Restore(replay);
            _replays.RemoveAt(i);
            Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: apertura repetida {(timedOut ? "cortada por tiempo" : "terminada")} " +
                     $"en «{state?.Name}»");
            if (backToRest || timedOut && !ended) {
                Restart(fsm);
            }
        }
    }

    private void UpdateRestarts() {
        if (_restartWhenIdle.Count == 0) {
            return;
        }

        var hero = HeroController.instance;
        if (hero == null || hero.controlReqlinquished) {
            return;
        }

        for (var i = _restartWhenIdle.Count - 1; i >= 0; i--) {
            var fsm = _restartWhenIdle[i];
            if (fsm == null || fsm.Fsm == null) {
                _restartWhenIdle.RemoveAt(i);
                continue;
            }

            if (!fsm.enabled || !fsm.gameObject.activeInHierarchy || !IsIdle(fsm.Fsm)) {
                continue;
            }

            _restartWhenIdle.RemoveAt(i);
            Restart(fsm);
        }
    }

    // =====================================================================================================
    // Reja de la Ciudad: cae cuando han pasado todos
    // =====================================================================================================

    private bool FindCityGate() {
        if (_scene != CityGateScene) {
            return false;
        }

        if (_cityGate != null && _slamRegion != null) {
            return true;
        }

        var gate = GameObject.Find(CityGateName);
        if (gate == null) {
            return false;
        }

        foreach (var fsm in gate.GetComponents<PlayMakerFSM>()) {
            if (fsm.FsmName == CityGateFsm) {
                _cityGate = fsm;
            }
        }

        var region = gate.transform.Find(SlamRegionName);
        _slamRegion = region != null ? region.GetComponent<Collider2D>() : null;
        if (_cityGate == null || _slamRegion == null) {
            return false;
        }

        var wasEnabled = _slamRegion.enabled;
        _slamRegion.enabled = true;
        var bounds = _slamRegion.bounds;
        _slamRegion.enabled = wasEnabled;
        _insideSign = Math.Sign(bounds.center.x - _cityGate.transform.position.x);
        _slamEdge = _insideSign > 0 ? bounds.min.x : bounds.max.x;
        Log.Info($"Reja de la Ciudad: en x={_cityGate.transform.position.x:0.0}; su zona de cierre empieza en x={_slamEdge:0.0} " +
                 $"(la Ciudad hacia {(_insideSign > 0 ? "la derecha" : "la izquierda")})");
        return true;
    }

    /// <summary>
    /// Mientras la reja está abierta, su zona de cierre (detrás de la reja, ya en la Ciudad) no la cierra con el caballero
    /// de este PC: la reja cae cuando todos los jugadores de la partida han pasado. Los de la sala, este incluido, han
    /// llegado a esa zona o más allá; los de otra sala ya están en la Ciudad. Si alguno está en otra parte, la reja sigue
    /// abierta: al llegar a la sala la encuentra abierta (con el dato de abierta y sin el de cerrada, la reja carga abierta) y
    /// cae cuando pasa él. Antes solo se miraba a los de la sala, y el que llegaba después se quedaba fuera para siempre.
    /// El primer PC que lo ve la cierra; su dato de cerrada llega a los demás y allí cae también (<see cref="SlamWithOthers"/>).
    /// </summary>
    private void UpdateCityGate() {
        if (!FindCityGate() || _cityGate.Fsm == null || !GateOpenStates.Contains(_cityGate.ActiveStateName)) {
            return;
        }

        if (_slamRegion.enabled) {
            _slamRegion.enabled = false;
            Log.Info("Reja de la Ciudad: abierta; caerá cuando hayan pasado todos los jugadores");
        }

        var hero = HeroController.instance;
        if (_slamSent || hero == null || !Passed(hero.transform.position.x)) {
            return;
        }

        foreach (var player in _session.Players) {
            if (player.IsLocal) {
                continue;
            }

            if (player.Scene != _scene) {
                // En otra sala: ya pasó si está en la Ciudad. Si no (aún no llegó, o está cambiando de sala), se le espera
                if (!InCity(player.Scene)) {
                    if (!_waitLogged) {
                        _waitLogged = true;
                        Log.Info($"Reja de la Ciudad: {player.Name} no ha pasado (está en {player.Scene}); sigue abierta");
                    }

                    return;
                }

                continue;
            }

            if (!_players.TryGetAvatarPosition(player.Id, out var position) || !Passed(position.x)) {
                return;
            }
        }

        _slamSent = true;
        Log.Info("Reja de la Ciudad: han pasado todos los jugadores; cae");
        _cityGate.SendEvent(SlamEvent);
    }

    /// <summary>Si la sala es de la Ciudad de las Lágrimas (todas empiezan por «Ruins»: calles, casas, ascensores, baños).</summary>
    private static bool InCity(string scene) => !string.IsNullOrEmpty(scene) && scene.StartsWith("Ruins", StringComparison.Ordinal);

    /// <summary>Si esa posición ya está en la zona de cierre o más allá (del lado de la Ciudad).</summary>
    private bool Passed(float x) => _insideSign == 0 || (x - _slamEdge) * _insideSign >= 0f;

    /// <summary>Otro PC cerró la reja (todos habían pasado allí): aquí cae también, si sigue abierta.</summary>
    private void SlamWithOthers() {
        if (!FindCityGate() || _cityGate.Fsm == null || !GateOpenStates.Contains(_cityGate.ActiveStateName) || _slamSent) {
            return;
        }

        _slamSent = true;
        Log.Info("Reja de la Ciudad: la cerró otro PC con todos dentro; cae también aquí");
        _cityGate.SendEvent(SlamEvent);
    }
}
