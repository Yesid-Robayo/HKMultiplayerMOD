using System;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Cadáveres que deciden algo del combate. El de una medusa (también las que saca Uumuu) sale despedido y, según lo que
/// toque, explota (si toca al jefe, le quita el escudo) o suelta una medusa pequeña que persigue al caballero. Cada PC
/// hacía el suyo con su física: en uno golpeaba al jefe y en el otro caía y soltaba otra medusa, que además nadie movía
/// hasta pasados unos segundos (se quedaba quieta en el aire y luego arrancaba). Ahora lo decide el cadáver del PC que
/// movía a la medusa: en los demás la sigue, y lo que suelta llega como copia.
/// </summary>
internal sealed partial class EnemySync {
    /// <summary>Nombre del cadáver y de su FSM (los de la sala llevan detrás «(Clone)»).</summary>
    private const string DecidingCorpseName = "Corpse Jellyfish";

    private const string DecidingCorpseFsm = "corpse";

    /// <summary>El cadáver de la copia está haciendo lo que decidió el original (ver <see cref="HoldCorpse"/>).</summary>
    private static bool _corpseOrder;

    private static bool IsDecidingCorpse(PlayMakerFSM fsm) =>
        fsm != null && fsm.FsmName == DecidingCorpseFsm &&
        fsm.gameObject.name.StartsWith(DecidingCorpseName, StringComparison.Ordinal) &&
        !fsm.gameObject.name.StartsWith(DecidingCorpseName + " Baby", StringComparison.Ordinal);

    /// <summary>
    /// Murió aquí: se avisa ya, antes de que su cadáver pueda tocar nada. Si esperaba al repaso de la vida, en los demás
    /// llegaba antes lo que hizo el cadáver que la muerte.
    /// </summary>
    private void SendCorpseDeath(Enemy enemy) {
        if (enemy.DecidingCorpse == null || enemy.DiedElsewhere || enemy.DiedAt >= 0f || _session == null) {
            return;
        }

        enemy.DiedAt = Time.unscaledTime;
        if (!_session.CanSend || !OthersInScene()) {
            return;
        }

        _healthOut.Clear();
        _healthOut.Add((enemy.Id, HealthKind.Died, (int) enemy.KilledBy));
        SendHealth();
        _healthOut.Clear();
    }

    /// <summary>
    /// Una medusa creada en combate que ya no está, pero su cadáver sigue cayendo: se guarda hasta que acabe (lo que suelte
    /// va a su nombre, y en los demás su cadáver la sigue).
    /// </summary>
    private static bool KeepForCorpse(Enemy enemy) =>
        enemy.DiedAt >= 0f && Time.unscaledTime - enemy.DiedAt <= CorpseFollowSeconds && enemy.DecidingCorpse != null &&
        enemy.DecidingCorpse.gameObject.activeInHierarchy;

    /// <summary>La copia del cadáver no decide: su lógica solo cambia de estado cuando lo dice el original.</summary>
    private bool HoldCorpse(HutongGames.PlayMaker.Fsm fsm) =>
        !_corpseOrder && fsm.ActiveState != null && !string.IsNullOrEmpty(fsm.ActiveState.Name) && IsCorpseCopy(fsm);

    private bool IsCorpseCopy(HutongGames.PlayMaker.Fsm fsm) =>
        _session != null && _enemyFsms.TryGetValue(fsm, out var entry) && entry.Enemy.DiedElsewhere &&
        entry.Enemy.DecidingCorpse != null && entry.Enemy.DecidingCorpse.Fsm == fsm;

    /// <summary>Lo que cuenta para el juego (la medusa pequeña, la explosión) no lo crea la copia del cadáver: llega del original.</summary>
    private bool SkipsCorpseSpawn(HutongGames.PlayMaker.FsmStateAction action, GameObject prefab) =>
        prefab != null && IsCorpseCopy(action.Fsm) && IsGameplay(prefab);

    /// <summary>El cadáver original cambió de estado (explota, cae al ácido, se acaba): la copia hace lo mismo.</summary>
    private static void ApplyCorpseState(Enemy enemy, byte fsmIndex, ushort stateIndex) {
        var corpse = enemy.DecidingCorpse;
        if (!enemy.DiedElsewhere || corpse == null || enemy.Fsms == null || fsmIndex >= enemy.Fsms.Length ||
            enemy.Fsms[fsmIndex] != corpse || !corpse.gameObject.activeInHierarchy) {
            return;
        }

        var states = corpse.FsmStates;
        // El primero ya lo hace la copia al salir
        if (stateIndex >= states.Length || states[stateIndex].Name == corpse.Fsm.StartState ||
            states[stateIndex].Name == corpse.ActiveStateName) {
            return;
        }

        _corpseOrder = true;
        try {
            corpse.Fsm.SetState(states[stateIndex].Name);
        } catch (Exception e) {
            Log.Warn($"{corpse.gameObject.name}: {states[stateIndex].Name} no se pudo repetir ({e.GetType().Name.Replace("Exception", "")})");
        } finally {
            _corpseOrder = false;
        }
    }

    /// <summary>La copia de un cadáver de la que ya no llega nada (quien lo movía salió de la sala) no se queda en el aire.</summary>
    private void UpdateCorpses() {
        foreach (var enemy in _enemies) {
            if (enemy.DiedElsewhere && enemy.DecidingCorpse != null && enemy.DiedAt >= 0f &&
                Time.unscaledTime - enemy.DiedAt > CorpseFollowSeconds && enemy.DecidingCorpse.gameObject.activeSelf) {
                enemy.DecidingCorpse.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>
    /// El caballero de este PC tocó la copia de una medusa pequeña: la de verdad explota al tocar a un caballero, pero su
    /// lógica solo ve al del PC que la mueve. El aviso va a ese PC.
    /// </summary>
    internal static void OnHeroTouch(GameObject root) {
        var sync = _active;
        if (sync?._session == null) {
            return;
        }

        foreach (var enemy in sync._enemies) {
            if (enemy.Root != root) {
                continue;
            }

            for (var i = 0; enemy.Puppet && enemy.Fsms != null && i < enemy.Fsms.Length && i < byte.MaxValue; i++) {
                if (enemy.Fsms[i] != null && HeroTouchEvent(enemy.Fsms[i]) is { } eventName) {
                    sync.ForwardEvent(enemy, (byte) i, eventName);
                }
            }

            return;
        }
    }

    /// <summary>El evento que manda esa FSM cuando la toca el caballero, o null.</summary>
    private static string HeroTouchEvent(PlayMakerFSM fsm) {
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                if (action is HutongGames.PlayMaker.Actions.Trigger2dEvent touch && touch.Enabled &&
                    touch.collideTag?.Value == HeroCatcher.HeroTag && touch.sendEvent != null) {
                    return touch.sendEvent.Name;
                }
            }
        }

        return null;
    }
}

/// <summary>Avisa cuando el caballero de este PC toca la copia (ver <see cref="EnemySync.OnHeroTouch"/>).</summary>
internal sealed class HeroCatcher : MonoBehaviour {
    internal const string HeroTag = "HeroBox";

    private void OnTriggerEnter2D(Collider2D other) {
        if (other.CompareTag(HeroTag)) {
            EnemySync.OnHeroTouch(gameObject);
        }
    }
}
