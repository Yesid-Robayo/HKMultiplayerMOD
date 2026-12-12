using System;
using System.Collections.Generic;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Grimmchild: si un jugador lo recibe (al encender el Farol de la Pesadilla y hablar con Grimm), los demás también. Los
/// amuletos son de cada jugador, pero el nivel de Grimmchild, las llamas y la Compañía son del mundo: sin el amuleto,
/// el compañero no podría seguir la misión de la Compañía (ni pelear con Grimm, que lo pide equipado). Cada PC mira cada
/// medio segundo si su jugador lo acaba de recibir y avisa a todos (<see cref="CharmGift"/>).
/// </summary>
internal sealed class GrimmchildGift {
    /// <summary>El jugador recibió Grimmchild (→ todos).</summary>
    public const MessageType CharmGift = (MessageType) 95;

    private const int GrimmchildCharm = 40;
    private const string GotCharm = "gotCharm_40";

    private readonly MessageHandler _onGift;
    private GameSession _session;

    /// <summary>Lo último visto (para saber cuándo cambia): -1 sin mirar aún.</summary>
    private int _had = -1;

    private float _nextCheck;

    static GrimmchildGift() {
        MessageRoutes.Register(CharmGift, Route.Everyone, ReliableChannel.Social);
    }

    public GrimmchildGift() {
        _onGift = OnGift;
    }

    public void Attach(GameSession session) {
        _session = session;
        _had = -1;
        session.On(CharmGift, _onGift);
    }

    public void Detach() {
        if (_session != null) {
            _session.On(CharmGift, null);
            _session = null;
        }

        _had = -1;
    }

    /// <summary>Cada frame (mira cada medio segundo, sin crear memoria).</summary>
    public void Update(string scene) {
        if (_session == null || Time.unscaledTime < _nextCheck) {
            return;
        }

        _nextCheck = Time.unscaledTime + 0.5f;
        var pd = PlayerData.instance;
        if (pd == null || scene.Length == 0) {
            // Cargando o en el menú: al volver se mira desde cero (cargar una partida no es recibirlo)
            _had = -1;
            return;
        }

        CheckFlames(pd);
        var has = pd.GetBool(GotCharm) ? 1 : 0;
        if (_had == -1 && World.CoopSaves.ActiveWorld != null) {
            // Hasta la 0.52.0 se daba a todos al entrar, porque una partida nueva ya empieza con grimmChildLevel = 1. Sin
            // el Farol de la Pesadilla encendido nadie pudo recibirlo de verdad: a quien lo tiene así (y no habló con
            // Grimm) se le quita
            if (has == 1 && !pd.GetBool("nightmareLanternLit") && !pd.GetBool("metGrimm")) {
                Revoke(pd);
                Log.Info("Grimmchild: se quita a este personaje, que lo tenía sin haber encendido el Farol de la Pesadilla");
                _had = 0;
                return;
            }

            // Quien lo recibió bien de un compañero con la 0.52.0 o antes se queda sin hasCharm: se le pone, o sin otro
            // amuleto no ve la página de amuletos
            if (has == 1 && !pd.GetBool("hasCharm")) {
                pd.SetBool("hasCharm", true);
                Log.Info("Grimmchild: este personaje lo tenía sin la página de amuletos, se le abre");
            }

            // Si la Compañía ya pasó de la primera fase (alguien entregó llamas: el nivel es del mundo) y este personaje
            // no lo tiene (entró después o no estaba conectado), se le da. En la primera fase basta con hablar con Grimm,
            // que se lo da a quien no lo conoce (metGrimm es de cada personaje)
            if (has == 0 && pd.GetInt("grimmChildLevel") >= 2) {
                Grant(pd);
                Log.Info("Grimmchild: el mundo ya lo tenía, se da también a este personaje");
                return;
            }
        }

        if (_had == 0 && has == 1 && _session.CanSend) {
            Log.Info("Grimmchild recibido: se da también a los compañeros");
            var writer = _session.Begin(CharmGift);
            writer.WriteByte(GrimmchildCharm);
            _session.End();
        }

        _had = has;
    }

    /// <summary>
    /// Salas con llama de Grimmkin de cada fase (el «Level» de su «Spawn Control»), las que el juego apunta en
    /// <c>scenesFlameCollected</c> al cobrarla.
    /// </summary>
    private static readonly string[][] FlameScenes = {
        new[] { "Fungus1_10", "Mines_10", "Ruins1_28" },
        new[] { "Deepnest_East_03", "RestingGrounds_06", "Tutorial_01" },
        new[] { "Abyss_02", "Fungus2_30", "Hive_03" }
    };

    /// <summary>Cuántas comprobaciones seguidas (de medio segundo) lleva el contador sin cuadrar con las salas cobradas.</summary>
    private int _flamesOff;

    /// <summary>
    /// El contador de llamas (<c>flamesCollected</c>) cuadra con las salas cobradas de la fase. Es del mundo y se comparte
    /// como valor: si dos PCs cobraban la misma llama, uno sumaba sobre el valor que ya le había llegado del otro y pasaba
    /// de 3. El juego solo dibuja las llamas del amuleto con 0 a 3 (con más, las tres vacías), el mapa las da por
    /// cobradas y la carpa solo sigue con exactamente 3: la misión de la Compañía se quedaba parada (reporte de un
    /// jugador tras vencer a Grimm). Y si dos cobraban a la vez llamas distintas, se perdía una. Lo arregla el host,
    /// también en un mundo que ya se rompió: la lista de salas cobradas se comparte sumando y no falla. Se espera a que
    /// el desajuste dure un par de segundos, porque el valor y la sala llegan de otro PC en mensajes separados.
    /// </summary>
    private void CheckFlames(PlayerData pd) {
        if (!_session.IsHost || World.CoopSaves.ActiveWorld == null) {
            _flamesOff = 0;
            return;
        }

        var level = pd.GetInt("grimmChildLevel");
        var required = pd.GetInt("flamesRequired");
        var collected = pd.GetInt("flamesCollected");
        var scenes = pd.GetVariable<List<string>>("scenesFlameCollected");
        if (level < 1 || level > FlameScenes.Length || required <= 0 || scenes == null) {
            _flamesOff = 0;
            return;
        }

        var expected = 0;
        foreach (var scene in FlameScenes[level - 1]) {
            if (scenes.Contains(scene)) {
                expected++;
            }
        }

        // La llama que da Brumm en la tercera fase no tiene sala
        if (level == 3 && pd.GetBool("gotBrummsFlame")) {
            expected++;
        }

        expected = Math.Min(expected, required);
        if (collected == expected) {
            _flamesOff = 0;
            return;
        }

        if (++_flamesOff < 4) {
            return;
        }

        _flamesOff = 0;
        Log.Warn($"Llamas de Grimmchild: el contador tenía {collected} y las salas cobradas de la fase {level} son {expected}; " +
                 "se corrige");
        pd.SetInt("flamesCollected", expected);
    }

    private void Grant(PlayerData pd) {
        pd.SetBool(GotCharm, true);
        pd.SetBool("newCharm_40", true);
        // Como hace Grimm al darlo: sin esto, quien no tenía otro amuleto no ve la página de amuletos del inventario
        pd.SetBool("hasCharm", true);
        if (pd.GetInt("grimmChildLevel") < 1) {
            pd.SetInt("grimmChildLevel", 1);
        }

        pd.CountCharms();
        // Así este PC no lo vuelve a avisar como recibido por su cuenta
        _had = 1;
    }

    /// <summary>Quita el Grimmchild dado por error (y lo desequipa si lo llevaba). hasCharm no se toca.</summary>
    private static void Revoke(PlayerData pd) {
        pd.SetBool(GotCharm, false);
        pd.SetBool("newCharm_40", false);
        if (pd.GetBool("equippedCharm_40")) {
            pd.SetBool("equippedCharm_40", false);
            pd.UnequipCharm(GrimmchildCharm);
            pd.CalculateNotchesUsed();
            // Como al cambiar de amuletos en un banco: el compañero de Grimmchild desaparece
            var hero = HeroController.instance;
            if (hero != null) {
                hero.CharmUpdate();
            }

            PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
            PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
        }

        pd.CountCharms();
    }

    private void OnGift(SessionPlayer from, PacketReader reader) {
        var charm = reader.ReadByte();
        var pd = PlayerData.instance;
        // Solo en el mundo coop: con una partida propia abierta, el amuleto no es de este mundo
        if (charm != GrimmchildCharm || pd == null || pd.GetBool(GotCharm) || World.CoopSaves.ActiveWorld == null) {
            return;
        }

        Grant(pd);
        Log.Info($"Grimmchild recibido gracias a {from.Name}");
        if (HostSettings.Current.ShowNotices) {
            Notice.Show(Lang.F("Recibiste a Grimmchild gracias a {0}", "You received Grimmchild thanks to {0}", from.Name));
        }
    }
}
