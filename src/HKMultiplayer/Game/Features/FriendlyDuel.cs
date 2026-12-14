using System;
using System.Collections.Generic;
using GlobalEnums;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Duelo amistoso: dos jugadores que lo aceptan pueden herirse entre ellos sin que cambie nada de la partida. Se reta desde
/// Pausa › Multijugador › Compañeros y el retado acepta allí mismo (el reto caduca a los <see cref="InviteSeconds"/> s).
/// <para>
/// Mientras dura, en el PC de cada uno la marioneta del rival lleva un blanco (un collider en la capa de los enemigos con
/// un <see cref="IHitResponder"/>): el aguijón y los hechizos del caballero lo golpean como a un enemigo, y cada golpe le
/// llega al rival como el de un enemigo, de una máscara (sin el multiplicador de daño del anfitrión). Nadie cae ni muere
/// por el duelo: el golpe que lo dejaría a cero termina el duelo (pierde él) y al acabar cada uno recupera las máscaras
/// que le quitó el duelo. También acaba si se separan (otra sala o más de <see cref="MaxDistance"/> u), si uno se va, si
/// cae por otra cosa o si cualquiera lo termina desde el menú.
/// </para>
/// <para>Lo que llega se valida: solo cuenta lo que va dirigido a este jugador y viene de su rival (o de quien lo retó).</para>
/// <para>
/// PvP (ajuste del host, desactivado por defecto): con él, todos los compañeros de la sala llevan el blanco y sus golpes
/// hacen daño de verdad, sin duelo. Se cae y se muere como con un enemigo (con «Revivir», queda caído y lo levantan los
/// demás). No cuentan los golpes a quien está caído, en pausa, sentado en un banco, en una cinemática, cruzando una puerta
/// o reviviendo a alguien, ni en las peleas de la Ciudad de los dioses. Con un duelo en marcha, los golpes del rival siguen
/// siendo del duelo.
/// </para>
/// </summary>
internal sealed class FriendlyDuel {
    /// <summary>Retar, aceptar, rechazar o terminar (jugador → todos, fiable; solo cuenta para el destinatario).</summary>
    public const MessageType Message = (MessageType) 138;

    /// <summary>Un golpe del duelo (atacante → todos, fiable; solo cuenta para el rival).</summary>
    public const MessageType HitMessage = (MessageType) 139;

    public const float InviteSeconds = 30f;
    public const float MaxDistance = 40f;

    private const byte Invite = 0;
    private const byte Accept = 1;
    private const byte Decline = 2;
    private const byte End = 3;

    private const byte EndCancelled = 0;
    private const byte EndLost = 1;
    private const byte EndFar = 2;

    /// <summary>Como mucho un golpe cada tanto (el juego ya da invulnerabilidad tras un golpe; esto frena la red).</summary>
    private const float HitCooldown = 0.35f;

    /// <summary>Tiempo separados antes de dar el duelo por acabado (cruzar una puerta juntos no lo termina).</summary>
    private const float ApartSeconds = 3f;

    /// <summary>Capa de los enemigos: la que golpean el aguijón y los hechizos.</summary>
    private const int EnemyLayer = 11;

    private GameSession _session;
    private PlayerSync _players;
    private Revive _revive;
    private ushort _opponent;
    private ushort _inviter;
    private float _inviterAt;
    private ushort _invited;
    private float _invitedAt;
    private int _taken;
    private float _apartSince = -1f;
    /// <summary>Blanco en la marioneta de cada compañero que se puede golpear ahora (el rival del duelo o, con PvP, todos).</summary>
    private readonly Dictionary<ushort, GameObject> _targets = new();

    /// <summary>Último golpe enviado a cada compañero y recibido de cada uno (la espera es por jugador).</summary>
    private readonly Dictionary<ushort, float> _lastHitSent = new();

    private readonly Dictionary<ushort, float> _lastHitTaken = new();

    /// <summary>Lista reutilizada para recorrer los blancos sin crear listas nuevas cada frame.</summary>
    private readonly List<ushort> _scratch = new();

    /// <summary>Si el rival del duelo está cerca (su blanco existe por el duelo).</summary>
    private bool _duelTogether;

    private bool _pvpShown;

    /// <summary>Letrero fijo arriba en el centro mientras hay duelo o reto pendiente (se crea al hacer falta).</summary>
    private RectTransform _hud;

    private Image _hudBackground;
    private Text _hudTitle;
    private Text _hudLine;
    private string _hudShown;

    static FriendlyDuel() {
        MessageRoutes.Register(Message, Route.Everyone, ReliableChannel.Social);
        MessageRoutes.Register(HitMessage, Route.Everyone, ReliableChannel.Combat);
    }

    public static FriendlyDuel Active { get; private set; }

    /// <summary>
    /// Un golpe del duelo entrando en el caballero: el multiplicador de daño del anfitrión no lo cambia (ver
    /// <see cref="Revive"/>), así el duelo es siempre de una máscara por golpe.
    /// </summary>
    public static bool HitInProgress { get; private set; }

    public ushort Opponent => _opponent;

    /// <summary>Quién retó a este jugador (sin contestar todavía), o 0.</summary>
    public ushort Inviter => _inviter != 0 && Time.unscaledTime - _inviterAt < InviteSeconds ? _inviter : (ushort) 0;

    /// <summary>A quién retó este jugador (sin respuesta todavía), o 0.</summary>
    public ushort Invited => _invited != 0 && Time.unscaledTime - _invitedAt < InviteSeconds ? _invited : (ushort) 0;

    public int HitsLanded { get; private set; }
    public int HitsTaken { get; private set; }

    /// <summary>Golpes PvP dados y recibidos en esta partida (diagnóstico).</summary>
    public int PvpHitsLanded { get; private set; }

    public int PvpHitsTaken { get; private set; }

    private static bool Pvp => HostSettings.Current.Pvp;

    public void Attach(GameSession session, PlayerSync players, Revive revive) {
        _session = session;
        _players = players;
        _revive = revive;
        Active = this;
        Reset();
        session.On(Message, OnMessage);
        session.On(HitMessage, OnHit);
        session.PlayerLeft += OnPlayerLeft;
        HostSettings.Changed += OnSettingsChanged;
        _pvpShown = Pvp;
        PvpHitsLanded = PvpHitsTaken = 0;
    }

    public void Detach() {
        if (_session != null) {
            _session.On(Message, null);
            _session.On(HitMessage, null);
            _session.PlayerLeft -= OnPlayerLeft;
        }

        HostSettings.Changed -= OnSettingsChanged;
        Finish(null);
        DestroyTargets();
        _session = null;
        _players = null;
        _revive = null;
        ShowHud(null, null);
        if (Active == this) {
            Active = null;
        }
    }

    private void Reset() {
        _opponent = _inviter = _invited = 0;
        _taken = 0;
        _apartSince = -1f;
        _duelTogether = false;
        HitsLanded = HitsTaken = 0;
    }

    /// <summary>Avisa cuando el host activa o desactiva el PvP.</summary>
    private void OnSettingsChanged() {
        if (_session == null || Pvp == _pvpShown) {
            return;
        }

        _pvpShown = Pvp;
        Log.Info($"PvP {(Pvp ? "activado" : "desactivado")} por el host");
        Notice.Show(Pvp
            ? Lang.T("PvP activado: los compañeros pueden herirte", "PvP on: partners can hurt you")
            : Lang.T("PvP desactivado", "PvP off"), 4f);
    }

    // =====================================================================================================
    // Desde el menú
    // =====================================================================================================

    /// <summary>
    /// El botón del duelo de un compañero: retarlo, aceptar su reto o terminar el duelo con él. Devuelve el error para
    /// mostrar, o null.
    /// </summary>
    public string Press(ushort partner) {
        if (_session == null || !_session.CanSend || !_session.TryGetPlayer(partner, out var player) || player.IsLocal) {
            return Lang.T("No se puede: no hay partida", "Not possible: no game");
        }

        if (_opponent == partner) {
            Send(partner, End, EndCancelled);
            Finish(Lang.F("Terminaste el duelo con {0}", "You ended the duel with {0}", NameOf(partner)));
            return null;
        }

        if (_opponent != 0) {
            return Lang.T("Ya estás en un duelo", "You're already in a duel");
        }

        if (Inviter == partner) {
            if (!Together(partner, out var why)) {
                return why;
            }

            Send(partner, Accept, 0);
            Begin(partner);
            return null;
        }

        if (Invited == partner) {
            return Lang.T("Ya lo retaste: espera su respuesta", "You already challenged them: wait for their answer");
        }

        if (!Together(partner, out var reason)) {
            return reason;
        }

        _invited = partner;
        _invitedAt = Time.unscaledTime;
        Send(partner, Invite, 0);
        Log.Info($"Duelo: este jugador reta a {NameOf(partner)} ({partner})");
        Notice.Show(Lang.F("Retaste a {0} a un duelo", "You challenged {0} to a duel", NameOf(partner)), 3f);
        return null;
    }

    /// <summary>Rechaza el reto pendiente (orden de diagnóstico).</summary>
    public string DeclineInvite() {
        var inviter = Inviter;
        if (inviter == 0) {
            return "sin reto";
        }

        Send(inviter, Decline, 0);
        _inviter = 0;
        return null;
    }

    /// <summary>El texto del botón del duelo de un compañero.</summary>
    public string ButtonText(ushort partner) =>
        _opponent == partner ? Lang.T("Terminar duelo", "End duel")
        : Inviter == partner ? Lang.T("Aceptar duelo", "Accept duel")
        : Invited == partner ? Lang.T("Retado…", "Challenged…")
        : Lang.T("Duelo", "Duel");

    /// <summary>Los dos en la misma sala, en pie, no demasiado lejos y fuera de las peleas de la Ciudad de los dioses.</summary>
    private bool Together(ushort partner, out string why) {
        why = null;
        var scene = MultiplayerRunner.CurrentScene();
        if (!_session.TryGetPlayer(partner, out var player) || scene.Length == 0 || player.Scene != scene) {
            why = Lang.T("Tiene que estar en tu sala", "They must be in your room");
        } else if (BossSceneController.IsBossScene) {
            // Allí el juego dobla o vuelve mortal cualquier golpe: un duelo no se puede hacer sin que alguien caiga
            why = Lang.T("Aquí no se puede", "Not here");
        } else if (IsDowned(_session.LocalId) || IsDowned(partner)) {
            why = Lang.T("No con alguien caído", "Not with someone downed");
        } else if (Distance(partner) > MaxDistance) {
            why = Lang.T("Está demasiado lejos", "They're too far away");
        }

        return why == null;
    }

    private bool IsDowned(ushort id) =>
        _revive != null && (id == _session?.LocalId ? _revive.IsDowned : _revive.Bodies.ContainsKey(id));

    private float Distance(ushort partner) {
        var hero = HeroController.instance;
        return hero != null && _players != null && _players.TryGetAvatarPosition(partner, out var at)
            ? Vector2.Distance(hero.transform.position, at)
            : float.MaxValue;
    }

    // =====================================================================================================
    // Red
    // =====================================================================================================

    private void Send(ushort to, byte action, byte reason) {
        if (_session == null || !_session.CanSend) {
            return;
        }

        var writer = _session.Begin(Message);
        writer.WriteUShort(to);
        writer.WriteByte(action);
        writer.WriteByte(reason);
        _session.End();
    }

    private void OnMessage(SessionPlayer from, PacketReader reader) {
        var to = reader.ReadUShort();
        var action = reader.ReadByte();
        var reason = reader.ReadByte();
        if (from == null || from.IsLocal || _session == null || to != _session.LocalId || action > End) {
            return;
        }

        var name = NameOf(from.Id);
        switch (action) {
            case Invite:
                if (_opponent != 0) {
                    Send(from.Id, Decline, 0);
                    return;
                }

                _inviter = from.Id;
                _inviterAt = Time.unscaledTime;
                Log.Info($"Duelo: {name} ({from.Id}) reta a este jugador");
                Notice.Show(Lang.F("{0} te reta a un duelo: acéptalo en Pausa › Multijugador › Compañeros",
                    "{0} challenges you to a duel: accept it in Pause › Multiplayer › Partners", name), 6f);
                break;
            case Accept:
                // Solo vale si este jugador lo retó y el reto sigue en pie
                if (Invited == from.Id && _opponent == 0) {
                    Begin(from.Id);
                } else {
                    Send(from.Id, End, EndCancelled);
                }

                break;
            case Decline:
                if (_invited == from.Id) {
                    _invited = 0;
                    Log.Info($"Duelo: {name} ({from.Id}) no aceptó");
                    Notice.Show(Lang.F("{0} no aceptó el duelo", "{0} declined the duel", name), 3f);
                }

                break;
            default:
                if (_opponent == from.Id) {
                    Finish(reason == EndLost ? Lang.F("¡Ganaste el duelo a {0}!", "You won the duel against {0}!", name)
                        : reason == EndFar ? Lang.F("Duelo con {0} terminado: se separaron", "Duel with {0} over: you split up", name)
                        : Lang.F("{0} terminó el duelo", "{0} ended the duel", name));
                } else if (_invited == from.Id) {
                    _invited = 0;
                }

                break;
        }
    }

    private void Begin(ushort partner) {
        _opponent = partner;
        _inviter = _invited = 0;
        _taken = 0;
        _apartSince = -1f;
        HitsLanded = HitsTaken = 0;
        Log.Info($"Duelo: empieza con {NameOf(partner)} ({partner})");
        Notice.Show(Lang.F("Duelo con {0}: ¡en guardia!", "Duel with {0}: en garde!", NameOf(partner)), 3f);
    }

    /// <summary>Acaba el duelo en este PC: quita el blanco y devuelve las máscaras que quitó el duelo.</summary>
    private void Finish(string notice) {
        var had = _opponent != 0;
        var taken = _taken;
        var hero = HeroController.instance;
        Reset();
        if (!had) {
            return;
        }

        if (taken > 0 && hero != null && PlayerData.instance != null && !hero.cState.dead && _revive?.IsDowned != true) {
            hero.AddHealth(taken);
        }

        Log.Info($"Duelo: termina ({notice ?? "sin aviso"}); máscaras devueltas {taken}");
        if (notice != null) {
            Notice.Show(notice, 4f);
        }
    }

    private void OnPlayerLeft(SessionPlayer player) {
        if (player.Id == _opponent) {
            Finish(Lang.F("{0} se fue: duelo terminado", "{0} left: duel over", player.Name));
        }

        if (player.Id == _inviter) {
            _inviter = 0;
        }

        if (player.Id == _invited) {
            _invited = 0;
        }
    }

    // =====================================================================================================
    // Golpes
    // =====================================================================================================

    /// <summary>Si el ataque es del caballero: el aguijón, sus artes y sus hechizos (no lo de amuletos ni el escenario).</summary>
    private static bool IsHeroAttack(in HitInstance hit) =>
        hit.AttackType is AttackTypes.Nail or AttackTypes.Spell or AttackTypes.NailBeam or AttackTypes.SharpShadow;

    /// <summary>Un ataque del caballero alcanzó el blanco de un compañero (el rival del duelo o, con PvP, cualquiera).</summary>
    internal void LandHit(in HitInstance hit, Vector3 targetPosition, ushort owner) {
        if (owner == 0 || _session == null || !_session.CanSend || hit.DamageDealt <= 0 || !IsHeroAttack(hit)) {
            return;
        }

        var duel = owner == _opponent;
        if (!duel && !(Pvp && CanHitPartner(owner))) {
            return;
        }

        var now = Time.unscaledTime;
        if (_lastHitSent.TryGetValue(owner, out var last) && now - last < HitCooldown) {
            return;
        }

        _lastHitSent[owner] = now;
        var hero = HeroController.instance;
        // Desde dónde le llega: si el caballero está a su izquierda, el golpe entra por la izquierda y lo empuja a la derecha
        var side = hero != null && hero.transform.position.x < targetPosition.x ? CollisionSide.left : CollisionSide.right;
        var writer = _session.Begin(HitMessage);
        writer.WriteUShort(owner);
        writer.WriteByte((byte) side);
        _session.End();
        if (duel) {
            HitsLanded++;
        } else {
            PvpHitsLanded++;
        }
    }

    /// <summary>
    /// Si el jugador local puede herir ahora a ese compañero con PvP: los dos en pie, en la misma sala y cerca, y el
    /// compañero visible y jugando (no en pausa, ni caído, ni en una cinemática o un sueño compartido).
    /// </summary>
    private bool CanHitPartner(ushort id) {
        var hero = HeroController.instance;
        if (hero == null || hero.cState.dead || _revive?.IsDowned == true || BossSceneController.IsBossScene ||
            !_session.TryGetPlayer(id, out var player) || player.IsLocal) {
            return false;
        }

        var scene = MultiplayerRunner.CurrentScene();
        return scene.Length > 0 && player.Scene == scene && Distance(id) <= MaxDistance &&
               PartyState.StatusOf(id) == PlayerStatus.Standing && !PartyState.IsPaused(id) &&
               _players?.AvatarOf(id) is { Visible: true };
    }

    /// <summary>
    /// Si este jugador puede recibir ahora un golpe PvP: jugando de verdad. Sentado, en una conversación o una tienda, en
    /// una cinemática, cruzando una puerta, reapareciendo o reviviendo a alguien no cuenta (no se le puede molestar ahí).
    /// </summary>
    private bool CanTakePvpHit(HeroController hero) =>
        !hero.controlReqlinquished && !hero.cState.transitioning && !hero.cState.hazardRespawning &&
        GameManager.instance is { } gm && !gm.IsInSceneTransition && !PartyState.IsPaused(_session.LocalId) &&
        _revive?.IsReviving != true && MultiplayerRunner.Instance?.Cutscenes.Watching != true;

    private void OnHit(SessionPlayer from, PacketReader reader) {
        var to = reader.ReadUShort();
        var sideByte = reader.ReadByte();
        if (from == null || from.IsLocal || _session == null || to != _session.LocalId) {
            return;
        }

        var duel = from.Id == _opponent;
        if (!duel && !Pvp) {
            return;
        }

        var now = Time.unscaledTime;
        var hero = HeroController.instance;
        var pd = PlayerData.instance;
        if (_lastHitTaken.TryGetValue(from.Id, out var last) && now - last < HitCooldown * 0.5f || hero == null ||
            pd == null || hero.cState.dead || _revive?.IsDowned == true || BossSceneController.IsBossScene) {
            return;
        }

        // Quien pega tiene que estar en esta sala y cerca (con margen: su posición llega con algo de retraso). Un golpe que
        // llegue sin eso viene de otra parte o está manipulado
        var scene = MultiplayerRunner.CurrentScene();
        if (scene.Length == 0 || from.Scene != scene || Distance(from.Id) > MaxDistance + 10f) {
            return;
        }

        // Invulnerable tras otro golpe: el juego no lo cuenta, y el duelo tampoco debe darlo por perdido
        if (hero.cState.invulnerable || pd.isInvincible) {
            return;
        }

        if (!duel) {
            if (PartyState.IsDown(from.Id) || !CanTakePvpHit(hero)) {
                return;
            }

            _lastHitTaken[from.Id] = now;
            TakePvpHit(from, hero, pd, sideByte);
            return;
        }

        _lastHitTaken[from.Id] = now;
        var side = sideByte == (byte) CollisionSide.left ? CollisionSide.left : CollisionSide.right;
        // Con Corazón frágil o un amuleto de más («sobrecargado») el juego dobla el golpe
        var damage = pd.overcharmed ? 2 : 1;
        if (pd.health + pd.healthBlue <= damage) {
            // Este golpe lo dejaría a cero: pierde el duelo (sin caer)
            Send(from.Id, End, EndLost);
            Finish(Lang.F("{0} te ganó el duelo", "{0} won the duel", NameOf(from.Id)));
            return;
        }

        // El golpe viene del cuerpo del rival tal como se ve en este PC (el juego mira de qué lado llega)
        var source = _players != null && _players.TryGetAvatarObject(from.Id, out var body) ? body : hero.gameObject;
        var before = pd.health;
        var beforeTotal = pd.health + pd.healthBlue;
        HitInProgress = true;
        try {
            hero.TakeDamage(source, side, 1, 1);
        } finally {
            HitInProgress = false;
        }

        // Solo se devuelven las máscaras normales: las azules (Corazón de sangre vital) son temporales
        _taken += Mathf.Max(0, before - pd.health);
        if (pd.health + pd.healthBlue < beforeTotal) {
            HitsTaken++;
        }
    }

    /// <summary>
    /// Golpe PvP: daño de verdad, de una máscara (dos sobrecargado) como en el duelo, sin el multiplicador del host. Si deja
    /// a cero, se cae o se muere como con un enemigo.
    /// </summary>
    private void TakePvpHit(SessionPlayer from, HeroController hero, PlayerData pd, byte sideByte) {
        var side = sideByte == (byte) CollisionSide.left ? CollisionSide.left : CollisionSide.right;
        var source = _players != null && _players.TryGetAvatarObject(from.Id, out var body) ? body : hero.gameObject;
        var beforeTotal = pd.health + pd.healthBlue;
        HitInProgress = true;
        try {
            hero.TakeDamage(source, side, 1, 1);
        } finally {
            HitInProgress = false;
        }

        if (pd.health + pd.healthBlue < beforeTotal) {
            PvpHitsTaken++;
            Log.Info($"PvP: golpe de {from.Name} ({from.Id}), vida {pd.health + pd.healthBlue}");
        }
    }

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    public void Update() {
        UpdateState();
        UpdateHud();
    }

    private void UpdateState() {
        if (_session == null) {
            return;
        }

        if (_inviter != 0 && Inviter == 0) {
            _inviter = 0;
        }

        if (_invited != 0 && Invited == 0) {
            _invited = 0;
        }

        UpdateDuel();
        UpdateTargets();
    }

    private void UpdateDuel() {
        _duelTogether = false;
        if (_opponent == 0) {
            return;
        }

        if (!_session.TryGetPlayer(_opponent, out var player)) {
            Finish(Lang.T("Duelo terminado: el rival ya no está", "Duel over: your opponent is gone"));
            return;
        }

        // Caer por otra cosa (un enemigo, el vacío) o entrar en una pelea de la Ciudad de los dioses termina el duelo
        if (_revive?.IsDowned == true || HeroController.instance is { cState.dead: true } || BossSceneController.IsBossScene) {
            Send(_opponent, End, EndCancelled);
            Finish(Lang.T("Duelo terminado", "Duel over"));
            return;
        }

        var scene = MultiplayerRunner.CurrentScene();
        var apart = scene.Length == 0 || player.Scene != scene || Distance(_opponent) > MaxDistance;
        if (!apart) {
            _apartSince = -1f;
            _duelTogether = true;
            return;
        }

        if (_apartSince < 0f) {
            _apartSince = Time.unscaledTime;
        } else if (Time.unscaledTime - _apartSince > ApartSeconds) {
            Send(_opponent, End, EndFar);
            Finish(Lang.F("Duelo con {0} terminado: se separaron", "Duel with {0} over: you split up", NameOf(_opponent)));
        }
    }

    // =====================================================================================================
    // Letrero
    // =====================================================================================================

    /// <summary>
    /// Mientras dura el duelo (o hay un reto sin contestar), un letrero arriba en el centro lo dice hasta que acaba: el aviso
    /// del principio dura unos segundos y luego no quedaba nada que dijera que los golpes del compañero hacen daño.
    /// </summary>
    private void UpdateHud() {
        if (_session == null || MultiplayerRunner.CurrentScene().Length == 0 || HudCanvas.GameHudHidden()) {
            ShowHud(null, null);
            return;
        }

        if (_opponent != 0) {
            ShowHud(Lang.F("Duelo con {0}", "Duel with {0}", NameOf(_opponent)),
                Lang.T("Para terminarlo: Pausa › Multijugador › Compañeros", "To end it: Pause › Multiplayer › Partners"));
        } else if (Inviter != 0) {
            var left = Mathf.CeilToInt(InviteSeconds - (Time.unscaledTime - _inviterAt));
            ShowHud(Lang.F("{0} te reta a un duelo", "{0} challenges you to a duel", NameOf(_inviter)),
                Lang.F("Acéptalo en Pausa › Multijugador › Compañeros ({0} s)", "Accept it in Pause › Multiplayer › Partners ({0} s)", left));
        } else if (Invited != 0) {
            var left = Mathf.CeilToInt(InviteSeconds - (Time.unscaledTime - _invitedAt));
            ShowHud(Lang.F("Retaste a {0} a un duelo", "You challenged {0} to a duel", NameOf(_invited)),
                Lang.F("Esperando su respuesta ({0} s)", "Waiting for their answer ({0} s)", left));
        } else {
            ShowHud(null, null);
        }
    }

    private void ShowHud(string title, string line) {
        var key = title == null ? null : title + '|' + line;
        if (key == _hudShown) {
            return;
        }

        _hudShown = key;
        if (key == null) {
            if (_hud != null) {
                _hud.gameObject.SetActive(false);
            }

            return;
        }

        if (_hud == null) {
            BuildHud();
        }

        _hudTitle.text = title;
        _hudLine.text = line;
        var width = Mathf.Max(_hudTitle.preferredWidth, _hudLine.preferredWidth) + 56f;
        _hudBackground.rectTransform.sizeDelta = new Vector2(width, 92f);
        _hud.gameObject.SetActive(true);
    }

    private void BuildHud() {
        _hud = HudCanvas.NewGroup("Duelo");
        _hud.anchorMin = _hud.anchorMax = new Vector2(0.5f, 1f);
        // Debajo del aviso de conexión (que va a -150), para que no se tapen
        _hud.anchoredPosition = new Vector2(0f, -230f);
        _hudBackground = HudCanvas.NewImage("Fondo", _hud, null, new Vector2(400f, 92f), new Color(0f, 0f, 0f, 0.6f));
        _hudBackground.rectTransform.anchorMin = _hudBackground.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        _hudTitle = HudCanvas.NewText("Título", _hud, 32, TextAnchor.MiddleCenter, title: true);
        _hudTitle.color = new Color(1f, 0.62f, 0.55f);
        _hudTitle.rectTransform.anchorMin = _hudTitle.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        _hudTitle.rectTransform.anchoredPosition = new Vector2(0f, 17f);
        _hudLine = HudCanvas.NewText("Línea", _hud, 24, TextAnchor.MiddleCenter);
        _hudLine.rectTransform.anchorMin = _hudLine.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        _hudLine.rectTransform.anchoredPosition = new Vector2(0f, -22f);
    }

    /// <summary>Pone o quita el blanco de cada compañero: el rival del duelo si están juntos y, con PvP, quien se pueda herir.</summary>
    private void UpdateTargets() {
        var pvp = Pvp;
        foreach (var player in _session.Players) {
            if (player.IsLocal) {
                continue;
            }

            var wanted = player.Id == _opponent ? _duelTogether : pvp && CanHitPartner(player.Id);
            if (wanted) {
                EnsureTarget(player.Id);
            } else {
                DestroyTarget(player.Id);
            }
        }

        // Los de jugadores que ya no están
        _scratch.Clear();
        foreach (var id in _targets.Keys) {
            if (!_session.TryGetPlayer(id, out _)) {
                _scratch.Add(id);
            }
        }

        foreach (var id in _scratch) {
            DestroyTarget(id);
            _lastHitSent.Remove(id);
            _lastHitTaken.Remove(id);
        }
    }

    /// <summary>El blanco en la marioneta de un compañero (se rehace si la marioneta cambió, p. ej. tras cambiar de sala).</summary>
    private void EnsureTarget(ushort id) {
        if (_players == null || !_players.TryGetAvatarObject(id, out var body)) {
            DestroyTarget(id);
            return;
        }

        if (_targets.TryGetValue(id, out var existing) && existing != null && existing.transform.parent == body.transform) {
            return;
        }

        DestroyTarget(id);
        var target = new GameObject("HKMultiplayer duel target") { layer = EnemyLayer };
        target.transform.SetParent(body.transform, false);
        var scale = body.transform.lossyScale;
        var box = target.AddComponent<BoxCollider2D>();
        box.isTrigger = true;
        // Más o menos el tamaño del caballero, en unidades del mundo sea cual sea la escala de la marioneta
        box.size = new Vector2(0.8f / Mathf.Max(0.01f, Mathf.Abs(scale.x)), 1.4f / Mathf.Max(0.01f, Mathf.Abs(scale.y)));
        var body2D = target.AddComponent<Rigidbody2D>();
        body2D.bodyType = RigidbodyType2D.Kinematic;
        body2D.simulated = true;
        target.AddComponent<DuelTarget>().Owner = id;
        _targets[id] = target;
    }

    private void DestroyTarget(ushort id) {
        if (_targets.TryGetValue(id, out var target)) {
            if (target != null) {
                Object.Destroy(target);
            }

            _targets.Remove(id);
        }
    }

    private void DestroyTargets() {
        foreach (var target in _targets.Values) {
            if (target != null) {
                Object.Destroy(target);
            }
        }

        _targets.Clear();
    }

    private string NameOf(ushort id) =>
        _session != null && _session.TryGetPlayer(id, out var player) && player.Name.Length > 0
            ? player.Name
            : Lang.F("jugador {0}", "player {0}", id);

    public string Describe() =>
        $"duelo[rival={_opponent} retó={Inviter} retado={Invited} dados={HitsLanded} recibidos={HitsTaken} máscaras-quitadas={_taken} " +
        $"blancos={string.Join(",", _targets.Keys)} golpes={DuelTarget.Hits} último={DuelTarget.LastHit} " +
        $"pvp={Pvp} pvp-dados={PvpHitsLanded} pvp-recibidos={PvpHitsTaken}]";
}

/// <summary>El blanco en la marioneta de un compañero (duelo o PvP): recibe los ataques del caballero como un enemigo.</summary>
internal sealed class DuelTarget : MonoBehaviour, IHitResponder {
    /// <summary>De quién es la marioneta.</summary>
    public ushort Owner;

    /// <summary>Diagnóstico: golpes que le llegaron y el último.</summary>
    public static int Hits;

    public static string LastHit = "-";

    public void Hit(HitInstance damageInstance) {
        Hits++;
        LastHit = $"{damageInstance.AttackType} {damageInstance.DamageDealt}";
        try {
            FriendlyDuel.Active?.LandHit(damageInstance, transform.position, Owner);
        } catch (Exception e) {
            Log.Error($"Duelo: un golpe al rival: {e}");
        }
    }
}
