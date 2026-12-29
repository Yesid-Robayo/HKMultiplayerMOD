using System.Collections.Generic;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Elegir a quién se mira estando caído: izquierda y derecha pasan al compañero en pie anterior o siguiente, en la sala que
/// esté. Sin elegir, la cámara sigue al que asignó el host. El cuerpo no se mueve: lo pueden revivir igual.
/// </summary>
internal sealed partial class Revive {
    /// <summary>A quién eligió mirar (0: al que asignó el host).</summary>
    private ushort _chosen;

    private readonly List<PartyState.Member> _watchable = new();

    /// <summary>Los compañeros en pie a los que se puede seguir, por orden de llegada a la partida.</summary>
    private List<PartyState.Member> Watchable() {
        _watchable.Clear();
        if (_party == null) {
            return _watchable;
        }

        foreach (var member in _party.Members) {
            if (CanWatch(member)) {
                _watchable.Add(member);
            }
        }

        _watchable.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return _watchable;
    }

    private bool CanWatch(PartyState.Member member) =>
        member?.Player != null && !member.Player.IsLocal &&
        member.Status is not (PlayerStatus.Downed or PlayerStatus.Joining) && CanFollow(member.Player.Scene, _bodyScene);

    /// <summary>A quién sigue la cámara del caído: al elegido mientras se le pueda seguir; si no, al que asignó el host.</summary>
    private PartyState.Member Watched() {
        if (_chosen != 0) {
            var chosen = _party?.Get(_chosen);
            if (CanWatch(chosen)) {
                return chosen;
            }

            _chosen = 0;
        }

        var local = _party?.Local;
        return local != null ? _party.Get(local.Partner) : null;
    }

    /// <summary>Lee izquierda y derecha y cambia de compañero.</summary>
    private void ReadWatchInput() {
        var gm = GameManager.instance;
        var actions = InputHandler.Instance != null ? InputHandler.Instance.inputActions : null;
        if (actions == null || gm == null || gm.isPaused || gm.IsInSceneTransition || _travelTarget != null) {
            return;
        }

        var step = actions.right.WasPressed ? 1 : actions.left.WasPressed ? -1 : 0;
        if (step == 0) {
            return;
        }

        var list = Watchable();
        if (list.Count < 2) {
            return;
        }

        var index = list.IndexOf(Watched());
        var next = list[index < 0 ? 0 : (index + step + list.Count) % list.Count];
        _chosen = next.Id;
        // Si está en otra sala, se va ya (sin esperar entre viaje y viaje)
        _travelStartedAt = -100f;
        Log.Info($"Caído: elige mirar a {next.Name}");
    }

    private void UpdateWatchHint(bool watching) {
        var watched = watching ? Watched() : null;
        var key = watched != null && Watchable().Count > 1 ? watched.Id : 0;
        if (key == _watchHintKey) {
            return;
        }

        _watchHintKey = key;
        _watchHint.gameObject.SetActive(key != 0);
        if (key != 0) {
            _watchHint.text = Lang.F("Viendo a {0}. Izquierda o derecha: ver a otro",
                "Watching {0}. Left or right: watch someone else", watched.Name);
        }
    }
}
