using HKMultiplayer.Game.Scene;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// El caballero que se queda sin control al usar el tranvía después de un compañero.
/// <para>
/// El llamador de cada estación (<c>Tram Call Box</c>, en <c>Crossroads_46/46b</c> y <c>Abyss_03/03_b/03_c</c>) y las
/// consolas de dentro (<c>Tram Console L/R/Inspect Region</c>, en <c>Room_Tram</c> y <c>Room_Tram_RG</c>) tienen dos FSM: el
/// cartel de inspeccionar (<c>npc_control</c>), que al pulsar arriba le quita el control al caballero y manda CONVO START, y
/// la conversación (<c>Conversation Control</c> en el llamador, <c>Control</c> en la consola), que pregunta, llama al tranvía
/// o lo mueve y al final devuelve el control. La conversación se comparte: en los demás PCs sigue los pasos del que la usó
/// y se queda en su último estado (el llamador, en <c>Tram Called</c>, que ya no atiende nada). El cartel no se comparte:
/// en el PC del compañero seguía ofreciendo inspeccionar. Al usarlo, su CONVO START no lo atendía nadie y el caballero se
/// quedaba quieto para siempre, sin poder hacer nada más que cerrar el juego, mientras el otro seguía jugando (reporte de
/// un jugador, 02/12/2026: «usé la máquina del tranvía después que mi amigo y se bloqueó todo en mi lado»).
/// </para>
/// <para>
/// Red de seguridad, solo con el caballero de este PC sin control:
/// <list type="bullet">
/// <item>Si el cartel pidió la conversación y ella no se movió en ese frame (en el juego pasa a preguntar en el mismo
/// frame), el aviso se perdió: un momento después se le manda CONVO END al cartel, que devuelve el control como al acabar
/// una charla. En el llamador con el tranvía ya llamado, además se apaga su zona de inspeccionar, como hace el juego al
/// llegar con el tranvía en la estación (<c>Tram Here</c>).</item>
/// <item>Si el llamador espera la llegada (<c>Stop Shake</c>) con el tranvía ya en la estación, o una consola espera el
/// viaje (<c>Send Event</c>) con el tranvía de dentro parado, se le manda el TRAM ARRIVE que habría avisado el tranvía.</item>
/// </list>
/// </para>
/// <para>
/// El tranvía que se va o llega sin que este jugador vaya en él. En el juego nunca se está en una estación cuando el
/// tranvía se va, ni dentro cuando lo llaman desde otra: la estación y el interior solo leen dónde está al cargar la sala.
/// En coop sí pasa (un compañero se va en él, o lo llama desde otra estación). Cada PC compara dónde dice la partida que
/// está el tranvía con lo que enseña su sala: si se fue, cierra la puerta, se lo lleva y el llamador vuelve a ofrecerse;
/// si llegó a esta estación, lo trae; si este jugador está dentro y lo llaman, hace el viaje. Lo mueve un solo PC (el que
/// lleva el tranvía); los demás lo copian.
/// </para>
/// </summary>
internal static class TramWaits {
    private const float CheckInterval = 0.25f;

    /// <summary>Tiempo con la conversación perdida antes de devolver el control (por si llega tarde de otro PC).</summary>
    private const float LostConvoGrace = 0.5f;

    /// <summary>Margen antes de soltar el llamador: si el aviso de verdad está por llegar, que llegue él.</summary>
    private const float StationGrace = 0.5f;

    /// <summary>
    /// Margen antes de soltar una consola: en el viaje normal el tranvía deja <c>Idle</c> en el mismo frame del TRAM MOVE, y
    /// al acabar el de otro PC pasa por varios estados hasta volver a <c>Idle</c>.
    /// </summary>
    private const float ConsoleGrace = 1.5f;

    private const string ArriveEvent = "TRAM ARRIVE";
    private const string ConvoEndEvent = "CONVO END";
    private const string PromptFsm = "npc_control";
    private const string PromptWaiting = "Convo Start";
    private const string CallBoxName = "Tram Call Box";
    private const string CallBoxFsm = "Conversation Control";
    private const string CallBoxWaiting = "Stop Shake";
    private const string CallBoxCalled = "Tram Called";
    private const string StationTramName = "Tram Main";
    private const string StationTramFsm = "Tram Control";
    private const string InsideTramName = "Tram Control";
    private const string InsideTramFsm = "Control";
    private const string InsideTramIdle = "Idle";
    private const string ConsoleFsm = "Control";
    private const string ConsoleWaiting = "Send Event";

    private static readonly string[] Stations = { "Crossroads_46", "Crossroads_46b", "Abyss_03", "Abyss_03_b", "Abyss_03_c" };
    private static readonly string[] Insides = { "Room_Tram", "Room_Tram_RG" };
    private static readonly string[] ConsolePaths = { "Tram Console L/Inspect Region", "Tram Console R/Inspect Region" };

    /// <summary>Estados del tranvía de la estación en los que está en ella (cerrado, abierto o abriendo la puerta).</summary>
    private static readonly string[] TramHereStates = { "Closed", "Opened", "Door Open", "Arrived" };

    /// <summary>Un objeto con cartel de inspeccionar y conversación (el llamador o una consola).</summary>
    private sealed class Talker {
        public string Path;
        public string ConvoFsm;
        public PlayMakerFSM Prompt;
        public PlayMakerFSM Convo;

        /// <summary>Estado de la conversación en el frame anterior.</summary>
        public string LastConvoState;

        /// <summary>El cartel ya estaba pidiendo la conversación en el frame anterior.</summary>
        public bool WasAsking;

        /// <summary>Desde cuándo el cartel espera una conversación que no empezó (-1: no la espera).</summary>
        public float LostSince = -1f;
    }

    /// <summary>Tiempo con el tranvía en la estación y la partida diciendo que se fue antes de llevárselo.</summary>
    private const float DepartGrace = 1.5f;

    /// <summary>
    /// Tiempo con la partida diciendo que el tranvía está en esta estación antes de traerlo: la estación cambia al empezar el
    /// viaje (unos 9 s) y la llegada dura 5,4 s, así llega más o menos cuando acaba.
    /// </summary>
    private const float ArriveDelay = 3.5f;

    /// <summary>Tiempo con el tranvía de dentro parado y en otra estación que la de la partida antes de hacer el viaje.</summary>
    private const float InsideGrace = 1.5f;

    /// <summary>Lo que se mueve la puerta del tranvía al abrirse (<c>Door Open</c>).</summary>
    private const float DoorShift = 3.47f;

    private const float DoorTime = 0.6f;
    private const float DepartTime = 4f;

    /// <summary>Lo que se aparta el tranvía de la estación (<c>Set Left</c>, <c>Set Right</c>).</summary>
    private const float DepartDistance = 40f;

    private const string CallTramEvent = "CALL TRAM";
    private const string TramAwayState = "Away";
    private const string CallBoxAway = "Tram Away";
    private const string CallBoxHere = "Tram Here";

    private static string _scene;
    private static bool _station;
    private static bool _inside;
    private static float _nextCheck;
    private static PlayMakerFSM _tram;
    private static Talker[] _talkers = { };
    private static float _waitingSince = -1f;

    /// <summary>Desde cuándo la estación no enseña lo que dice la partida (-1: la enseña).</summary>
    private static float _mismatchSince = -1f;

    /// <summary>Desde cuándo el tranvía de dentro está parado en otra estación que la de la partida.</summary>
    private static float _insideSince = -1f;

    /// <summary>Este PC ya hizo la salida del tranvía de la estación: no se repite hasta que se vaya del todo.</summary>
    private static bool _departed;

    private static float _departStart = -1f;
    private static bool _departDriving;
    private static float _departDir;
    private static Vector3 _departFrom;
    private static Transform _door;
    private static Vector3 _doorFrom;

    /// <summary>Cada frame.</summary>
    public static void Update(string scene) {
        if (scene != _scene) {
            _scene = scene;
            _station = System.Array.IndexOf(Stations, scene) >= 0;
            _inside = System.Array.IndexOf(Insides, scene) >= 0;
            _tram = null;
            _waitingSince = -1f;
            _mismatchSince = -1f;
            _insideSince = -1f;
            _departed = false;
            _departStart = -1f;
            _door = null;
            _talkers = _station ? new[] { NewTalker(CallBoxName, CallBoxFsm) }
                : _inside ? new[] { NewTalker(ConsolePaths[0], ConsoleFsm), NewTalker(ConsolePaths[1], ConsoleFsm) }
                : new Talker[0];
        }

        if (!_station && !_inside) {
            return;
        }

        // Cada frame: el aviso perdido se reconoce porque la conversación no se movió en el frame en que se pidió
        var now = Time.unscaledTime;
        var hero = HeroController.instance;
        var stuck = hero != null && hero.controlReqlinquished;
        foreach (var talker in _talkers) {
            CheckLostConvo(talker, stuck, now);
        }

        if (_departStart >= 0f) {
            AnimateDeparture(now);
        }

        if (now < _nextCheck) {
            return;
        }

        _nextCheck = now + CheckInterval;

        if (_station) {
            HideCalledBox();
            CheckStation(stuck, now);
            ReconcileStation(stuck, now);
        } else {
            CheckInside(stuck, now);
            ReconcileInside(now);
        }
    }

    private static Talker NewTalker(string path, string convoFsm) => new() { Path = path, ConvoFsm = convoFsm };

    /// <summary>El cartel pidió la conversación y no empezó: se devuelve el control como al acabar una charla.</summary>
    private static void CheckLostConvo(Talker talker, bool stuck, float now) {
        if (talker.Prompt == null || talker.Convo == null) {
            talker.Prompt = Find(talker.Path, PromptFsm);
            talker.Convo = Find(talker.Path, talker.ConvoFsm);
            talker.LastConvoState = null;
            talker.LostSince = -1f;
            if (talker.Prompt == null || talker.Convo == null) {
                return;
            }

            // Ya pidiéndola al encontrarlo: no se sabe cómo empezó (el caballero que llamó al tranvía en este PC se queda en
            // Convo Start para siempre, con el control devuelto)
            talker.WasAsking = talker.Prompt.ActiveStateName == PromptWaiting;
        }

        var convoState = talker.Convo.ActiveStateName;
        var asking = talker.Prompt.ActiveStateName == PromptWaiting;
        if (asking && !talker.WasAsking && talker.LastConvoState != null && convoState == talker.LastConvoState) {
            talker.LostSince = now;
        } else if (!asking) {
            talker.LostSince = -1f;
        }

        talker.WasAsking = asking;
        talker.LastConvoState = convoState;
        if (talker.LostSince < 0f || now - talker.LostSince < LostConvoGrace) {
            return;
        }

        talker.LostSince = -1f;
        if (!stuck) {
            return;
        }

        Log.Warn($"{_scene}: {talker.Path} no empezó la conversación (estaba en {convoState}, la lleva otro jugador): se le " +
            "devuelve el control al caballero");
        talker.Prompt.SendEvent(ConvoEndEvent);
    }

    /// <summary>
    /// El llamador con el tranvía ya llamado deja de ofrecer inspeccionar, como en <c>Tram Here</c>. En el PC que lo llamó
    /// el cartel ya no lo ofrece (se queda en Convo Start), pero en el del compañero sí.
    /// </summary>
    private static void HideCalledBox() {
        var box = _talkers.Length > 0 ? _talkers[0].Convo : null;
        if (box == null || box.ActiveStateName != CallBoxCalled) {
            return;
        }

        var collider = box.GetComponent<Collider2D>();
        if (collider != null && collider.enabled) {
            collider.enabled = false;
            Log.Info($"{_scene}: el tranvía ya está llamado, el llamador deja de ofrecer inspeccionar");
        }
    }

    private static void CheckStation(bool stuck, float now) {
        var callBox = _talkers.Length > 0 ? _talkers[0].Convo : null;
        if (_tram == null) {
            _tram = Find(StationTramName, StationTramFsm);
        }

        if (!stuck || callBox == null || _tram == null || callBox.ActiveStateName != CallBoxWaiting ||
            System.Array.IndexOf(TramHereStates, _tram.ActiveStateName) < 0) {
            _waitingSince = -1f;
            return;
        }

        if (_waitingSince < 0f) {
            _waitingSince = now;
        }

        if (now - _waitingSince < StationGrace) {
            return;
        }

        _waitingSince = -1f;
        Log.Warn($"{_scene}: el llamador esperaba un tranvía que ya estaba en la estación ({_tram.ActiveStateName}): se " +
            "le avisa la llegada y el caballero recupera el control");
        callBox.SendEvent(ArriveEvent);
    }

    private static void CheckInside(bool stuck, float now) {
        if (_tram == null) {
            _tram = Find(InsideTramName, InsideTramFsm);
        }

        PlayMakerFSM waiting = null;
        foreach (var talker in _talkers) {
            if (talker.Convo != null && talker.Convo.ActiveStateName == ConsoleWaiting) {
                waiting = talker.Convo;
            }
        }

        if (!stuck || waiting == null || _tram == null || _tram.ActiveStateName != InsideTramIdle) {
            _waitingSince = -1f;
            return;
        }

        if (_waitingSince < 0f) {
            _waitingSince = now;
        }

        if (now - _waitingSince < ConsoleGrace) {
            return;
        }

        _waitingSince = -1f;
        Log.Warn($"{_scene}: la consola {waiting.transform.parent?.name} esperaba un viaje que el tranvía no hizo (iba en " +
            "el de otro jugador): se le avisa la llegada y el caballero recupera el control");
        waiting.SendEvent(ArriveEvent);
    }

    /// <summary>La estación enseña el tranvía donde dice la partida, y su llamador lo ofrece si no está.</summary>
    private static void ReconcileStation(bool stuck, float now) {
        var box = _talkers.Length > 0 ? _talkers[0] : null;
        if (_tram == null || box?.Convo == null || PlayerData.instance == null) {
            return;
        }

        var pdName = _tram.FsmVariables.FindFsmString("PD Position Int")?.Value;
        var station = _tram.FsmVariables.FindFsmInt("Station Position");
        if (string.IsNullOrEmpty(pdName) || station == null) {
            return;
        }

        var position = PlayerData.instance.GetInt(pdName);
        var here = position == station.Value;
        var tramState = _tram.ActiveStateName;
        var tramHere = System.Array.IndexOf(TramHereStates, tramState) >= 0;
        var tramAway = tramState == TramAwayState;
        var boxState = box.Convo.ActiveStateName;
        // Alguien está usando el llamador (preguntando o llamando): su llamada manda
        var calling = boxState != CallBoxAway && boxState != CallBoxHere && boxState != CallBoxCalled;
        if (!tramHere) {
            _departed = false;
        }

        ReconcileCallBox(box, here, tramHere, tramAway, boxState, stuck);

        var depart = !here && tramHere && !calling && !_departed;
        var arrive = here && tramAway && !calling;
        if (!depart && !arrive) {
            _mismatchSince = -1f;
            return;
        }

        if (_mismatchSince < 0f) {
            _mismatchSince = now;
        }

        if (now - _mismatchSince < (depart ? DepartGrace : ArriveDelay)) {
            return;
        }

        _mismatchSince = -1f;
        if (depart) {
            StartDeparture(position > station.Value ? 1f : -1f, tramState, now);
        } else if (FsmStateSync.RunsHere(_tram)) {
            Log.Info($"{_scene}: el tranvía viene a esta estación (lo llevó aquí otro jugador)");
            var tram = _tram;
            FsmStateSync.DriveHere(tram, "el tranvía llega a esta estación", () => tram.SendEvent(CallTramEvent));
        }
    }

    /// <summary>
    /// El llamador de este PC según dónde está el tranvía: lo ofrece si se fue (y el cartel del que lo llamó, que se queda
    /// esperando para siempre, vuelve a ofrecerlo) y deja de ofrecerlo si llegó.
    /// </summary>
    private static void ReconcileCallBox(Talker box, bool here, bool tramHere, bool tramAway, string boxState, bool stuck) {
        var convo = box.Convo;
        if (!here && tramAway && (boxState == CallBoxHere || boxState == CallBoxCalled)) {
            Log.Info($"{_scene}: el tranvía se fue, el llamador vuelve a ofrecerse");
            FsmStateSync.DriveHere(convo, "el tranvía se fue", () => convo.SetState(CallBoxAway));
            boxState = convo.ActiveStateName;
        }

        if (here && tramHere && boxState == CallBoxAway) {
            FsmStateSync.DriveHere(convo, "el tranvía está en la estación", () => convo.SetState(CallBoxHere));
            return;
        }

        if (here || boxState != CallBoxAway) {
            return;
        }

        var collider = convo.GetComponent<Collider2D>();
        if (collider != null && !collider.enabled) {
            collider.enabled = true;
        }

        if (!stuck && box.Prompt != null && box.Prompt.ActiveStateName == PromptWaiting) {
            box.Prompt.SendEvent(ConvoEndEvent);
        }
    }

    /// <summary>
    /// El tranvía se va de la estación: la puerta se cierra en cada PC, y el que lo lleva lo aparta hacia donde se fue y lo
    /// deja como el juego al cargar la sala sin él (<c>Set Left</c>/<c>Set Right</c>, y de ahí <c>Away</c>).
    /// </summary>
    private static void StartDeparture(float direction, string tramState, float now) {
        _departed = true;
        _departStart = now;
        _departDir = direction;
        _departFrom = _tram.transform.position;
        _departDriving = FsmStateSync.RunsHere(_tram);
        // La puerta solo está abierta si se abrió (cerrado: sin pase, nunca se abrió)
        _door = tramState != "Closed" ? _tram.transform.Find("Door") : null;
        if (_door != null) {
            _doorFrom = _door.position;
        }

        // Nadie entra en un tranvía que se va
        var region = _tram.transform.Find("door_tram");
        if (region != null) {
            region.gameObject.SetActive(false);
        }

        if (_departDriving) {
            FsmStateSync.DriveHere(_tram, "el tranvía se va de la estación", () => { });
        }

        Log.Info($"{_scene}: el tranvía se va de la estación (se lo llevó otro jugador)" +
            (_departDriving ? "" : "; lo mueve otro PC de la sala"));
    }

    private static void AnimateDeparture(float now) {
        if (_tram == null) {
            _departStart = -1f;
            return;
        }

        var t = now - _departStart;
        if (_door != null) {
            var k = Mathf.Clamp01(t / DoorTime);
            _door.position = _doorFrom + new Vector3(DoorShift * (1f - (1f - k) * (1f - k)), 0f, 0f);
        }

        if (!_departDriving) {
            if (t >= DoorTime) {
                _departStart = -1f;
            }

            return;
        }

        var move = Mathf.Clamp01((t - DoorTime) / DepartTime);
        if (t >= DoorTime) {
            _tram.transform.position = _departFrom + new Vector3(_departDir * DepartDistance * move * move * move, 0f, 0f);
        }

        if (move < 1f) {
            return;
        }

        // Como al cargar la sala con el tranvía en otra estación: desde su sitio, apartado por arriba y esperando la llamada
        _departStart = -1f;
        _tram.transform.position = _departFrom;
        var tram = _tram;
        var state = _departDir > 0f ? "Set Right" : "Set Left";
        FsmStateSync.DriveHere(tram, "el tranvía se fue", () => tram.SetState(state));
    }

    /// <summary>
    /// Dentro del tranvía, parado en otra estación que la de la partida (lo llamaron desde una estación con este jugador
    /// dentro): hace el viaje, como si lo hubiera pedido su consola, y al llegar la puerta lleva a la estación nueva.
    /// </summary>
    private static void ReconcileInside(float now) {
        if (_tram == null || PlayerData.instance == null) {
            return;
        }

        var pdName = _scene == "Room_Tram" ? "tramLowerPosition" : "tramRestingGroundsPosition";
        var position = PlayerData.instance.GetInt(pdName);
        var shown = _tram.FsmVariables.FindFsmInt("Tram Position");
        if (_tram.ActiveStateName != InsideTramIdle || shown == null || shown.Value == position ||
            !FsmStateSync.RunsHere(_tram)) {
            _insideSince = -1f;
            return;
        }

        if (_insideSince < 0f) {
            _insideSince = now;
        }

        if (now - _insideSince < InsideGrace) {
            return;
        }

        _insideSince = -1f;
        Log.Info($"{_scene}: el tranvía va a la estación {position} (lo llamó otro jugador): se hace el viaje");
        var tram = _tram;
        var vector = tram.FsmVariables.FindFsmVector3("BG Tween Vector");
        var forward = position > shown.Value;
        FsmStateSync.DriveHere(tram, "lo llamaron desde una estación", () => {
            // Como Set R/Set L, sin cambiar la estación (ya cambió)
            if (vector != null) {
                vector.Value = new Vector3(forward ? -30f : 30f, 0f, 0f);
            }

            tram.SetState("Shake");
        });
    }

    private static PlayMakerFSM Find(string path, string fsmName) {
        var go = GameObject.Find(path);
        return go != null ? PlayMakerFSM.FindFsmOnGameObject(go, fsmName) : null;
    }
}
