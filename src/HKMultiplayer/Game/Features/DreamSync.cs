using System;
using System.Collections.Generic;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Game.Scene;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using HutongGames.PlayMaker;
using UnityEngine;
using BeginSceneTransitionAction = HutongGames.PlayMaker.Actions.BeginSceneTransition;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Sueños compartidos: si un jugador entra en un sueño con el aguijón onírico, los compañeros que están en la misma sala
/// entran con él, con el mismo destello. Si están en otra sala, no. Al ganar (el sueño termina y lleva de vuelta a la
/// sala del mundo), salen todos los que están en ese sueño.
/// <para>Las entradas a un sueño son FSM de la sala con un cambio de sala de tipo sueño (el cuerpo del Falso Caballero,
/// Grimm dormido, el Hollow Knight vencido...). Se buscan al cargar la sala y se mira cada frame si alguna sale de su
/// reposo: eso es que el aguijón de este jugador la golpeó. Se avisa a la sala (<see cref="DreamEnter"/>) con el estado
/// al que pasó, y en los demás PCs la misma FSM pasa a ese estado: hace su destello, guarda la sala de vuelta y cambia
/// de sala como en el PC de origen. Si en un PC esa entrada no está (la de la Radiancia pide el Corazón del Vacío), se
/// entra directamente al mismo sueño por la misma puerta.</para>
/// <para>Al ganar (el jefe del sueño murió y el sueño lleva de vuelta al mundo), se avisa a la sala
/// (<see cref="DreamExit"/>) y los que siguen en ese sueño salen igual. Cualquier otra salida es solo de quien sale:
/// caer al vacío (el sueño lo devuelve al mundo), morir (si caen todos, cada uno despierta por su cuenta) o un sueño
/// sin jefe; los demás siguen dentro.</para>
/// </summary>
internal sealed class DreamSync {
    /// <summary>Este jugador entró en un sueño desde la sala: qué FSM y a qué estado pasó (→ sala).</summary>
    public const MessageType DreamEnter = (MessageType) 93;

    /// <summary>Este jugador sale del sueño en el que está, a qué sala y por qué puerta (→ sala).</summary>
    public const MessageType DreamExit = (MessageType) 94;

    /// <summary>Tiempo en un estado para darlo por reposo de la entrada.</summary>
    private const float RestSeconds = 1f;

    private sealed class Entry {
        public uint Id;
        public PlayMakerFSM Fsm;
        public BeginSceneTransitionAction Transition;
        public string LastState;
        public float LastStateTime;
        public string RestState;
    }

    private static DreamSync _active;
    private static bool _hooked;

    /// <summary>Se está entrando o saliendo por un aviso de otro PC (no se vuelve a avisar).</summary>
    private static bool _applying;

    private readonly MessageHandler _onEnter;
    private readonly MessageHandler _onExit;
    private readonly List<Entry> _entries = new();
    private GameSession _session;
    private Revive _revive;
    private string _scene = string.Empty;
    private ushort _sceneHash;
    private float _rescanAt;
    private int _seenLoads;
    private float _loadRescanAt;

    /// <summary>En este sueño se vio un jefe vivo (solo entonces una salida puede ser por ganar).</summary>
    private bool _bossSeen;

    private float _nextBossCheck;

    /// <summary>Sala de Hornet en Sendero Verde, donde cae la Capa de Polilla.</summary>
    private const string CloakScene = "Fungus1_04";

    private float _nextCloakCheck;

    /// <summary>Si el jugador local está en un sueño (zona del mapa del sueño).</summary>
    public bool InDream { get; private set; }

    static DreamSync() {
        MessageRoutes.Register(DreamEnter, Route.SameScene, reliable: true);
        MessageRoutes.Register(DreamExit, Route.SameScene, reliable: true);
    }

    public DreamSync() {
        _onEnter = OnDreamEnter;
        _onExit = OnDreamExit;
    }

    public void Attach(GameSession session, Revive revive) {
        _session = session;
        _revive = revive;
        _active = this;
        _entries.Clear();
        _scene = string.Empty;
        session.On(DreamEnter, _onEnter);
        session.On(DreamExit, _onExit);
    }

    public void Detach() {
        if (_session != null) {
            _session.On(DreamEnter, null);
            _session.On(DreamExit, null);
            _session = null;
        }

        if (_active == this) {
            _active = null;
        }

        _revive = null;
        _entries.Clear();
        _scene = string.Empty;
        InDream = false;
    }

    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.GameManager.BeginSceneTransition += (orig, self, info) => {
            _active?.OnSceneTransition(info);
            orig(self, info);
        };
    }

    private static bool IsDreamVisualization(GameManager.SceneLoadVisualizations visualization) =>
        visualization is GameManager.SceneLoadVisualizations.Dream or GameManager.SceneLoadVisualizations.GrimmDream;

    /// <summary>
    /// El sueño de los Soñadores al conseguir la Capa de Polilla empieza en cuanto este jugador la recoge y recupera el
    /// control. En el juego hay que ir antes hacia la reja de la derecha (que no se abre): su zona abre la de la izquierda y
    /// enciende la del sueño, que está donde cae la capa. Con varios jugadores no era fácil de ver, y quien no iba a la
    /// derecha se quedaba sin el sueño y con la reja cerrada. Se hace lo mismo que al entrar en esa zona.
    /// </summary>
    private static void StartCloakDream() {
        var hero = HeroController.instance;
        var pd = PlayerData.instance;
        if (hero == null || pd == null || hero.controlReqlinquished || !pd.GetBool("hasDash") ||
            pd.GetBool("dreamerScene1")) {
            return;
        }

        var zone = GameObject.Find("Dream Scene Activate");
        var fsm = zone != null ? zone.GetComponent<PlayMakerFSM>() : null;
        if (fsm == null || fsm.ActiveStateName != "Idle") {
            return;
        }

        Log.Info("Capa de Polilla recogida: empieza el sueño de los Soñadores");
        fsm.SendEvent("ENTER");
    }

    private static bool LocalInDreamZone() => Vitals.CurrentZone() == (byte) GlobalEnums.MapZone.DREAM_WORLD;

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    public void Update(string scene) {
        if (_pendingExit is { } exit && GameManager.instance is { isPaused: false, IsInSceneTransition: false } &&
            HeroController.instance != null && Time.unscaledTime >= _pendingExitAt) {
            _pendingExit = null;
            if (InDream) {
                ExitDream("El compañero", exit.Target, exit.Gate, exit.Visualization, exit.Delay, exit.PreventFade,
                    exit.WaitFade);
            }
        }

        if (_session == null) {
            return;
        }

        if (scene != _scene) {
            _scene = scene;
            _sceneHash = PlayerSnapshot.HashScene(scene);
            _entries.Clear();
            _bossSeen = false;
            if (scene.Length == 0) {
                return;
            }

            InDream = LocalInDreamZone();
            Scan();
            // Lo que la sala enciende al prepararse (el cuerpo del jefe vencido) puede tardar un poco
            _rescanAt = Time.unscaledTime + 2f;
            return;
        }

        if (scene.Length == 0) {
            return;
        }

        if (_rescanAt > 0f && Time.unscaledTime >= _rescanAt) {
            _rescanAt = 0f;
            Scan();
        }

        // Una parte de la sala cargada aparte después (la del jefe; en un PC lento tarda más que el repaso de arriba)
        if (Scene.SceneLoads.ShouldRescan(ref _seenLoads, ref _loadRescanAt)) {
            Scan();
        }

        var now = Time.unscaledTime;
        if (scene == CloakScene && now >= _nextCloakCheck) {
            _nextCloakCheck = now + 0.25f;
            StartCloakDream();
        }

        if (InDream && !_bossSeen && now >= _nextBossCheck) {
            _nextBossCheck = now + 0.5f;
            _bossSeen = EnemySync.BossInRoom;
        }

        foreach (var entry in _entries) {
            if (entry.Fsm == null) {
                continue;
            }

            var state = entry.Fsm.ActiveStateName;
            if (state == entry.LastState) {
                // Sin estado (apagada o sin empezar) no es su reposo: la entrada del Hollow Knight se enciende al caer él
                // en la escena de Hornet y pasaba de "" a "Init" sin que nadie la golpeara; todos se iban al sueño
                if (entry.RestState == null && state.Length > 0 && now - entry.LastStateTime >= RestSeconds) {
                    entry.RestState = state;
                }

                continue;
            }

            var from = entry.LastState;
            entry.LastState = state;
            entry.LastStateTime = now;
            // Apagada (sin estado) o vuelta a empezar (su estado inicial): no es un golpe, y al encenderse otra vez busca
            // su reposo de nuevo. Al morir, el Hollow Knight se apaga entero y, con el Corazón del Vacío, su entrada ya
            // estaba en reposo desde la escena de Hornet: pasaba de "Idle" a "" y los compañeros entraban en la Radiancia
            // al rematarlo, sin el final de los Hermanos Sellados (issue #22)
            if (state.Length == 0 || state == entry.Fsm.Fsm.StartState) {
                entry.RestState = null;
                continue;
            }

            // Sale del reposo: el aguijón onírico de este jugador la golpeó
            if (!_applying && entry.RestState != null && from == entry.RestState) {
                SendEnter(entry, state);
            }
        }
    }

    /// <summary>FSM de la sala con un cambio de sala de tipo sueño (entradas a un sueño).</summary>
    private void Scan() {
        // Dentro de un sueño no se busca: sus cambios de sala son salidas (van por el gancho del cambio de sala). En Godhome
        // tampoco: ver InGodhome
        if (InDream || InGodhome(_scene)) {
            return;
        }

        foreach (var fsm in UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None)) {
            if (fsm.gameObject.scene.buildIndex < 0 || Contains(fsm) || fsm.gameObject.name == FallCatcherName) {
                continue;
            }

            var transition = FindDreamTransition(fsm);
            if (transition == null) {
                continue;
            }

            var id = ScenePaths.StableHash(fsm.transform) ^ ScenePaths.Fnv(fsm.FsmName);
            _entries.Add(new Entry {
                Id = id, Fsm = fsm, Transition = transition, LastState = fsm.ActiveStateName, LastStateTime = Time.unscaledTime
            });
            Log.Info($"Entrada a un sueño: {fsm.gameObject.name}/{fsm.FsmName} → {transition.sceneName.Value}");
        }
    }

    /// <summary>
    /// Las salas de Godhome no tienen entradas a un sueño. Los jefes de sueño del Panteón y del Salón de los Dioses
    /// (Defensor Blanco, Campeón Fallido, Pariente Perdido, Tirano de Alma) conservan en su cadáver la vuelta al mundo del
    /// sueño original, que allí no se usa (su FSM sigue el camino "GG BOSS"), y la que recoge al que cae es de cada uno.
    /// Tomado por una entrada, el cadáver del Defensor Blanco avisaba al pasar de estado y los compañeros viajaban a la
    /// sala de su cuerpo dormido (Waterways_15) en mitad del Panteón (issue #20). Entrar juntos en un Panteón lo lleva
    /// <see cref="PantheonTogether"/>.
    /// </summary>
    private static bool InGodhome(string scene) => scene.StartsWith(GodhomePrefix, StringComparison.Ordinal);

    private const string GodhomePrefix = "GG_";

    private bool Contains(PlayMakerFSM fsm) {
        foreach (var entry in _entries) {
            if (entry.Fsm == fsm) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Si la FSM es una entrada a un sueño (un cambio de sala de tipo sueño que hace su propio golpe onírico).</summary>
    public static bool IsDreamEntrance(PlayMakerFSM fsm) =>
        fsm.gameObject.name != FallCatcherName && FindDreamTransition(fsm) != null;

    /// <summary>
    /// La zona de Godhome que recoge al caballero que cae por debajo del Atrio (o muere en un Panteón) y lo lleva a la
    /// entrada con transición de sueño: es de cada jugador. Tomada por una entrada a un sueño, el que caía se llevaba a
    /// los demás de la sala con él.
    /// </summary>
    private const string FallCatcherName = "Dream Fall Catcher";

    private static BeginSceneTransitionAction FindDreamTransition(PlayMakerFSM fsm) {
        // Solo las de sueño: la entrada a Godhome (la Buscadora de Dioses) es de tipo Godhome y es de cada uno, cuando
        // quiera ir; lo que se hace en grupo allí (empezar un Panteón) lo lleva PantheonTogether
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                if (action is BeginSceneTransitionAction transition && transition.visualization?.Value is
                        GameManager.SceneLoadVisualizations visualization && IsDreamVisualization(visualization)) {
                    return transition;
                }
            }
        }

        return null;
    }

    // =====================================================================================================
    // Entrar
    // =====================================================================================================

    private void SendEnter(Entry entry, string state) {
        if (_session == null || !_session.CanSend || !AnyoneElseHere()) {
            return;
        }

        var transition = entry.Transition;
        var target = transition.sceneName.Value ?? string.Empty;
        Log.Info($"Entrando en el sueño {target} ({entry.Fsm.gameObject.name}): los compañeros de la sala vienen también");
        var writer = _session.Begin(DreamEnter);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(entry.Id);
        writer.WriteString(state);
        writer.WriteString(LeaveEvent(entry));
        writer.WriteString(target);
        writer.WriteString(transition.entryGateName.Value ?? string.Empty);
        writer.WriteByte((byte) (GameManager.SceneLoadVisualizations) transition.visualization.Value);
        writer.WriteFloat(transition.entryDelay.Value);
        writer.WriteBool(transition.preventCameraFadeOut);
        _session.End();
    }

    /// <summary>
    /// Aviso con el que la entrada sale de su reposo ("DREAM HIT" en las de los jefes). Se mira cada frame, así que
    /// pueden haber pasado varios estados de un frame (en el mismo frame "Take Control" e "Impact"): con el aviso, la
    /// copia pasa por todos ellos (el destello y la sala de vuelta) en lugar de saltar al último.
    /// </summary>
    private static string LeaveEvent(Entry entry) {
        foreach (var state in entry.Fsm.FsmStates) {
            if (state.Name != entry.RestState) {
                continue;
            }

            foreach (var transition in state.Transitions) {
                if (transition.ToState != entry.RestState && transition.EventName != "FINISHED") {
                    return transition.EventName;
                }
            }
        }

        return string.Empty;
    }

    private bool AnyoneElseHere() {
        foreach (var player in _session.Players) {
            if (!player.IsLocal && player.Scene == _scene) {
                return true;
            }
        }

        return false;
    }

    private void OnDreamEnter(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var state = reader.ReadString(128);
        var leaveEvent = reader.ReadString(128);
        var target = reader.ReadString(128);
        var gate = reader.ReadString(128);
        var visualization = (GameManager.SceneLoadVisualizations) reader.ReadByte();
        var delay = reader.ReadFloat();
        var preventFade = reader.ReadBool();
        var gm = GameManager.instance;
        var hero = HeroController.instance;
        // En Godhome no hay entradas (ver InGodhome): el aviso es de un compañero con una versión anterior del mod
        if (sceneHash != _sceneHash || _scene.Length == 0 || gm == null || hero == null || gm.IsInSceneTransition ||
            hero.cState.dead || _revive != null && _revive.IsDowned || InDream || InGodhome(_scene)) {
            return;
        }

        // Sin estado al que pasar no hubo golpe: la entrada se apagó en su PC (aviso de una versión anterior del mod)
        if (state.Length == 0) {
            Log.Warn($"{from.Name} avisó de una entrada al sueño {target} sin estado: no se entra");
            return;
        }

        // Como el ciervo: no se lleva a quien está en pausa (un cambio de sala con el menú abierto lo dejaba colgado),
        // sentado en un banco (se iba sin levantarse y su `atBench` se quedaba puesto) ni hablando o comprando
        var busy = gm.isPaused ? "en pausa"
            : PlayerData.instance != null && PlayerData.instance.atBench ? "sentado en un banco"
            : hero.controlReqlinquished ? "ocupado (diálogo, tienda o cinemática)"
            : null;
        if (busy != null) {
            Log.Info($"{from.Name} entró en un sueño; este jugador no va ({busy})");
            Notice.Show(Lang.F("{0} entró en un sueño", "{0} entered a dream", from.Name), 4f);
            return;
        }

        Entry entry = null;
        foreach (var candidate in _entries) {
            if (candidate.Id == id && candidate.Fsm != null) {
                entry = candidate;
            }
        }

        // La sala de vuelta (al ganar, caer o morir se despierta en ella, por su puerta "door_dreamReturn") es esta, la
        // misma que la de quien usó el aguijón: se pone antes de entrar, sin depender de la FSM de la entrada
        PlayerData.instance.SetString("dreamReturnScene", gm.sceneName);
        if (entry != null && entry.Fsm.gameObject.activeInHierarchy && entry.Fsm.ActiveStateName == entry.RestState &&
            HasState(entry.Fsm, state)) {
            // La misma entrada que en su PC: el mismo destello y el mismo cambio de sala
            Log.Info($"{from.Name} entró en el sueño {target}: se entra con él por la misma entrada " +
                     $"({(leaveEvent.Length > 0 ? leaveEvent : state)})");
            entry.LastStateTime = Time.unscaledTime;
            _applying = true;
            if (leaveEvent.Length > 0) {
                try {
                    entry.Fsm.SendEvent(leaveEvent);
                } finally {
                    _applying = false;
                }

                entry.LastState = entry.Fsm.ActiveStateName;
                return;
            }

            entry.LastState = state;
            var fsm = entry.Fsm.Fsm;
            FsmExecutionStack.PushFsm(fsm);
            try {
                fsm.SetState(state);
                fsm.UpdateStateChanges();
            } finally {
                FsmExecutionStack.PopFsm();
                _applying = false;
            }

            return;
        }

        // La entrada no está en este PC (p. ej. sin el Corazón del Vacío para la Radiancia): directo al mismo sueño
        Log.Info($"{from.Name} entró en el sueño {target}: se entra con él directamente (aquí no está esa entrada)");
        hero.RelinquishControl();
        _applying = true;
        try {
            ForcedTravelLeftovers.Mark();
            gm.BeginSceneTransition(new GameManager.SceneLoadInfo {
                SceneName = target,
                EntryGateName = gate,
                EntryDelay = delay,
                Visualization = visualization,
                PreventCameraFadeOut = true,
                WaitForSceneTransitionCameraFade = !preventFade,
                AlwaysUnloadUnusedAssets = false
            });
        } finally {
            _applying = false;
        }
    }

    private static bool HasState(PlayMakerFSM fsm, string name) => Array.Exists(fsm.FsmStates, s => s.Name == name);

    // =====================================================================================================
    // Salir
    // =====================================================================================================

    /// <summary>
    /// Todo cambio de sala pasa por aquí: si el jugador local sale de su sueño con una vuelta de tipo sueño y sin morir,
    /// los que siguen en el sueño salen con él.
    /// </summary>
    private void OnSceneTransition(GameManager.SceneLoadInfo info) {
        if (_applying || _session == null || !_session.CanSend || !InDream || _scene.Length == 0 || info == null ||
            !IsDreamVisualization(info.Visualization) || info.SceneName == _scene) {
            return;
        }

        // Solo al ganar: en un sueño con jefe y sin caer al vacío (la FSM que recoge al caballero que cae lo devuelve al
        // mundo) ni morir. Tras vencer al jefe, el juego saca al caballero con la salida de sueño de su FSM "Dream Nail"
        var executing = FsmExecutionStack.ExecutingFsm;
        var fell = executing != null && executing.GameObject != null &&
                   executing.GameObject.name.StartsWith("Dream Fall Catcher", StringComparison.Ordinal);
        if (!_bossSeen || fell) {
            Log.Info($"Saliendo del sueño {_scene} sin haber ganado: los compañeros siguen dentro");
            return;
        }

        // Morir en un sueño también despierta, pero cada uno por su cuenta
        var hero = HeroController.instance;
        if (hero == null || hero.cState.dead || hero.heroDeathPrefab != null && hero.heroDeathPrefab.activeSelf ||
            _revive != null && _revive.IsDowned) {
            return;
        }

        Log.Info($"Saliendo del sueño {_scene} hacia {info.SceneName}: los compañeros del sueño salen también");
        var writer = _session.Begin(DreamExit);
        writer.WriteUShort(_sceneHash);
        writer.WriteString(info.SceneName ?? string.Empty);
        writer.WriteString(info.EntryGateName ?? string.Empty);
        writer.WriteByte((byte) info.Visualization);
        writer.WriteFloat(info.EntryDelay);
        writer.WriteBool(info.PreventCameraFadeOut);
        writer.WriteBool(info.WaitForSceneTransitionCameraFade);
        _session.End();
    }

    private void OnDreamExit(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var target = reader.ReadString(128);
        var gate = reader.ReadString(128);
        var visualization = (GameManager.SceneLoadVisualizations) reader.ReadByte();
        var delay = reader.ReadFloat();
        var preventFade = reader.ReadBool();
        var waitFade = reader.ReadBool();
        var gm = GameManager.instance;
        var hero = HeroController.instance;
        if (sceneHash != _sceneHash || !InDream || gm == null || hero == null || gm.IsInSceneTransition ||
            hero.cState.dead || _revive != null && _revive.IsDowned || target.Length == 0) {
            return;
        }

        // Con el menú de pausa abierto, un cambio de sala lo deja colgado: se sale al quitarla
        if (gm.isPaused) {
            _pendingExit = (target, gate, visualization, delay, preventFade, waitFade);
            _pendingExitAt = 0f;
            Log.Info($"{from.Name} ganó el sueño y sale: se sale con él al quitar la pausa");
            return;
        }

        // El jefe del sueño ya murió también aquí: el juego de este PC saca al caballero por su cuenta, con su vuelta de
        // sueño (tendido y levantándose). Forzarla encima la pisaba: con cuatro jugadores, el aviso de otro llegaba mientras
        // el juego de este preparaba la suya y el caballero volvía de pie, sin poder moverse. Solo si no sale solo
        if (!EnemySync.BossInRoom) {
            _pendingExit = (target, gate, visualization, delay, preventFade, waitFade);
            _pendingExitAt = Time.unscaledTime + OwnExitWait;
            Log.Info($"{from.Name} ganó el sueño y sale; aquí el jefe también murió: se espera la salida de este PC");
            return;
        }

        ExitDream(from.Name, target, gate, visualization, delay, preventFade, waitFade);
    }

    private (string Target, string Gate, GameManager.SceneLoadVisualizations Visualization, float Delay, bool PreventFade,
        bool WaitFade)? _pendingExit;

    /// <summary>Cuándo se hace la salida pendiente (0: en cuanto se pueda).</summary>
    private float _pendingExitAt;

    /// <summary>Lo que se espera a que el juego de este PC saque al caballero del sueño antes de sacarlo el mod.</summary>
    private const float OwnExitWait = 8f;

    private void ExitDream(string who, string target, string gate, GameManager.SceneLoadVisualizations visualization,
        float delay, bool preventFade, bool waitFade) {
        var gm = GameManager.instance;
        var hero = HeroController.instance;
        Log.Info($"{who} ganó el sueño y sale: se sale con él");
        _applying = true;
        try {
            if (!LeaveDreamLikeTheGame(hero)) {
                // Sin la salida del juego a mano: el mismo cambio de sala que el compañero
                hero.RelinquishControl();
                ForcedTravelLeftovers.Mark();
                gm.BeginSceneTransition(new GameManager.SceneLoadInfo {
                    SceneName = PlayerData.instance.GetString("dreamReturnScene") is { Length: > 0 } back ? back : target,
                    EntryGateName = gate,
                    EntryDelay = delay,
                    Visualization = visualization,
                    PreventCameraFadeOut = preventFade,
                    WaitForSceneTransitionCameraFade = waitFade,
                    AlwaysUnloadUnusedAssets = false
                });
            }
        } finally {
            _applying = false;
        }
    }

    /// <summary>
    /// Sale del sueño como lo hace el juego: el estado "Leave Dream" de la FSM "Dream Nail" del caballero marca la vuelta
    /// de sueño (al llegar, el caballero queda tendido y se levanta al pulsar, y el fundido blanco se quita), y cambia a
    /// la sala de vuelta de este jugador por su puerta. Con un cambio de sala hecho a mano, sin esa marca, la pantalla se
    /// quedaba en blanco y el caballero sin control.
    /// </summary>
    private static bool LeaveDreamLikeTheGame(HeroController hero) {
        var dreamNail = PlayMakerFSM.FindFsmOnGameObject(hero.gameObject, "Dream Nail");
        if (dreamNail == null || !HasState(dreamNail, LeaveDreamState)) {
            return false;
        }

        var fsm = dreamNail.Fsm;
        FsmExecutionStack.PushFsm(fsm);
        try {
            fsm.SetState(LeaveDreamState);
            fsm.UpdateStateChanges();
        } finally {
            FsmExecutionStack.PopFsm();
        }

        return true;
    }

    private const string LeaveDreamState = "Leave Dream";

    /// <summary>Resumen en texto de su estado.</summary>
    public string Describe() {
        var text = new System.Text.StringBuilder($"en sueño={InDream} jefe visto={_bossSeen} jefe vivo={EnemySync.BossInRoom} sala={_scene} entradas={_entries.Count}");
        foreach (var entry in _entries) {
            if (entry.Fsm != null) {
                text.Append($" | {entry.Fsm.gameObject.name}/{entry.Fsm.FsmName} {entry.LastState} (reposo {entry.RestState ?? "-"}) → " +
                            $"{entry.Transition.sceneName.Value}");
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// Hace que la primera entrada de la sala reciba el golpe del aguijón onírico. Con
    /// <paramref name="activate"/>, si no hay ninguna encendida, enciende la primera (como hace el juego con la de la
    /// Radiancia al vencer al Hollow Knight con el Corazón del Vacío) sin golpearla: el golpe llega en la llamada
    /// siguiente.
    /// </summary>
    public bool TestDreamHit(bool activate) {
        foreach (var entry in _entries) {
            if (entry.Fsm != null && entry.Fsm.gameObject.activeInHierarchy) {
                // El aviso con el que sale de su reposo: "DREAM HIT" en casi todas, "NAIL HIT" en la del Hollow Knight
                var leave = entry.RestState != null ? LeaveEvent(entry) : string.Empty;
                entry.Fsm.SendEvent(leave.Length > 0 ? leave : "DREAM HIT");
                return true;
            }
        }

        if (!activate || _entries.Count == 0 || _entries[0].Fsm == null) {
            return false;
        }

        for (var t = _entries[0].Fsm.transform; t != null; t = t.parent) {
            t.gameObject.SetActive(true);
        }

        Log.Info($"Entrada encendida: {_entries[0].Fsm.gameObject.name}");
        return true;
    }
}
