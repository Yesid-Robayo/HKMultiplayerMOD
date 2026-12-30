using System;
using GlobalEnums;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Con «La pausa para el juego» en No (por defecto en coop), abrir la pausa durante una partida coop no para el tiempo en
/// ese PC: el juego pone el tiempo a 0 al pausar (<c>GameManager.SetPausedState</c>) y así, con el menú abierto, no llegaba
/// ningún golpe; pausar en mitad de un combate dejaba a salvo. El menú funciona igual, pero el mundo sigue moviéndose y el
/// caballero recibe daño real sin invulnerabilidad.
/// Si cae o muere con la pausa abierta, la pausa se cierra sola para no tapar la caída ni la pantalla de revivir.
/// Con la pausa o el chat abiertos el caballero se queda quieto, como en los menús del juego.
/// </summary>
internal static class PauseKeepsRunning {
    private static bool _hooked;

    /// <summary>
    /// Se pidió cerrar la pausa porque el caballero tocó una salida de la sala. Evita pedirlo dos veces (el juego volvería a
    /// pausar) y lo deja quieto del todo hasta que la pausa se cierra y la salida lo lleva a la sala siguiente.
    /// </summary>
    private static bool _closingForGate;

    /// <summary>Si falló una vez, no se vuelve a intentar (es cada paso de física: no llenar el registro).</summary>
    private static bool _fixedFailed;

    /// <summary>Si ahora la pausa no para el juego (hay partida coop y el anfitrión no lo cambió).</summary>
    private static bool Active => MultiplayerRunner.Instance?.Session != null && !HostSettings.Current.PauseStopsGame;

    public static void Install() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.GameManager.SetTimeScale_float += (orig, self, scale) => {
            orig(self, scale);
            if (!self.isPaused) {
                _closingForGate = false;
            } else if (scale <= 0f && Active) {
                TimeController.GenericTimeScale = 1f;
            }
        };

        // El juego guarda la dirección al pausar (para seguir al cerrar la pausa con la tecla pulsada) y no la pone a 0:
        // con el tiempo en marcha, el caballero se quedaba corriendo en el sitio. Al cerrar la pausa la recupera él solo
        // (UnPauseInput) si la tecla sigue pulsada.
        On.HeroController.Pause += (orig, self) => {
            orig(self);
            if (Active && !self.controlReqlinquished) {
                self.move_input = 0f;
                self.vertical_input = 0f;
            }
        };

        On.HeroController.FixedUpdate += (orig, self) => {
            orig(self);
            HoldStillWhilePaused(self);
        };

        On.TransitionPoint.OnTriggerEnter2D += (orig, self, heroCollider) => {
            ClosePauseAtGate(self, heroCollider);
            orig(self, heroCollider);
        };

        On.HeroController.Die += (orig, self) => {
            ClosePauseIfLive();
            return orig(self);
        };
    }

    /// <summary>
    /// Con la pausa o el chat abiertos el caballero no acepta teclas, y entonces el juego deja de fijar su velocidad
    /// (<c>Move</c> solo lo hace aceptando teclas): conservaba la que llevaba y seguía deslizándose, corriendo o en un dash,
    /// hasta chocar o salir de la sala. Los menús del juego lo evitan quitándole el control (<c>RelinquishControl</c>, que
    /// lo para); la pausa en coop, con el tiempo en marcha, y el chat no. Con el chat cruzaba la salida y cambiaba de sala
    /// escribiendo; con la pausa, como las salidas solo funcionan jugando, la cruzaba sin cambiar de sala y caía al vacío
    /// para siempre. Se para en seco a lo ancho (también el dash); si está en el aire, cae recto. No se toca si una escena o
    /// el coop lo mueven (sin mando), ni en una transición de sala.
    /// </summary>
    private static void HoldStillWhilePaused(HeroController hero) {
        if (_fixedFailed) {
            return;
        }

        try {
            var gm = GameManager.instance;
            if (gm == null || hero.controlReqlinquished || hero.cState.dead || hero.cState.transitioning) {
                return;
            }

            var paused = gm.isPaused && Active;
            var chatOpen = MultiplayerRunner.Instance?.Chat.IsOpen == true;
            if (!paused && !chatOpen) {
                return;
            }

            var body = hero.GetComponent<Rigidbody2D>();
            if (body == null) {
                return;
            }

            var velocity = body.velocity;
            if (_closingForGate) {
                body.velocity = Vector2.zero;
            } else if (velocity.x != 0f) {
                body.velocity = new Vector2(0f, velocity.y);
            }
        } catch (Exception e) {
            Log.Error($"Parar al caballero con la pausa o el chat abiertos: {e}");
            _fixedFailed = true;
        }
    }

    /// <summary>
    /// Si con la pausa abierta el caballero toca una salida (cayendo por un hueco, por ejemplo), la pausa se cierra sola: la
    /// salida solo funciona jugando y, si no, la cruzaba y caía al vacío. Al cerrarse, la salida (que lo sigue tocando
    /// porque se queda quieto) lo lleva a la sala siguiente.
    /// </summary>
    private static void ClosePauseAtGate(TransitionPoint gate, Collider2D heroCollider) {
        try {
            if (_closingForGate || gate == null || gate.isADoor || heroCollider == null || heroCollider.gameObject.layer != 9) {
                return;
            }

            var gm = GameManager.instance;
            var ui = UIManager.instance;
            if (gm == null || ui == null || !gm.isPaused || gm.gameState != GameState.PAUSED || !Active) {
                return;
            }

            Log.Info($"El caballero tocó la salida {gate.name} con la pausa abierta: se cierra la pausa");
            _closingForGate = true;
            ui.TogglePauseGame();
        } catch (Exception e) {
            Log.Error($"Cerrar la pausa en una salida: {e}");
        }
    }

    private static void ClosePauseIfLive() {
        var gm = GameManager.instance;
        var ui = UIManager.instance;
        if (gm == null || ui == null || !gm.isPaused || gm.gameState != GameState.PAUSED) {
            return;
        }

        if (!Active) {
            return;
        }

        ui.TogglePauseGame();
    }
}
