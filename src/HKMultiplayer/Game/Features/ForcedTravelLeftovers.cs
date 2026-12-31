using System;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Lo que queda de la sala anterior cuando el mod lleva al jugador a otra a mitad de algo (ir con el anfitrión, entrar
/// juntos a un sueño o a un Panteón, una cinemática compartida, revivir lejos). Algunas cosas de una sala ocultan al
/// caballero o sacan el HUD y solo lo devuelven ellas al terminar: p. ej. la trampa del banco de la Aldea Distante lo
/// cambia por uno envuelto en telaraña. Si la sala desaparece antes, el jugador llegaba invisible y sin HUD.
/// <para>
/// Justo antes de cada viaje forzado se apunta si el caballero estaba oculto o el HUD fuera. Al llegar, cuando el
/// caballero ya tiene el control y lo mantiene un momento, lo que siga igual se devuelve. Los cambios de sala del propio
/// juego no se tocan: hay salas que esconden el HUD a propósito.
/// </para>
/// </summary>
internal static class ForcedTravelLeftovers {
    /// <summary>Segundos con el control antes de reparar: la sala nueva puede estar devolviéndolo ella misma.</summary>
    private const float SettleTime = 1f;

    /// <summary>Si el viaje no llega en este tiempo, lo apuntado se olvida.</summary>
    private const float Timeout = 40f;

    /// <summary>Lo mismo para la vuelta de una revancha: el jugador puede tardar en levantarse.</summary>
    private const float ReturnTimeout = 300f;

    /// <summary>Lo que el cuerpo del Hollow Knight pone en la FSM de hechizos del caballero, y sus estados sin salida.</summary>
    private static readonly string[] EndingFocusVariables = { "Dream Focus", "Dream End", "Is In Dream Focus" };

    private static readonly string[] EndingFocusStates = { "Focus D", "Focus Cancel D", "Keep Focus", "Dream Focus End" };

    private static string _origin;
    private static float _markedAt;
    private static bool _heroHidden;
    private static bool _hudOut;
    private static bool _ending;
    private static float _controlSince = -1f;
    private static float _timeout = Timeout;

    /// <summary>
    /// Llamar justo antes de volver de la sala de un jefe del Salón de los Dioses a una sala normal («Repetir jefe»): la
    /// sala del jefe saca el HUD al acabar el combate y solo lo devuelve la puerta de la estatua del Salón, que no existe
    /// en la sala original. El caballero se queda tumbado hasta que el jugador pulsa un botón, así que se espera más.
    /// </summary>
    public static void MarkHudReturn() {
        var gm = GameManager.instance;
        if (gm == null) {
            return;
        }

        _heroHidden = false;
        _hudOut = true;
        _ending = false;
        _origin = gm.sceneName;
        _markedAt = Time.unscaledTime;
        _controlSince = -1f;
        _timeout = ReturnTimeout;
    }

    /// <summary>
    /// Llamar justo antes de volver al banco tras un final. En el juego se pasa por el menú, que hace un caballero y un HUD
    /// nuevos; aquí siguen siendo los mismos, y los finales sacan el HUD, esconden al caballero y (el cuerpo del Hollow
    /// Knight) le cambian el Focus por el que absorbe el vacío, que no se suelta: ninguno veía su vida y el primer Focus
    /// dejaba al caballero quieto para siempre.
    /// </summary>
    public static void MarkEndingReturn() {
        MarkHudReturn();
        _heroHidden = true;
        _ending = _origin != null;
        if (_ending) {
            ReleaseEndingFocus();
        }
    }

    /// <summary>El Focus vuelve a ser el de siempre; si el caballero se quedó en el del final, lo suelta.</summary>
    private static void ReleaseEndingFocus() {
        var hero = Knight.Instance;
        var spells = hero != null ? PlayMakerFSM.FindFsmOnGameObject(hero.gameObject, "Spell Control") : null;
        if (spells == null) {
            return;
        }

        var changed = false;
        foreach (var name in EndingFocusVariables) {
            var variable = spells.FsmVariables.FindFsmBool(name);
            if (variable != null && variable.Value) {
                variable.Value = false;
                changed = true;
            }
        }

        var state = spells.ActiveStateName;
        if (Array.IndexOf(EndingFocusStates, state) >= 0) {
            // Como al cambiar de sala: cancela lo que estuviera haciendo y vuelve a esperar el botón
            spells.SendEvent("LEAVING SCENE");
            changed = true;
        }

        if (changed) {
            Log.Info($"El Focus del final se quita ({state} → {spells.ActiveStateName})");
        }
    }

    /// <summary>Llamar justo antes de un cambio de sala que fuerza el mod.</summary>
    public static void Mark() {
        var hero = Knight.Instance;
        var gm = GameManager.instance;
        if (hero == null || gm == null) {
            return;
        }

        var mesh = hero.GetComponent<MeshRenderer>();
        _heroHidden = mesh != null && !mesh.enabled;
        _hudOut = UI.HudCanvas.GameHudHidden();
        _ending = false;
        _origin = _heroHidden || _hudOut ? gm.sceneName : null;
        _markedAt = Time.unscaledTime;
        _controlSince = -1f;
        _timeout = Timeout;
        if (_origin != null) {
            Log.Info($"Viaje forzado desde {_origin} con el caballero {(_heroHidden ? "oculto" : "visible")} y el HUD " +
                $"{(_hudOut ? "fuera" : "dentro")}: se revisa al llegar");
        }
    }

    /// <summary>Cada frame. <paramref name="localDown"/>: el jugador local está caído (su cuerpo lo maneja otra parte).</summary>
    public static void Update(string scene, bool localDown) {
        if (_origin == null) {
            return;
        }

        var now = Time.unscaledTime;
        if (now - _markedAt > _timeout) {
            _origin = null;
            return;
        }

        var gm = GameManager.instance;
        var hero = Knight.Instance;
        if (scene == _origin || gm == null || hero == null || gm.IsInSceneTransition ||
            gm.gameState != GlobalEnums.GameState.PLAYING || localDown || !hero.acceptingInput || hero.controlReqlinquished ||
            hero.cState.dead || hero.cState.transitioning) {
            _controlSince = -1f;
            return;
        }

        if (_controlSince < 0f) {
            _controlSince = now;
        }

        if (now - _controlSince < SettleTime) {
            return;
        }

        if (_ending) {
            // Otra vez al llegar: lo que se puso durante la cinemática también se quita
            ReleaseEndingFocus();
        }

        var mesh = hero.GetComponent<MeshRenderer>();
        if (_heroHidden && mesh != null && !mesh.enabled) {
            mesh.enabled = true;
            Log.Warn($"El caballero llegó a {scene} oculto por algo de {_origin}: se vuelve a mostrar");
        }

        if (_hudOut && UI.HudCanvas.GameHudHidden()) {
            var canvas = GameCameras.instance != null ? GameCameras.instance.hudCanvas : null;
            if (canvas != null) {
                // Como hace el juego al bajar un cuadro de diálogo: IN a todas las FSM del HUD
                foreach (var fsm in canvas.GetComponents<PlayMakerFSM>()) {
                    fsm.SendEvent("IN");
                }

                Log.Warn($"El HUD llegó a {scene} fuera por algo de {_origin}: se vuelve a mostrar");
            }
        }

        if (_ending && UI.HudCanvas.BringBackMisplacedGameHud()) {
            Log.Info($"El HUD seguía fuera de la pantalla en {scene} tras {_origin}: vuelve a su sitio");
        }

        _origin = null;
    }
}
