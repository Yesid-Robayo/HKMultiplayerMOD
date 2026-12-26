using System.Collections.Generic;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// La llegada a la sala de un jefe del Hogar de los Dioses: el caballero sale del sueño con una animación aparte y el de
/// verdad está oculto y sin control hasta que acaba. El juego lo consigue con <c>EnterWithoutInput</c>, que pone la puerta
/// del Panteón al que la abre; a los compañeros los lleva el mod y no la tenían, así que a media animación podían andar
/// siendo invisibles. Y como el jefe ya puede estar peleando con quien cargó antes, sus golpes les llegaban sin ver nada.
/// Con partida compartida, mientras dura la llegada no se aceptan órdenes ni se recibe daño.
/// </summary>
internal static class ArrivalGuard {
    /// <summary>Lo que dura como mucho (la llegada son unos 3 s): si algo la dejara a medias, el caballero vuelve a contar.</summary>
    private const float MaxSeconds = 12f;

    /// <summary>Estados de «Dream Entry» en los que aún no empezó o ya devolvió el control.</summary>
    private static readonly HashSet<string> IdleStates = new() { "", "Pause", "Door Entry", "Return Control" };

    private static bool _hooked;
    private static BossSceneController _controller;
    private static PlayMakerFSM _entry;
    private static float _since = -1f;
    private static bool _noted;

    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.HeroController.FinishedEnteringScene += (orig, self, setHazardMarker, preventRunBob) => {
            if (Running) {
                self.enterWithoutInput = true;
            }

            orig(self, setHazardMarker, preventRunBob);
        };

        On.HeroController.TakeDamage += (orig, self, source, side, amount, hazard) => {
            if (Running) {
                if (!_noted) {
                    _noted = true;
                    Log.Info($"Golpe de {(source != null ? source.name : "?")} durante la llegada a la sala: no cuenta");
                }

                return;
            }

            orig(self, source, side, amount, hazard);
        };
    }

    private static bool Running {
        get {
            var controller = BossSceneController.Instance;
            if (controller == null || MultiplayerRunner.Instance?.Session == null) {
                _since = -1f;
                return false;
            }

            if (controller != _controller) {
                _controller = controller;
                _entry = null;
                _since = -1f;
                _noted = false;
                var entry = controller.transform.Find("Dream Entry");
                if (entry != null) {
                    _entry = entry.GetComponent<PlayMakerFSM>();
                }
            }

            if (_entry == null || !_entry.isActiveAndEnabled || IdleStates.Contains(_entry.ActiveStateName ?? string.Empty)) {
                _since = -1f;
                return false;
            }

            if (_since < 0f) {
                _since = Time.unscaledTime;
            }

            return Time.unscaledTime - _since < MaxSeconds;
        }
    }
}
