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

    private static string _scene;
    private static bool _station;
    private static bool _inside;
    private static float _nextCheck;
    private static PlayMakerFSM _tram;
    private static Talker[] _talkers = { };
    private static float _waitingSince = -1f;

    /// <summary>Cada frame.</summary>
    public static void Update(string scene) {
        if (scene != _scene) {
            _scene = scene;
            _station = System.Array.IndexOf(Stations, scene) >= 0;
            _inside = System.Array.IndexOf(Insides, scene) >= 0;
            _tram = null;
            _waitingSince = -1f;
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

        if (now < _nextCheck) {
            return;
        }

        _nextCheck = now + CheckInterval;

        if (_station) {
            HideCalledBox();
            CheckStation(stuck, now);
        } else {
            CheckInside(stuck, now);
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

    private static PlayMakerFSM Find(string path, string fsmName) {
        var go = GameObject.Find(path);
        return go != null ? PlayMakerFSM.FindFsmOnGameObject(go, fsmName) : null;
    }
}
