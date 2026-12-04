using System;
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
    private float _lastHitSent;
    private float _lastHitTaken;
    private GameObject _target;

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

    public void Attach(GameSession session, PlayerSync players, Revive revive) {
        _session = session;
        _players = players;
        _revive = revive;
        Active = this;
        Reset();
        session.On(Message, OnMessage);
        session.On(HitMessage, OnHit);
        session.PlayerLeft += OnPlayerLeft;
    }

    public void Detach() {
        if (_session != null) {
            _session.On(Message, null);
            _session.On(HitMessage, null);
            _session.PlayerLeft -= OnPlayerLeft;
        }

        Finish(null);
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
        HitsLanded = HitsTaken = 0;
        DestroyTarget();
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

    /// <summary>Un ataque del caballero alcanzó el blanco del rival: se le manda el golpe.</summary>
    internal void LandHit(in HitInstance hit, Vector3 targetPosition) {
        if (_opponent == 0 || _session == null || !_session.CanSend || hit.DamageDealt <= 0 || !IsHeroAttack(hit)) {
            return;
        }

        var now = Time.unscaledTime;
        if (now - _lastHitSent < HitCooldown) {
            return;
        }

        _lastHitSent = now;
        var hero = HeroController.instance;
        // Desde dónde le llega: si el caballero está a su izquierda, el golpe entra por la izquierda y lo empuja a la derecha
        var side = hero != null && hero.transform.position.x < targetPosition.x ? CollisionSide.left : CollisionSide.right;
        var writer = _session.Begin(HitMessage);
        writer.WriteUShort(_opponent);
        writer.WriteByte((byte) side);
        _session.End();
        HitsLanded++;
    }

    private void OnHit(SessionPlayer from, PacketReader reader) {
        var to = reader.ReadUShort();
        var sideByte = reader.ReadByte();
        if (from == null || from.IsLocal || _session == null || to != _session.LocalId || from.Id != _opponent) {
            return;
        }

        var now = Time.unscaledTime;
        var hero = HeroController.instance;
        var pd = PlayerData.instance;
        if (now - _lastHitTaken < HitCooldown * 0.5f || hero == null || pd == null || hero.cState.dead ||
            _revive?.IsDowned == true || BossSceneController.IsBossScene) {
            return;
        }

        _lastHitTaken = now;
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
            EnsureTarget();
            return;
        }

        DestroyTarget();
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

    /// <summary>El blanco en la marioneta del rival (se rehace si la marioneta cambió, p. ej. tras cambiar de sala).</summary>
    private void EnsureTarget() {
        if (_players == null || !_players.TryGetAvatarObject(_opponent, out var body)) {
            DestroyTarget();
            return;
        }

        if (_target != null && _target.transform.parent == body.transform) {
            return;
        }

        DestroyTarget();
        _target = new GameObject("HKMultiplayer duel target") { layer = EnemyLayer };
        _target.transform.SetParent(body.transform, false);
        var scale = body.transform.lossyScale;
        var box = _target.AddComponent<BoxCollider2D>();
        box.isTrigger = true;
        // Más o menos el tamaño del caballero, en unidades del mundo sea cual sea la escala de la marioneta
        box.size = new Vector2(0.8f / Mathf.Max(0.01f, Mathf.Abs(scale.x)), 1.4f / Mathf.Max(0.01f, Mathf.Abs(scale.y)));
        var body2D = _target.AddComponent<Rigidbody2D>();
        body2D.bodyType = RigidbodyType2D.Kinematic;
        body2D.simulated = true;
        _target.AddComponent<DuelTarget>();
    }

    private void DestroyTarget() {
        if (_target != null) {
            Object.Destroy(_target);
        }

        _target = null;
    }

    private string NameOf(ushort id) =>
        _session != null && _session.TryGetPlayer(id, out var player) && player.Name.Length > 0
            ? player.Name
            : Lang.F("jugador {0}", "player {0}", id);

    public string Describe() =>
        $"duelo[rival={_opponent} retó={Inviter} retado={Invited} dados={HitsLanded} recibidos={HitsTaken} máscaras-quitadas={_taken} " +
        $"blanco={(_target != null ? _target.transform.position.ToString("F1") : "-")} golpes={DuelTarget.Hits} " +
        $"último={DuelTarget.LastHit}]";
}

/// <summary>El blanco del duelo en la marioneta del rival: recibe los ataques del caballero como un enemigo.</summary>
internal sealed class DuelTarget : MonoBehaviour, IHitResponder {
    /// <summary>Diagnóstico: golpes que le llegaron y el último.</summary>
    public static int Hits;

    public static string LastHit = "-";

    public void Hit(HitInstance damageInstance) {
        Hits++;
        LastHit = $"{damageInstance.AttackType} {damageInstance.DamageDealt}";
        try {
            FriendlyDuel.Active?.LandHit(damageInstance, transform.position);
        } catch (Exception e) {
            Log.Error($"Duelo: un golpe al rival: {e}");
        }
    }
}
