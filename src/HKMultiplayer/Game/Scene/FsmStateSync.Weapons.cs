using System;
using System.Collections.Generic;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Util;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Los golpes del arma de un enemigo contra el suelo y las paredes (la guadaña de Galien). Su ataque solo corre en el PC que
/// mueve al enemigo: en los demás la guadaña rebotaba sin polvo, sin sonido y sin temblor, y Galien no gritaba al lanzarla.
/// </summary>
internal sealed partial class FsmStateSync {
    /// <summary>El ataque del arma entró en un estado que se ve o se oye (quien mueve al enemigo → los demás).</summary>
    public const MessageType WeaponHit = (MessageType) 151;

    /// <summary>Con cuánto retraso se hace como mucho un golpe, aunque la posición del arma no haya llegado a ese momento.</summary>
    private const float WeaponHitMaxWait = 0.5f;

    private struct PendingWeaponHit {
        public Tracked Item;
        public byte State;
        public Vector2 Position;
        public uint Tick;
        public float Until;
    }

    private readonly Dictionary<Fsm, Tracked> _weaponAttacks = new();
    private readonly Dictionary<Tracked, PlayMakerFSM> _weaponComponents = new();
    private readonly List<PendingWeaponHit> _weaponHits = new();
    private GameObject _weaponPoint;

    /// <summary>Dos golpes iguales más juntos que esto son el mismo.</summary>
    private const float SameWeaponHitGap = 0.1f;

    private int _lastWeaponState = -1;
    private float _lastWeaponHitAt;

    private void ClearWeaponHits() {
        _weaponAttacks.Clear();
        _weaponComponents.Clear();
        _weaponHits.Clear();
    }

    /// <summary>Cada frame: apunta el ataque del arma y hace los golpes recibidos cuando el arma llega a ellos.</summary>
    private void FollowWeaponAttack(Tracked item) {
        if (!_weaponComponents.TryGetValue(item, out var attack) || attack == null) {
            attack = FindWeaponAttack(item);
            _weaponComponents[item] = attack;
        }

        // El juego rehace la lógica del objeto al encenderlo: la apuntada al cargar la sala ya no es la que corre
        if (attack != null && !_weaponAttacks.ContainsKey(attack.Fsm)) {
            _weaponAttacks[attack.Fsm] = item;
        }

        for (var i = 0; i < _weaponHits.Count; i++) {
            var hit = _weaponHits[i];
            if (hit.Item != item || item.Positions.RenderTick < hit.Tick && Time.unscaledTime < hit.Until) {
                continue;
            }

            _weaponHits.RemoveAt(i--);
            PlayWeaponHit(hit);
        }
    }

    private static PlayMakerFSM FindWeaponAttack(Tracked item) {
        foreach (var fsm in item.Fsm.GetComponents<PlayMakerFSM>()) {
            if (fsm.FsmName == WeaponAttackFsm) {
                return fsm;
            }
        }

        return null;
    }

    /// <summary>
    /// Lo que se ve o se oye de su ataque: golpes, sonidos y la animación de la propia arma. Al frenar, la hoja se dibuja
    /// quieta; sin esa animación, en los demás seguía dibujada girando. La del enemigo no: esa va con él.
    /// </summary>
    private static bool ShowsWeaponEffect(FsmStateAction action) =>
        action.Enabled && (action is AudioPlayerOneShot or SpawnObjectFromGlobalPool ||
                           action is Tk2dPlayAnimation { gameObject: { OwnerOption: OwnerDefaultOption.UseOwner } });

    /// <summary>Lo que se dice a sí misma (frenar, volver a girar) no cuenta: ya va con su `Control`.</summary>
    private static bool IsWeaponEffect(FsmStateAction action) =>
        ShowsWeaponEffect(action) || action is SendEventByName { Enabled: true } send &&
        send.eventTarget?.gameObject?.OwnerOption == OwnerDefaultOption.SpecifyGameObject;

    private void OnWeaponAttackState(Fsm fsm, FsmState state) {
        if (_weaponAttacks.Count == 0 || !_weaponAttacks.TryGetValue(fsm, out var item) || item.Fsm == null ||
            _session == null || !_session.CanSend || !IsController(item)) {
            return;
        }

        var index = Array.IndexOf(fsm.States, state);
        if (index is < 0 or > byte.MaxValue || !Array.Exists(state.Actions, ShowsWeaponEffect)) {
            return;
        }

        // Rozando el suelo rebota varias veces en unos milisegundos: se ve y se oye un solo golpe
        var now = Time.unscaledTime;
        if (index == _lastWeaponState && now - _lastWeaponHitAt < SameWeaponHitGap) {
            return;
        }

        _lastWeaponState = index;
        _lastWeaponHitAt = now;
        var position = item.Fsm.transform.position;
        var writer = _session.Begin(WeaponHit);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteByte((byte) index);
        writer.WriteFloat(position.x);
        writer.WriteFloat(position.y);
        writer.WriteUInt((uint) (Time.unscaledTimeAsDouble * NetConstants.TickRate));
        _session.End();
    }

    private void OnWeaponHit(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var hit = new PendingWeaponHit {
            State = reader.ReadByte(),
            Position = new Vector2(reader.ReadFloat(), reader.ReadFloat()),
            Tick = reader.ReadUInt(),
            Until = Time.unscaledTime + WeaponHitMaxWait
        };
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out hit.Item) || hit.Item.FollowsEnemy == null ||
            IsController(hit.Item) || _weaponHits.Count >= byte.MaxValue ||
            float.IsNaN(hit.Position.x) || float.IsNaN(hit.Position.y)) {
            return;
        }

        _weaponHits.Add(hit);
    }

    private void PlayWeaponHit(PendingWeaponHit hit) {
        if (hit.Item.Fsm == null || IsController(hit.Item)) {
            return;
        }

        var attack = FindWeaponAttack(hit.Item);
        if (attack == null || hit.State >= attack.FsmStates.Length) {
            return;
        }

        if (_weaponPoint == null) {
            _weaponPoint = new GameObject("HKMultiplayer Weapon Hit");
        }

        // Donde golpeó allí: aquí el arma se dibuja con la posición interpolada y a esa velocidad puede ir algo por encima
        _weaponPoint.transform.position = new Vector3(hit.Position.x, hit.Position.y, attack.transform.position.z);
        SetWeaponSelf(attack, _weaponPoint);
        var enemy = attack.FsmVariables.FindFsmGameObject(hit.Item.FollowsEnemy);
        if (enemy != null && enemy.Value == null) {
            enemy.Value = GameObject.Find(hit.Item.FollowsEnemy);
        }

        var state = attack.FsmStates[hit.State];
        foreach (var action in state.Actions) {
            // Girar el golpe de la pared: el resto de los giros son del arma
            var turnsSlam = action is SetRotation { gameObject: { OwnerOption: OwnerDefaultOption.SpecifyGameObject } };
            if (!action.Enabled || !IsWeaponEffect(action) && !turnsSlam) {
                continue;
            }

            try {
                action.Init(state);
                action.OnEnter();
            } catch (Exception e) {
                Log.Warn($"{attack.gameObject.name}/{state.Name}: {action.GetType().Name} no reproducido ({e.GetType().Name})");
            }
        }

        SetWeaponSelf(attack, attack.gameObject);
    }

    /// <summary>De dónde salen sus golpes: lo busca su estado inicial, que en la copia no corre.</summary>
    private static void SetWeaponSelf(PlayMakerFSM attack, GameObject self) {
        var variable = attack.FsmVariables.FindFsmGameObject("Self");
        if (variable != null) {
            variable.Value = self;
        }
    }
}
