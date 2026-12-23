using HKMultiplayer.Util;
using System.Collections.Generic;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using UnityEngine;

namespace HKMultiplayer.Game.Players;

/// <summary>
/// Sincroniza a los jugadores: envía el estado del caballero local a 60 Hz (menos si está quieto) y dibuja a los
/// remotos que están en la misma sala, interpolados con <see cref="SnapshotBuffer"/>. Sin memoria nueva por frame.
/// </summary>
internal sealed class PlayerSync {
    /// <summary>Si el jugador está quieto, se repite su estado cada tantos ticks (para que se sepa que sigue ahí).</summary>
    private const int IdleResendTicks = 6;

    private sealed class Remote {
        public SessionPlayer Player;
        public readonly SnapshotBuffer Buffer = new();
        public RemoteAvatar Avatar;
    }

    /// <summary>
    /// Corrige la altura de un compañero que pisa algo que se mueve (un ascensor): devuelve true y la altura buena.
    /// </summary>
    public delegate bool RideAdjust(ushort playerId, float x, float y, out float rideY);

    /// <summary>La pone la sincronización de los objetos que se mueven (ascensores); null si no hay.</summary>
    public RideAdjust Ride { get; set; }

    private readonly Dictionary<ushort, Remote> _remotes = new();
    private readonly MessageHandler _onState;

    /// <summary>Efectos de las acciones de cada jugador (tajos, hechizos, dash...).</summary>
    private readonly PlayerEffects _effects = new();

    /// <summary>El pasto y las telas que se mueven al paso de los avatares (sin red).</summary>
    private readonly PartnerGrass _grass = new();

    /// <summary>El agua y el ácido en los que se nada, que salpican al paso de los avatares (sin red).</summary>
    private readonly PartnerWater _water = new();

    /// <summary>El banco trampa de la Aldea Distante con un compañero atrapado (sin red).</summary>
    private readonly PartnerSpiderBench _spiderBench = new();

    /// <summary>Palomas y escombros que reaccionan al paso de los avatares (sin red).</summary>
    private readonly PartnerAmbient _ambient = new();

    /// <summary>En las salas oscuras, un agujero de luz alrededor de cada compañero (como el del caballero local).</summary>
    private readonly PartnerDarkness _darkness = new();

    /// <summary>Las plataformas de los sueños que se encienden también bajo los compañeros (sin red).</summary>
    private readonly PartnerDreamPlatforms _dreamPlatforms = new();

    private readonly List<Vector3> _darknessPartners = new();
    private GameSession _session;

    // Jugador local
    private HeroController _hero;
    private tk2dSprite _heroSprite;
    private MeshRenderer _heroRenderer;

    /// <summary>Humo del aura de Defender's Crest del caballero local (su FSM enciende y apaga su emisión).</summary>
    private ParticleSystem _heroDungAura;
    private HeroSprites _sprites;
    private uint _tick;
    private PlayerSnapshot _lastSent;
    private uint _lastSentTick;
    private bool _hasLastSent;

    private string _localScene = string.Empty;
    private ushort _localSceneHash;

    private PlayerSnapshot _incoming;
    private Font _font;

    public PlayerSync() {
        _onState = OnState;
    }

    /// <summary>Número de jugadores remotos dibujados en la sala.</summary>
    public int VisibleCount { get; private set; }

    public void Attach(GameSession session) {
        _session = session;
        session.On(MessageType.PlayerState, _onState);
        session.PlayerJoined += OnPlayerJoined;
        session.PlayerLeft += OnPlayerLeft;
        session.PlayerSceneChanged += OnPlayerSceneChanged;
        _effects.Attach(session, this);
        _dreamPlatforms.Attach();
        foreach (var player in session.Players) {
            if (!player.IsLocal) {
                OnPlayerJoined(player);
            }
        }
    }

    public void Detach() {
        if (_session != null) {
            _session.On(MessageType.PlayerState, null);
            _session.PlayerJoined -= OnPlayerJoined;
            _session.PlayerLeft -= OnPlayerLeft;
            _session.PlayerSceneChanged -= OnPlayerSceneChanged;
            _session = null;
        }

        // Antes que los avatares: sus efectos van pegados a ellos
        _effects.Detach();
        _grass.Destroy();
        _water.Destroy();
        _ambient.Destroy();
        _darkness.Destroy();
        _dreamPlatforms.Detach();
        foreach (var remote in _remotes.Values) {
            remote.Avatar?.Destroy();
        }

        _remotes.Clear();
        _hasLastSent = false;
    }

    /// <summary>Busca un jugador remoto por id (para el diagnóstico y para otras capas).</summary>
    public bool TryGetAvatarPosition(ushort id, out Vector3 position) {
        if (_remotes.TryGetValue(id, out var remote) && remote.Avatar != null) {
            position = remote.Avatar.Position;
            return true;
        }

        position = default;
        return false;
    }

    /// <summary>Objeto del avatar de un jugador remoto dibujado en la sala.</summary>
    /// <summary>Avatar del jugador remoto en la sala (null si no se dibuja).</summary>
    public RemoteAvatar AvatarOf(ushort id) => _remotes.TryGetValue(id, out var remote) ? remote.Avatar : null;

    public bool TryGetAvatarObject(ushort id, out GameObject avatar) {
        avatar = _remotes.TryGetValue(id, out var remote) && remote.Avatar != null ? remote.Avatar.Root : null;
        return avatar != null;
    }

    /// <summary>Si algún jugador remoto está en la sala del local (si no, no hace falta enviar sus efectos).</summary>
    public bool AnyRemoteInScene() {
        if (_localScene.Length == 0) {
            return false;
        }

        foreach (var remote in _remotes.Values) {
            if (remote.Player.Scene == _localScene) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Efectos enviados, recibidos y reproducidos.</summary>
    public string DescribeEffects() => $"efectos enviados={_effects.Sent} recibidos={_effects.Received} reproducidos={_effects.Played} " +
                                       $"descartados={_effects.Discarded} esperando={_effects.Waiting} " +
                                       $"amuletos: {_effects.DescribeCharms()} pasto={_grass.GrassCount} " +
                                       $"empujes={_grass.Pushes} plataformas={_dreamPlatforms.PlatformCount} " +
                                       $"encendidas={_dreamPlatforms.Shown} agua={_water.RegionCount} " +
                                       $"salpicaduras={_water.Splashes} palomas={_ambient.Scared} " +
                                       $"escombros={_ambient.Pushed} setas={_ambient.Bounced} escarabajos={_ambient.Startled} ambiente={_ambient.Describe()}";

    public void ResetEffectCounters() => _effects.ResetCounters();

    /// <summary>Primer jugador remoto dibujado en la sala (0 si ninguno).</summary>
    public ushort FirstVisibleId() {
        foreach (var pair in _remotes) {
            if (pair.Value.Avatar != null) {
                return pair.Key;
            }
        }

        return 0;
    }

    /// <summary>Retraso y variación del búfer de un jugador, en ticks (para el diagnóstico).</summary>
    public bool TryGetBufferStats(ushort id, out double delay, out double jitter) {
        if (_remotes.TryGetValue(id, out var remote)) {
            delay = remote.Buffer.Delay;
            jitter = remote.Buffer.Jitter;
            return true;
        }

        delay = jitter = 0;
        return false;
    }

    /// <summary>Búfer de un jugador (diagnóstico).</summary>
    internal SnapshotBuffer BufferOf(ushort id) => _remotes.TryGetValue(id, out var remote) ? remote.Buffer : null;

    /// <summary>Huella de la sala local (0 si no se está jugando).</summary>
    public ushort LocalSceneHash => _localSceneHash;

    /// <summary>La sala local cambió (vacía si no se está jugando).</summary>
    public void SetLocalScene(string scene) {
        if (scene == _localScene) {
            return;
        }

        _localScene = scene;
        _localSceneHash = PlayerSnapshot.HashScene(scene);
        _hasLastSent = false;
        _seat = null;
        _shifted = false;
        _grass.SetScene(scene);
        _water.SetScene(scene);
        _spiderBench.SetScene(scene);
        _ambient.SetScene(scene);
        _dreamPlatforms.SetScene(scene);
        foreach (var remote in _remotes.Values) {
            remote.Buffer.Clear();
            DestroyAvatar(remote);
        }
    }

    // =====================================================================================================
    // Jugador local → red
    // =====================================================================================================

    /// <summary>Envía el estado del caballero local si toca. Llamar en LateUpdate, antes de actualizar la red.</summary>
    public void SendLocalState(double time) {
        if (_localScene.Length > 0) {
            _effects.UpdateLocal();
        }

        var tickNow = (uint) (time * NetConstants.TickRate);
        if (tickNow == _tick) {
            return;
        }

        _tick = tickNow;
        if (_session == null || !_session.CanSend || _localScene.Length == 0 || !RefreshHero()) {
            return;
        }

        var position = _hero.transform.position;
        var state = new PlayerSnapshot {
            Tick = _tick,
            SceneHash = _localSceneHash,
            X = position.x,
            Y = position.y,
            FacingRight = _hero.transform.localScale.x < 0f,
            Visible = _heroRenderer == null || _heroRenderer.enabled && !_heroRenderer.forceRenderingOff,
            DungAura = _heroDungAura != null && _heroDungAura.gameObject.activeInHierarchy &&
                       _heroDungAura.emission.enabled,
            Invulnerable = _hero.cState.invulnerable,
            AtBench = SittingOnBench(),
            OnGround = _hero.cState.onGround,
            Collection = _sprites.IndexOf(_heroSprite.Collection),
            SpriteId = (ushort) _heroSprite.spriteId
        };

        if (_hasLastSent && state.SameLook(_lastSent) && _tick - _lastSentTick < IdleResendTicks) {
            return;
        }

        var writer = _session.Begin(MessageType.PlayerState);
        state.Write(writer);
        _session.End();
        _lastSent = state;
        _lastSentTick = _tick;
        _hasLastSent = true;
    }

    private bool RefreshHero() {
        var hero = Knight.Instance;
        if (hero == null) {
            _hero = null;
            return false;
        }

        if (hero != _hero) {
            _hero = hero;
            _heroSprite = hero.GetComponent<tk2dSprite>();
            _heroRenderer = hero.GetComponent<MeshRenderer>();
            _heroDungAura = hero.transform.Find(CharmTemplates.DungAuraPath + "/Particle 1")?.GetComponent<ParticleSystem>();
            var animator = hero.GetComponent<tk2dSpriteAnimator>();
            if (_sprites == null && animator != null && animator.Library != null) {
                _sprites = new HeroSprites(animator.Library);
            }
        }

        return _heroSprite != null && _sprites != null;
    }

    // =====================================================================================================
    // Red → jugadores remotos
    // =====================================================================================================

    private void OnState(SessionPlayer from, PacketReader reader) {
        _incoming.Read(reader);
        if (!_remotes.TryGetValue(from.Id, out var remote)) {
            return;
        }

        // De otra sala (llegó justo al cambiar): no se dibuja aquí
        if (_incoming.SceneHash != _localSceneHash || _localSceneHash == 0) {
            return;
        }

        // Tras un parón de este PC los paquetes llegan juntos: no es variación de la red
        remote.Buffer.Add(_incoming, Time.unscaledTimeAsDouble, Time.unscaledDeltaTime < 0.1f);
    }

    /// <summary>Distancia entre dos caballeros sentados en el mismo banco (cada uno en una mitad).</summary>
    private const float BenchGap = 1.1f;

    /// <summary>
    /// Hasta dónde del sitio del banco cuenta un compañero sentado como sentado en este mismo banco. Con 8 jugadores
    /// (experimental) los de los extremos quedan a 7 × <see cref="BenchGap"/> / 2 (3,85) del centro: con 2,5 dejaban de
    /// contar desde 6 y el reparto de sitios cambiaba de un frame a otro.
    /// </summary>
    private const float BenchReach = 4.4f;

    /// <summary>Dónde sentó el juego a este caballero (el centro del banco), o null si no está sentado.</summary>
    private Vector2? _seat;

    /// <summary>Si este caballero está corrido de ese centro por compartir el banco.</summary>
    private bool _shifted;

    /// <summary>Desde cuándo está sentado (el juego tarda un momento en colocarlo en el banco).</summary>
    private float _seatedAt;

    /// <summary>Lo que se espera tras sentarse para tomar el centro del banco: antes el juego aún lo está colocando.</summary>
    private const float SeatSettle = 0.6f;

    private readonly List<ushort> _seatedIds = new();
    private readonly List<(Remote Remote, PlayerSnapshot State)> _sampled = new();

    /// <summary>
    /// Sentados en el mismo banco, cada uno ocupa su sitio en él y no quedan uno encima del otro: se reparten alrededor
    /// del centro por número de jugador (el menor a la izquierda), así todos los PCs los ven igual. Este caballero se
    /// corre a su sitio y a los compañeros se les dibuja en el suyo; al quedarse solo vuelve al centro.
    /// </summary>
    private void ShareBench() {
        if (!SittingOnBench() || _session == null) {
            _seat = null;
            _shifted = false;
            return;
        }

        var position = _hero.transform.position;
        if (_seat == null) {
            _seatedAt = Time.unscaledTime;
        }

        // Recién sentado: el centro sigue al caballero hasta que el juego lo deja quieto en el banco
        if (Time.unscaledTime - _seatedAt < SeatSettle) {
            _seat = new Vector2(position.x, position.y);
            return;
        }

        _seatedIds.Clear();
        _seatedIds.Add(_session.LocalId);
        if (_seat is { } seat) {
            foreach (var (remote, state) in _sampled) {
                if (state.AtBench && Mathf.Abs(state.X - seat.x) <= BenchReach && Mathf.Abs(state.Y - seat.y) <= 1.5f) {
                    _seatedIds.Add(remote.Player.Id);
                }
            }
        }

        // Solo: el juego lo sentó en el centro y ese es el sitio del banco (si estaba corrido, vuelve a él)
        if (_seatedIds.Count == 1) {
            if (_shifted && _seat is { } alone) {
                _hero.transform.position = new Vector3(alone.x, position.y, position.z);
                _shifted = false;
            } else {
                _seat = new Vector2(position.x, position.y);
            }

            return;
        }

        _seatedIds.Sort();
        var (start, gap) = BenchSpread(_seat.Value, _seatedIds.Count);
        var x = start + _seatedIds.IndexOf(_session.LocalId) * gap;
        if (Mathf.Abs(position.x - x) > 0.01f) {
            _hero.transform.position = new Vector3(x, position.y, position.z);
        }

        _shifted = true;

        for (var i = 0; i < _sampled.Count; i++) {
            var (remote, state) = _sampled[i];
            var index = _seatedIds.IndexOf(remote.Player.Id);
            if (index >= 0) {
                state.X = start + index * gap;
                _sampled[i] = (remote, state);
            }
        }
    }

    /// <summary>Hueco que se deja entre el caballero de un extremo del banco y la pared.</summary>
    private const float BenchWallMargin = 0.45f;

    /// <summary>Lo más juntos que se sientan si no caben (antes de eso se pisan un poco).</summary>
    private const float MinBenchGap = 0.4f;

    /// <summary>
    /// Dónde se sienta el primero (el de número menor) y cuánto separa a cada uno, sin meter a nadie en la pared: con
    /// cuatro, los de los extremos quedaban a 1,65 del centro aunque hubiera una pared más cerca (hay bancos en rincones).
    /// Si no caben con la separación normal, se juntan; si el banco está pegado a una pared, se corren hacia el otro lado.
    /// </summary>
    private static (float Start, float Gap) BenchSpread(Vector2 seat, int count) {
        var mask = LayerMask.GetMask("Terrain");
        if (mask == 0) {
            mask = 1 << 8;
        }

        var reach = (count - 1) * BenchGap + 1f;
        var left = Physics2D.Raycast(seat, Vector2.left, reach, mask);
        var right = Physics2D.Raycast(seat, Vector2.right, reach, mask);
        // Una que empieza dentro de un collider (distancia 0) no es una pared al lado
        var minX = (left.collider != null && left.distance > 0.05f ? left.point.x : seat.x - reach) + BenchWallMargin;
        var maxX = (right.collider != null && right.distance > 0.05f ? right.point.x : seat.x + reach) - BenchWallMargin;
        var gap = BenchGap;
        if (count > 1 && maxX - minX < (count - 1) * gap) {
            gap = Mathf.Max(MinBenchGap, (maxX - minX) / (count - 1));
        }

        var span = (count - 1) * gap;
        var start = seat.x - span * 0.5f;
        // Corrido hacia el lado libre si un extremo toca la pared (si no caben ni juntos, centrados)
        if (span <= maxX - minX) {
            start = Mathf.Clamp(start, minX, maxX - span);
        }

        return (start, gap);
    }

    /// <summary>
    /// Si este caballero está sentado en un banco: `atBench` y el banco con su control. `atBench` solo no basta: el juego
    /// no lo quita si se sale de la sala sin levantarse (un viaje directo a otra sala), y el caballero se quedaba clavado.
    /// </summary>
    private bool SittingOnBench() =>
        PlayerData.instance is { atBench: true } && _hero != null && _hero.controlReqlinquished;

    /// <summary>Dibuja a los remotos de la sala. Llamar en LateUpdate, después de actualizar la red.</summary>
    public void UpdateAvatars() {
        var time = Time.unscaledTimeAsDouble;
        var visible = 0;
        var heroReady = RefreshHero();
        var z = heroReady ? _hero.transform.position.z : 0f;
        var showNames = Features.HostSettings.Current.ShowNames;
        var hudHidden = UI.HudCanvas.GameHudHidden();
        _sampled.Clear();
        foreach (var remote in _remotes.Values) {
            // Un caído no se dibuja: se ve su cuerpo (Features.Revive) y su caballero va oculto pegado al compañero
            var sameScene = heroReady && _localScene.Length > 0 && remote.Player.Scene == _localScene &&
                            !Features.PartyState.IsDown(remote.Player.Id);
            if (!sameScene) {
                if (remote.Avatar != null) {
                    DestroyAvatar(remote);
                    remote.Buffer.Clear();
                }

                continue;
            }

            if (remote.Buffer.Sample(time, out var state)) {
                _sampled.Add((remote, state));
            }
        }

        if (heroReady && _session != null) {
            if (!FrameCost.IsVisible()) {
                PrepareNext();
            }

            if (_localScene.Length > 0) {
                _grass.ScanIfDue();
                _water.ScanIfDue();
                _ambient.ScanIfDue();
            }
        }

        ShareBench();
        _darknessPartners.Clear();
        // En el final de la Radiancia Absoluta cada PC sigue su propia escena (el caballero se parte en la suya): los de
        // los compañeros, que en sus PCs van por otro momento de la escena, se veían de pie en medio de ella
        var finale = Scene.EnemySync.FinaleRunning;
        _spiderBench.Begin();
        foreach (var (remote, sampled) in _sampled) {
            var state = sampled;
            if (finale) {
                state.Visible = false;
            }

            // De pie en un ascensor que se mueve: sobre el ascensor de este PC, no a la altura retrasada que llega
            if (state.OnGround && Ride != null && Ride(remote.Player.Id, state.X, state.Y, out var rideY)) {
                state.Y = rideY;
            }

            var step = FrameCost.Now;
            remote.Avatar ??= new RemoteAvatar(remote.Player.Name, _hero, Font);
            step = FrameCost.Step("crear muñeco", step);
            // Sin nombre si su caballero no se ve o el juego esconde su HUD (cinemáticas, el final de la Radiancia Absoluta,
            // diálogos): los nombres seguían flotando sobre la escena
            remote.Avatar.SetNameVisible(showNames && state.Visible && !hudHidden);
            remote.Avatar.Apply(state, _sprites, z);
            remote.Avatar.UpdateLight(_hero);
            step = FrameCost.Step("dibujar muñeco", step);
            _effects.UpdateRemote(remote.Player, remote.Avatar, remote.Buffer.RenderTick);
            step = FrameCost.Step("efectos del muñeco", step);
            _spiderBench.Touch(remote.Avatar.Position, state.Visible);
            if (state.Visible) {
                _grass.Touch(remote.Player.Id, remote.Avatar.Position);
                _water.Touch(remote.Player.Id, remote.Avatar.Position);
                _ambient.Touch(remote.Player.Id, remote.Avatar.Position, remote.Avatar.Root.transform);
                _darknessPartners.Add(remote.Avatar.Position);
            }

            FrameCost.Step("hierba, agua y bichos", step);
            visible++;
        }

        _spiderBench.End();
        var last = FrameCost.Now;
        _darkness.Update(heroReady ? _hero : null, _darknessPartners);
        last = FrameCost.Step("oscuridad", last);
        _dreamPlatforms.Update(heroReady ? _hero : null, _darknessPartners);
        FrameCost.Step("plataformas de sueño", last);

        VisibleCount = visible;
    }

    /// <summary>El muñeco ya se creó una vez: el siguiente no cuesta nada.</summary>
    private bool _avatarReady;

    /// <summary>
    /// Con la pantalla en negro, deja listo lo que necesita un compañero que llegue a esta sala: la letra de su nombre, un
    /// primer muñeco y sus efectos. Crearlo todo al llegar paraba el juego 90 ms. Una cosa por frame.
    /// </summary>
    private void PrepareNext() {
        if (_font == null) {
            _ = Font;
            return;
        }

        if (!_avatarReady) {
            _avatarReady = true;
            var avatar = new RemoteAvatar(string.Empty, _hero, _font);
            avatar.SetNameVisible(false);
            avatar.UpdateLight(_hero);
            avatar.Destroy();
            return;
        }

        if (_effects.PrepareSpare()) {
            // Encenderlos la primera vez también cuesta (cada objeto se prepara entonces): se ensaya con un muñeco que se tira
            var avatar = new RemoteAvatar(string.Empty, _hero, null);
            _effects.RehearseSpare(avatar);
            avatar.Destroy();
        }
    }

    private Font Font {
        get {
            if (_font == null) {
                // Unity 6 renombró la fuente integrada; se prueban los dos nombres
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (_font == null) {
                    _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                }
            }

            return _font;
        }
    }

    private void DestroyAvatar(Remote remote) {
        // Sus efectos se aparcan antes: si no, se destruirían con él
        _effects.Release(remote.Player.Id);
        _grass.Forget(remote.Player.Id);
        _water.Forget(remote.Player.Id);
        _ambient.Forget(remote.Player.Id);
        remote.Avatar?.Destroy();
        remote.Avatar = null;
    }

    private void OnPlayerJoined(SessionPlayer player) {
        if (!player.IsLocal && !_remotes.ContainsKey(player.Id)) {
            _remotes[player.Id] = new Remote { Player = player };
        }
    }

    private void OnPlayerLeft(SessionPlayer player) {
        if (_remotes.TryGetValue(player.Id, out var remote)) {
            DestroyAvatar(remote);
            _remotes.Remove(player.Id);
            _effects.Forget(player.Id);
        }
    }

    private void OnPlayerSceneChanged(SessionPlayer player) {
        if (!player.IsLocal && _remotes.TryGetValue(player.Id, out var remote)) {
            remote.Buffer.Clear();
            DestroyAvatar(remote);
        }
    }
}
