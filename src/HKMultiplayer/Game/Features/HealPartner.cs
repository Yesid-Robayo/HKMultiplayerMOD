using System.Collections.Generic;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Curar al compañero (ajuste del host «Curar al compañero con Focus», desactivado por defecto): mantener Focus pegado a
/// un compañero herido le cura a él. Focus es el del juego: gasta el mismo alma, suena y se ve igual, y la máscara que
/// sumaría al terminar va al compañero. Junto a un compañero herido se le cura a él; para curarse uno, se aparta.
/// <para>
/// En el PC de quien cura, la máscara de <c>Focus Heal</c> (FSM «Spell Control» del caballero) no se suma: va al compañero
/// en pie más cercano de la sala que esté pegado (<see cref="ReachX"/>, <see cref="ReachY"/>) y herido según su vida
/// conocida. En el del compañero se valida (ajuste encendido, quien cura en la sala y cerca, los dos en pie, una cada
/// tanto, una o dos máscaras) y se suma como la de su propio Focus.
/// </para>
/// </summary>
internal sealed class HealPartner {
    /// <summary>Una curación (quien cura → todos, fiable; solo cuenta para el compañero curado).</summary>
    public const MessageType HealMessage = (MessageType) 146;

    /// <summary>Lo pegado que tiene que estar el compañero (en x y en y), como para revivir.</summary>
    private const float ReachX = 1.6f;

    private const float ReachY = 1.4f;

    /// <summary>Margen al validar en el PC curado: la posición de quien cura llega con algo de retraso.</summary>
    private const float AcceptDistance = 6f;

    /// <summary>Lo menos entre dos curaciones del mismo compañero (Focus tarda bastante más; esto frena la red).</summary>
    private const float HealCooldown = 0.4f;

    private static HealPartner _active;
    private static bool _hooked;

    /// <summary>La curación que llega de un compañero se está sumando: no se desvía otra vez.</summary>
    private static bool _applying;

    private GameSession _session;
    private PlayerSync _players;
    private Revive _revive;
    private Vitals _vitals;
    private readonly Dictionary<ushort, float> _lastHealTaken = new();

    /// <summary>Máscaras dadas y recibidas en esta partida (diagnóstico).</summary>
    public int Given { get; private set; }

    public int Received { get; private set; }

    static HealPartner() {
        MessageRoutes.Register(HealMessage, Route.Everyone, ReliableChannel.Combat);
    }

    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.HeroController.AddHealth += (orig, self, amount) => {
            if (!_applying && _active != null && amount > 0 && _active.TryHealPartner(self, amount)) {
                return;
            }

            orig(self, amount);
        };
    }

    public void Attach(GameSession session, PlayerSync players, Revive revive, Vitals vitals) {
        _session = session;
        _players = players;
        _revive = revive;
        _vitals = vitals;
        _lastHealTaken.Clear();
        Given = Received = 0;
        session.On(HealMessage, OnHeal);
        _active = this;
    }

    public void Detach() {
        _session?.On(HealMessage, null);
        _session = null;
        _players = null;
        _revive = null;
        _vitals = null;
        if (_active == this) {
            _active = null;
        }
    }

    /// <summary>
    /// La máscara de un Focus de este jugador: si hay un compañero herido pegado, va a él y no se suma aquí. Solo la del
    /// propio Focus (el estado de curar de «Spell Control»), no la de un banco, un amuleto o un objeto.
    /// </summary>
    private bool TryHealPartner(HeroController hero, int amount) {
        if (_session == null || !_session.CanSend || !HostSettings.Current.HealPartner || !IsFocusHeal(hero) ||
            _revive?.IsDowned == true || hero.cState.dead) {
            return false;
        }

        var target = HurtPartnerInReach(hero);
        if (target == 0) {
            return false;
        }

        var writer = _session.Begin(HealMessage);
        writer.WriteUShort(target);
        writer.WriteByte((byte) Mathf.Clamp(amount, 1, 2));
        _session.End();
        Given++;
        var name = _session.TryGetPlayer(target, out var player) ? player.Name : target.ToString();
        Log.Info($"Curar al compañero: Focus cura a {name} ({target}) {amount} máscara(s)");
        return true;
    }

    private static bool IsFocusHeal(HeroController hero) {
        var state = hero.spellControl != null ? hero.spellControl.ActiveStateName : null;
        return state == "Focus Heal" || state == "Focus Heal 2";
    }

    /// <summary>El compañero en pie de la sala, pegado y herido (según su vida conocida) más cercano, o 0.</summary>
    private ushort HurtPartnerInReach(HeroController hero) {
        var scene = MultiplayerRunner.CurrentScene();
        if (scene.Length == 0 || _players == null || _vitals == null) {
            return 0;
        }

        Vector2 at = hero.transform.position;
        ushort best = 0;
        var bestDistance = float.MaxValue;
        foreach (var player in _session.Players) {
            if (player.IsLocal || player.Scene != scene || PartyState.StatusOf(player.Id) != PlayerStatus.Standing ||
                !_players.TryGetAvatarPosition(player.Id, out var position) ||
                _players.AvatarOf(player.Id) is not { Visible: true }) {
                continue;
            }

            var dx = Mathf.Abs(position.x - at.x);
            var dy = Mathf.Abs(position.y - at.y);
            var vitals = _vitals.Get(player.Id);
            if (dx > ReachX || dy > ReachY || vitals == null || vitals.Health >= vitals.MaxHealth) {
                continue;
            }

            var distance = dx + dy;
            if (distance < bestDistance) {
                best = player.Id;
                bestDistance = distance;
            }
        }

        return best;
    }

    private void OnHeal(SessionPlayer from, PacketReader reader) {
        var to = reader.ReadUShort();
        var amount = reader.ReadByte();
        if (from == null || from.IsLocal || _session == null || to != _session.LocalId || amount < 1 || amount > 2 ||
            !HostSettings.Current.HealPartner) {
            return;
        }

        var now = Time.unscaledTime;
        var hero = Knight.Instance;
        var pd = PlayerData.instance;
        if (_lastHealTaken.TryGetValue(from.Id, out var last) && now - last < HealCooldown || hero == null || pd == null ||
            hero.cState.dead || _revive?.IsDowned == true || PartyState.IsDown(from.Id)) {
            return;
        }

        // Quien cura tiene que estar en esta sala y cerca (con margen por el retraso de su posición): si no, viene de otra
        // parte o está manipulado
        var scene = MultiplayerRunner.CurrentScene();
        if (scene.Length == 0 || from.Scene != scene || _players == null ||
            !_players.TryGetAvatarPosition(from.Id, out var position) ||
            Vector2.Distance(hero.transform.position, position) > AcceptDistance) {
            return;
        }

        _lastHealTaken[from.Id] = now;
        if (pd.health >= pd.maxHealth) {
            return;
        }

        var before = pd.health;
        _applying = true;
        try {
            hero.AddHealth(amount);
        } finally {
            _applying = false;
        }

        Received++;
        Log.Info($"Curar al compañero: {from.Name} ({from.Id}) cura {amount} máscara(s), vida {before} → {pd.health}");
        Notice.Show(Lang.F("{0} te curó", "{0} healed you", from.Name), 2f);
    }
}
