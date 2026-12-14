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

    private static string _origin;
    private static float _markedAt;
    private static bool _heroHidden;
    private static bool _hudOut;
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
        _origin = gm.sceneName;
        _markedAt = Time.unscaledTime;
        _controlSince = -1f;
        _timeout = ReturnTimeout;
    }

    /// <summary>Llamar justo antes de un cambio de sala que fuerza el mod.</summary>
    public static void Mark() {
        var hero = HeroController.instance;
        var gm = GameManager.instance;
        if (hero == null || gm == null) {
            return;
        }

        var mesh = hero.GetComponent<MeshRenderer>();
        _heroHidden = mesh != null && !mesh.enabled;
        _hudOut = UI.HudCanvas.GameHudHidden();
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
        var hero = HeroController.instance;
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

        _origin = null;
    }
}
