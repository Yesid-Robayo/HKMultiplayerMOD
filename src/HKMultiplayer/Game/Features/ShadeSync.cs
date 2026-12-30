using System.Collections;
using System.Collections.Generic;
using HKMultiplayer.Game.Scene;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Sombras compartidas: cada sombra la mueve un solo PC y en los demás de la sala es una marioneta que la sigue (sitio,
/// giro, animación y aguijonazo), así que todos la ven en el mismo sitio y haciendo lo mismo. La mueve su dueño si está en
/// la sala (es la del juego); si no, quien manda en la sala, con una copia de la del juego que tiene su lógica y lee los
/// datos del dueño (vida, hechizos, aguijón; sin la muerte por aguijón onírico). Un golpe a la marioneta va al PC que la
/// mueve y quita vida allí. Si muere la de su dueño, la recupera por la vía normal; si muere una copia, el dueño mata su
/// propia sombra y recupera geo y alma, aunque esté en otra sala ("Recuperaste tu sombra gracias a X"). El host acepta
/// solo el primer aviso (el geo no se cobra dos veces). La sombra de quien no está conectado no se ve.
/// </summary>
internal sealed class ShadeSync {
    /// <summary>Sombra de un jugador (jugador → host → los demás, con el dueño delante).</summary>
    public const MessageType ShadeState = (MessageType) 82;

    /// <summary>El jugador local mató la copia de la sombra de otro (→ host), con quién le dio el último golpe.</summary>
    public const MessageType ShadeKilled = (MessageType) 83;

    /// <summary>Un compañero mató tu sombra: recupérala (host → dueño, con el nombre de quien la mató).</summary>
    public const MessageType KillYourShade = (MessageType) 84;

    /// <summary>Dónde está y qué hace la sombra de un jugador (PC que la mueve → sala), para sus marionetas.</summary>
    public const MessageType ShadeMotion = (MessageType) 144;

    /// <summary>Golpe a la marioneta de una sombra (→ sala; lo aplica el PC que la mueve).</summary>
    public const MessageType ShadeHit = (MessageType) 145;

    /// <summary>Veces por segundo que el PC que mueve una sombra dice dónde está, si hay alguien más en la sala.</summary>
    private const float MotionRate = 15f;

    /// <summary>Rapidez con la que la marioneta alcanza el último sitio recibido (por segundo).</summary>
    private const float PuppetFollow = 14f;

    /// <summary>Datos enteros de la partida que lee la lógica de la sombra ("Shade Control").</summary>
    private static readonly string[] StatNames = {
        "shadeHealth", "shadeMP", "shadeFireballLevel", "shadeQuakeLevel", "shadeScreamLevel", "shadeSpecialType",
        "nailDamage", "royalCharmState"
    };

    private const float PollSeconds = 1f;

    /// <summary>Prefijo de las copias: empieza como la sombra del juego para que no se tomen por enemigos compartidos.</summary>
    private const string CopyName = "Hollow Shade Coop ";

    /// <summary>La sombra de un jugador tal como la cuenta su dueño.</summary>
    private sealed class State {
        public ushort Owner;
        public bool HasShade;
        public string Scene = string.Empty;
        public float X;
        public float Y;
        public readonly int[] Stats = new int[StatNames.Length];
        public string MapZone = string.Empty;

        /// <summary>Copia en esta sala (null si no hay).</summary>
        public GameObject Copy;

        /// <summary>Si la copia es una marioneta (la mueve otro PC) o tiene su lógica (la mueve este).</summary>
        public bool Puppet;

        /// <summary>Lo último que dijo el PC que la mueve: sitio, escala en x (el giro), animación, si se ve y su aguijonazo.</summary>
        public bool HasMotion;
        public Vector2 Target;
        public float ScaleX = 1f;
        public int Clip = -1;
        public bool Visible = true;
        public bool Slashing;

        /// <summary>Animación que tiene puesta la marioneta.</summary>
        public int ShownClip = -1;

        public void Write(PacketWriter writer) {
            writer.WriteBool(HasShade);
            writer.WriteString(Scene);
            writer.WriteFloat(X);
            writer.WriteFloat(Y);
            writer.WriteByte((byte) Stats.Length);
            foreach (var stat in Stats) {
                writer.WriteInt(stat);
            }

            writer.WriteString(MapZone);
        }

        public void Read(PacketReader reader) {
            HasShade = reader.ReadBool();
            Scene = reader.ReadString(128);
            X = reader.ReadFloat();
            Y = reader.ReadFloat();
            var count = reader.ReadByte();
            for (var i = 0; i < count; i++) {
                var value = reader.ReadInt();
                if (i < Stats.Length) {
                    Stats[i] = value;
                }
            }

            MapZone = reader.ReadString(64);
        }
    }

    /// <summary>Copias que existen ahora y de quién son (las usan los ganchos de su lógica y de su muerte).</summary>
    private static readonly Dictionary<GameObject, State> Copies = new();

    private static ShadeSync _active;
    private static bool _hooked;

    private readonly Dictionary<ushort, State> _states = new();
    private readonly State _own = new();
    private readonly State _incoming = new();
    private readonly List<GameObject> _scratch = new();
    private readonly MessageHandler _onState;
    private readonly MessageHandler _onKilled;
    private readonly MessageHandler _onKillYours;
    private readonly MessageHandler _onMotion;
    private readonly MessageHandler _onHit;
    private readonly System.Action<SessionPlayer> _onJoined;
    private readonly System.Action<SessionPlayer> _onLeft;
    private GameSession _session;
    private float _nextPoll;
    private bool _ownSent;
    private bool _recovering;
    private float _nextMotion;

    /// <summary>La sombra propia en esta sala (la del juego), buscada como mucho una vez por segundo.</summary>
    private HealthManager _ownShade;
    private float _nextOwnLookup;

    /// <summary>Quién dio el golpe que se está aplicando aquí a una sombra (0: el jugador local).</summary>
    private ushort _hitBy;

    static ShadeSync() {
        MessageRoutes.Register(ShadeState, Route.Server, ReliableChannel.Combat);
        MessageRoutes.Register(ShadeKilled, Route.Server, ReliableChannel.Combat);
        MessageRoutes.Register(KillYourShade, Route.Server, ReliableChannel.Combat);
        MessageRoutes.Register(ShadeMotion, Route.SameScene, reliable: false);
        MessageRoutes.Register(ShadeHit, Route.SameScene, ReliableChannel.Combat);
    }

    public ShadeSync() {
        _onState = OnState;
        _onKilled = OnKilled;
        _onKillYours = OnKillYours;
        _onMotion = OnMotion;
        _onHit = OnHit;
        _onJoined = OnPlayerJoined;
        _onLeft = OnPlayerLeft;
    }

    /// <summary>Si el objeto es la copia de la sombra de un compañero.</summary>
    public static bool IsRemoteShade(GameObject shade) => shade != null && Copies.ContainsKey(shade);

    public void Attach(GameSession session) {
        _session = session;
        _active = this;
        _ownSent = false;
        _states.Clear();
        session.On(ShadeState, _onState);
        session.On(ShadeKilled, _onKilled);
        session.On(KillYourShade, _onKillYours);
        session.On(ShadeMotion, _onMotion);
        session.On(ShadeHit, _onHit);
        session.PlayerJoined += _onJoined;
        session.PlayerLeft += _onLeft;
    }

    public void Detach() {
        if (_session != null) {
            _session.On(ShadeState, null);
            _session.On(ShadeKilled, null);
            _session.On(KillYourShade, null);
            _session.On(ShadeMotion, null);
            _session.On(ShadeHit, null);
            _session.PlayerJoined -= _onJoined;
            _session.PlayerLeft -= _onLeft;
            _session = null;
        }

        if (_spareHolder != null) {
            Object.Destroy(_spareHolder);
            _spareHolder = _spare = null;
        }

        foreach (var state in _states.Values) {
            DestroyCopy(state);
        }

        _states.Clear();
        if (_active == this) {
            _active = null;
        }
    }

    // =====================================================================================================
    // Ganchos: la copia lee los datos de su dueño y su muerte avisa al dueño
    // =====================================================================================================

    /// <summary>Se llama al cargar el mod, antes de que el juego compile lo que llama a estos métodos.</summary>
    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.HutongGames.PlayMaker.Actions.GetPlayerDataInt.OnEnter += (orig, self) => {
            if (TryGetStat(self.Fsm.GameObject, self.intName.Value, out var value)) {
                self.storeValue.Value = value;
                self.Finish();
                return;
            }

            orig(self);
        };
        On.HutongGames.PlayMaker.Actions.GetPlayerDataString.OnEnter += (orig, self) => {
            if (self.stringName.Value == "shadeMapZone" && self.Fsm.GameObject != null &&
                Copies.TryGetValue(self.Fsm.GameObject, out var state) && state.MapZone.Length > 0) {
                self.storeValue.Value = state.MapZone;
                self.Finish();
                return;
            }

            orig(self);
        };

        // La copia no muere por la vía normal (daría el geo y el alma al jugador local): se avisa al dueño. La marioneta no
        // muere aquí: solo en el PC que la mueve
        On.HealthManager.Die += (orig, self, direction, attackType, ignoreEvasion) => {
            if (Copies.TryGetValue(self.gameObject, out var state)) {
                if (!state.Puppet) {
                    _active?.OnCopyKilled(self.gameObject, state);
                }

                return;
            }

            orig(self, direction, attackType, ignoreEvasion);
            // La propia murió: se avisa enseguida a los demás (sus marionetas se ven morir)
            if (_active != null && self.gameObject.name.StartsWith("Hollow Shade", System.StringComparison.Ordinal)) {
                _active._nextPoll = Mathf.Min(_active._nextPoll, Time.unscaledTime + 0.2f);
            }
        };

        // Un golpe de este jugador a la marioneta de una sombra: lo aplica el PC que la mueve; aquí, solo sus efectos y el
        // alma de quien golpea, sin quitarle vida
        On.HealthManager.Hit += (orig, self, hit) => {
            if (_active == null || !Copies.TryGetValue(self.gameObject, out var state) || !state.Puppet) {
                orig(self, hit);
                return;
            }

            if (!EnemySync.IsEvadingHits(self)) {
                _active.SendHit(state.Owner, hit);
            }

            if (self.hp > 0) {
                EnemySync.HitEffectsOnly(self, hit, orig);
            }
        };
    }

    private static bool TryGetStat(GameObject owner, string name, out int value) {
        value = 0;
        if (owner == null || !Copies.TryGetValue(owner, out var state)) {
            return false;
        }

        for (var i = 0; i < StatNames.Length; i++) {
            if (StatNames[i] == name) {
                value = state.Stats[i];
                return true;
            }
        }

        return false;
    }

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    public void Update(string scene) {
        if (_session == null) {
            return;
        }

        var gm = GameManager.instance;
        if (gm != null && Knight.Instance != null && !FrameCost.IsVisible()) {
            PrepareSpare();
        }

        if (gm == null || Knight.Instance == null || gm.IsInSceneTransition || scene.Length == 0) {
            return;
        }

        if (Time.unscaledTime >= _nextPoll) {
            _nextPoll = Time.unscaledTime + PollSeconds;
            ReportOwnShade();
        }

        var sendMotion = Time.unscaledTime >= _nextMotion && _session.CanSend &&
                         MultiplayerRunner.Instance != null && MultiplayerRunner.Instance.Players.AnyRemoteInScene();
        if (sendMotion) {
            _nextMotion = Time.unscaledTime + 1f / MotionRate;
        }

        foreach (var state in _states.Values) {
            // El host apunta también la suya (para validar los avisos), pero esa es la del juego
            var shouldExist = state.HasShade && state.Scene == scene && state.Owner != _session.LocalId;
            if (!shouldExist) {
                if (state.Copy != null) {
                    DestroyCopy(state);
                }

                continue;
            }

            var puppet = ControllerOf(state) != _session.LocalId;
            if (state.Copy == null) {
                Spawn(state, puppet, null);
            } else if (state.Puppet != puppet) {
                // Cambió quién la mueve (su dueño entró o salió, o cambió quién manda en la sala): sigue desde donde está
                var position = state.Copy.transform.position;
                Log.Info($"Sombra de {NameOf(state.Owner)}: {(puppet ? "la mueve otro PC" : "pasa a moverla este PC")}");
                DestroyCopy(state);
                Spawn(state, puppet, position);
            }

            if (state.Copy == null) {
                continue;
            }

            if (state.Puppet) {
                DrivePuppet(state);
            } else if (sendMotion) {
                SendMotion(state.Owner, state.Copy);
            }
        }

        // La propia, la del juego: la mueve este PC y los demás de la sala la ven igual
        if (sendMotion) {
            var own = OwnShadeHere(scene);
            if (own != null) {
                SendMotion(_session.LocalId, own.gameObject);
            }
        }
    }

    /// <summary>
    /// Quién mueve la sombra: su dueño si está en esa sala; si no, quien manda en la sala; si aún no se sabe, el de número
    /// más bajo de los que están en ella. Todos los PCs lo calculan igual con lo que saben de la partida.
    /// </summary>
    private ushort ControllerOf(State state) {
        if (_session.TryGetPlayer(state.Owner, out var owner) && owner.Scene == state.Scene) {
            return state.Owner;
        }

        var sceneOwner = _session.OwnerOf(state.Scene);
        if (sceneOwner != 0 && _session.TryGetPlayer(sceneOwner, out var player) && player.Scene == state.Scene) {
            return sceneOwner;
        }

        ushort lowest = 0;
        foreach (var other in _session.Players) {
            if (other.Scene == state.Scene && (lowest == 0 || other.Id < lowest)) {
                lowest = other.Id;
            }
        }

        return lowest;
    }

    /// <summary>La sombra propia si está en esta sala (la que crea el juego), sin buscarla en cada frame.</summary>
    private HealthManager OwnShadeHere(string scene) {
        var pd = PlayerData.instance;
        if (pd == null || !pd.soulLimited || pd.shadeScene != scene) {
            _ownShade = null;
            return null;
        }

        if (_ownShade != null && !_ownShade.isDead) {
            return _ownShade;
        }

        if (Time.unscaledTime < _nextOwnLookup) {
            return null;
        }

        _nextOwnLookup = Time.unscaledTime + 1f;
        _ownShade = FindOwnShade();
        return _ownShade != null && !_ownShade.isDead ? _ownShade : null;
    }

    /// <summary>Dónde está la sombra que mueve este PC y qué hace, para las marionetas de los demás.</summary>
    private void SendMotion(ushort owner, GameObject shade) {
        var position = shade.transform.position;
        var animator = shade.GetComponent<tk2dSpriteAnimator>();
        var clip = -1;
        if (animator != null && animator.CurrentClip != null && animator.Library != null) {
            clip = animator.Library.GetClipIdByName(animator.CurrentClip.name);
        }

        var renderer = shade.GetComponent<MeshRenderer>();
        var slash = shade.transform.Find("Slash");
        var flags = (byte) ((renderer == null || renderer.enabled ? 1 : 0) | (slash != null && slash.gameObject.activeSelf ? 2 : 0));
        var writer = _session.Begin(ShadeMotion);
        writer.WriteUShort(owner);
        writer.WriteFloat(position.x);
        writer.WriteFloat(position.y);
        writer.WriteFloat(shade.transform.localScale.x);
        writer.WriteShort((short) clip);
        writer.WriteByte(flags);
        _session.End();
    }

    /// <summary>La marioneta va hacia el último sitio recibido y copia giro, animación, si se ve y el aguijonazo.</summary>
    private static void DrivePuppet(State state) {
        if (!state.HasMotion) {
            return;
        }

        var transform = state.Copy.transform;
        var position = transform.position;
        var follow = 1f - Mathf.Exp(-PuppetFollow * Time.deltaTime);
        // Si se quedó muy atrás (cambió quién la mueve o llegó tarde), salta
        var far = Vector2.Distance(position, state.Target) > 8f;
        transform.position = new Vector3(far ? state.Target.x : Mathf.Lerp(position.x, state.Target.x, follow),
            far ? state.Target.y : Mathf.Lerp(position.y, state.Target.y, follow), position.z);
        var scale = transform.localScale;
        if (!Mathf.Approximately(scale.x, state.ScaleX)) {
            transform.localScale = new Vector3(state.ScaleX, scale.y, scale.z);
        }

        var renderer = state.Copy.GetComponent<MeshRenderer>();
        if (renderer != null && renderer.enabled != state.Visible) {
            renderer.enabled = state.Visible;
        }

        var animator = state.Copy.GetComponent<tk2dSpriteAnimator>();
        if (animator != null && animator.Library != null && state.Clip != state.ShownClip && state.Clip >= 0 &&
            state.Clip < animator.Library.clips.Length) {
            animator.Play(animator.Library.clips[state.Clip]);
            state.ShownClip = state.Clip;
        }

        var slash = transform.Find("Slash");
        if (slash != null && slash.gameObject.activeSelf != state.Slashing) {
            slash.gameObject.SetActive(state.Slashing);
            var slashAnimator = state.Slashing ? slash.GetComponent<tk2dSpriteAnimator>() : null;
            if (slashAnimator != null && slashAnimator.GetClipByName("Slash Effect") != null) {
                slashAnimator.Play("Slash Effect");
            }
        }
    }

    /// <summary>Informa al host de la sombra propia cuando aparece, desaparece o cambia.</summary>
    private void ReportOwnShade() {
        var pd = PlayerData.instance;
        if (pd == null || !_session.CanSend) {
            return;
        }

        var hasShade = pd.soulLimited && !string.IsNullOrEmpty(pd.shadeScene) && pd.shadeScene != "None";
        var changed = !_ownSent || hasShade != _own.HasShade;
        if (hasShade) {
            changed |= pd.shadeScene != _own.Scene || !Mathf.Approximately(pd.shadePositionX, _own.X) ||
                       !Mathf.Approximately(pd.shadePositionY, _own.Y) || (pd.shadeMapZone ?? string.Empty) != _own.MapZone;
            for (var i = 0; i < StatNames.Length; i++) {
                var value = pd.GetInt(StatNames[i]);
                changed |= value != _own.Stats[i];
                _own.Stats[i] = value;
            }
        }

        if (!changed) {
            return;
        }

        _own.HasShade = hasShade;
        _own.Scene = hasShade ? pd.shadeScene : string.Empty;
        _own.X = pd.shadePositionX;
        _own.Y = pd.shadePositionY;
        _own.MapZone = pd.shadeMapZone ?? string.Empty;
        _ownSent = true;
        Log.Info(hasShade ? $"Sombra propia en {_own.Scene} ({_own.X:0.0}, {_own.Y:0.0})" : "Sin sombra propia");
        var writer = _session.Begin(ShadeState);
        writer.WriteUShort(_session.LocalId);
        _own.Write(writer);
        _session.End();
    }

    /// <summary>
    /// Crea la copia de la sombra de un compañero. Si la mueve este PC, con la lógica normal de la sombra (ataca al
    /// caballero de este PC), sin la muerte por aguijón onírico. Si la mueve otro, como marioneta: sin lógica ni música,
    /// quieta hasta que llega dónde está.
    /// </summary>
    private void Spawn(State state, bool puppet, Vector3? at) {
        var prefab = GameManager.instance.sm != null ? GameManager.instance.sm.hollowShadeObject : null;
        if (prefab == null) {
            return;
        }

        // Las que se fueron con la sala anterior siguen apuntadas: fuera
        RemoveStale();

        // Dentro de un contenedor inactivo, para apuntarla antes de que su lógica lea los datos de la partida
        var step = FrameCost.Now;
        PrepareSpare();
        var holder = _spareHolder;
        var shade = _spare;
        _spareHolder = _spare = null;
        step = FrameCost.Step("crear la sombra", step);
        shade.name = CopyName + state.Owner;
        foreach (var fsm in shade.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (puppet || fsm.FsmName == "Dreamnail Kill") {
                fsm.enabled = false;
            }
        }

        if (puppet && shade.GetComponent<Rigidbody2D>() is { } body) {
            body.isKinematic = true;
            body.velocity = Vector2.zero;
        }

        // Sin su lógica nadie le pone la vida: la de la marioneta no cuenta (la lleva el PC que la mueve), pero con 0 sus
        // golpes no se verían
        if (puppet && shade.GetComponent<HealthManager>() is { } health) {
            health.hp = Mathf.Max(health.hp, 100);
        }

        Copies[shade] = state;
        state.Puppet = puppet;
        state.ShownClip = -1;
        shade.transform.SetParent(null, false);
        UnitySceneManager.MoveGameObjectToScene(shade, UnitySceneManager.GetActiveScene());
        var z = prefab.transform.position.z;
        var position = at ?? (puppet && state.HasMotion
            ? new Vector3(state.Target.x, state.Target.y, z)
            : FreePosition(new Vector3(state.X, state.Y, z)));
        shade.transform.SetPositionAndRotation(new Vector3(position.x, position.y, z), Quaternion.identity);
        Object.Destroy(holder);
        shade.SetActive(true);
        FrameCost.Step("encender la sombra", step);
        state.Copy = shade;
        Log.Info($"Copia de la sombra de {NameOf(state.Owner)} en ({position.x:0.0}, {position.y:0.0})" +
                 (puppet ? ", la mueve otro PC" : ", la mueve este PC"));
    }

    /// <summary>Una copia de la sombra sin usar todavía, apagada dentro de su contenedor.</summary>
    private GameObject _spare;

    private GameObject _spareHolder;

    /// <summary>
    /// Deja creada la copia de la sombra del próximo compañero que tenga una: crearla a la vista cortaba el juego entre 8 y
    /// 18 ms. Sigue apagada, así que su lógica no hace nada.
    /// </summary>
    private void PrepareSpare() {
        if (_spare != null) {
            return;
        }

        var prefab = GameManager.instance.sm != null ? GameManager.instance.sm.hollowShadeObject : null;
        if (prefab == null) {
            return;
        }

        if (_spareHolder == null) {
            _spareHolder = new GameObject("Sombra de compañero (preparando)");
            _spareHolder.SetActive(false);
            Object.DontDestroyOnLoad(_spareHolder);
        }

        _spare = Object.Instantiate(prefab, _spareHolder.transform);
    }

    /// <summary>
    /// La marioneta de una sombra que murió en el PC que la movía: su animación de muerte y se va. Lo que hace el juego al
    /// morir (el objeto que devuelve el geo) es solo del PC que la movía.
    /// </summary>
    private static void DissolvePuppet(State state) {
        var shade = state.Copy;
        Copies.Remove(shade);
        state.Copy = null;
        foreach (var damage in shade.GetComponentsInChildren<DamageHero>(true)) {
            Object.Destroy(damage);
        }

        foreach (var collider in shade.GetComponentsInChildren<Collider2D>(true)) {
            collider.enabled = false;
        }

        var animator = shade.GetComponent<tk2dSpriteAnimator>();
        if (animator != null && animator.GetClipByName("Death Start") != null) {
            animator.Play("Death Start");
            Object.Destroy(shade, 0.6f);
        } else {
            Object.Destroy(shade);
        }
    }

    /// <summary>Si la sombra propia ya ocupa ese punto, la copia se aparta un poco para que no se vean encimadas.</summary>
    private Vector3 FreePosition(Vector3 position) {
        var pd = PlayerData.instance;
        var scene = UnitySceneManager.GetActiveScene().name;
        for (var i = 0; i < 8; i++) {
            var taken = pd.soulLimited && pd.shadeScene == scene &&
                        Vector2.Distance(new Vector2(pd.shadePositionX, pd.shadePositionY), position) < 1f;
            foreach (var other in _states.Values) {
                taken |= other.Copy != null && Vector2.Distance(other.Copy.transform.position, position) < 1f;
            }

            if (!taken) {
                break;
            }

            position.x += 1.5f;
        }

        return position;
    }

    private static void DestroyCopy(State state) {
        if (state.Copy == null) {
            // Destruida con su sala: se quita del registro
            RemoveStale();
            return;
        }

        Copies.Remove(state.Copy);
        Object.Destroy(state.Copy);
        state.Copy = null;
    }

    private static void RemoveStale() {
        if (Copies.Count == 0) {
            return;
        }

        var stale = _active?._scratch;
        if (stale == null) {
            return;
        }

        stale.Clear();
        foreach (var shade in Copies.Keys) {
            if (shade == null) {
                stale.Add(shade);
            }
        }

        foreach (var shade in stale) {
            Copies.Remove(shade);
        }
    }

    /// <summary>El jugador local mató la copia: se quita y el host avisa al dueño.</summary>
    private void OnCopyKilled(GameObject shade, State state) {
        Copies.Remove(shade);
        state.Copy = null;
        // Hasta que el dueño confirme, no se vuelve a crear
        state.HasShade = false;
        RestoreMusic(shade);
        Object.Destroy(shade);
        var killer = _hitBy != 0 ? _hitBy : _session?.LocalId ?? 0;
        Log.Info($"Copia de la sombra de {NameOf(state.Owner)} derrotada aquí (golpe de {NameOf(killer)})");
        if (_session != null && _session.CanSend) {
            var writer = _session.Begin(ShadeKilled);
            writer.WriteUShort(state.Owner);
            writer.WriteUShort(killer);
            _session.End();
        }
    }

    /// <summary>
    /// La música vuelve a la normal, como en la muerte de la sombra (su estado "Killed" pasa el audio a "Away"). Al
    /// acercarse, la zona de música de la sombra (su hijo "Music Control") lo pasa a "Close" y solo lo devuelve al salir
    /// de ella o al morir la sombra; la copia se destruye sin pasar por su muerte y la música de sombra seguía sonando.
    /// Si otra sombra cercana (la propia) tiene su música puesta, se deja.
    /// </summary>
    private static void RestoreMusic(GameObject shade) {
        foreach (var fsm in PlayMakerFSM.FsmList) {
            if (fsm != null && fsm.FsmName == "Music Control" && fsm.ActiveStateName == "Shade" &&
                !fsm.transform.IsChildOf(shade.transform)) {
                return;
            }
        }

        foreach (var fsm in shade.GetComponents<PlayMakerFSM>()) {
            if (fsm.FsmName != "Shade Control") {
                continue;
            }

            foreach (var state in fsm.FsmStates) {
                if (state.Name != "Killed") {
                    continue;
                }

                foreach (var action in state.Actions) {
                    if (action is HutongGames.PlayMaker.Actions.TransitionToAudioSnapshot transition &&
                        transition.snapshot.Value is UnityEngine.Audio.AudioMixerSnapshot snapshot) {
                        snapshot.TransitionTo(transition.transitionTime.Value);
                        Log.Info("La música de la sombra vuelve a la normal");
                        return;
                    }
                }
            }
        }
    }

    // =====================================================================================================
    // Red
    // =====================================================================================================

    private void OnState(SessionPlayer from, PacketReader reader) {
        var owner = reader.ReadUShort();
        _incoming.Read(reader);
        if (_session == null) {
            return;
        }

        if (_session.IsHost) {
            owner = from.Id;
        } else if (from.Id != GameSession.HostPlayerId) {
            return;
        }

        if (owner != _session.LocalId) {
            Store(owner, _incoming);
        }

        if (_session.IsHost) {
            // El host también apunta la del dueño (para validar después) y la reenvía
            if (owner == _session.LocalId) {
                Store(owner, _incoming);
            }

            ForwardState(_states[owner], from.Id);
        }
    }

    private void Store(ushort owner, State data) {
        if (!_states.TryGetValue(owner, out var state)) {
            state = new State { Owner = owner };
            _states[owner] = state;
        }

        // Una sombra nueva se puede volver a reclamar
        if (data.HasShade && (!state.HasShade || state.Scene != data.Scene)) {
            _claimed.Remove(owner);
        }

        var moved = state.HasShade != data.HasShade || state.Scene != data.Scene || !Mathf.Approximately(state.X, data.X) ||
                    !Mathf.Approximately(state.Y, data.Y);
        var gone = state.HasShade && !data.HasShade;
        state.HasShade = data.HasShade;
        state.Scene = data.Scene;
        state.X = data.X;
        state.Y = data.Y;
        state.MapZone = data.MapZone;
        System.Array.Copy(data.Stats, state.Stats, state.Stats.Length);
        // Si cambió de sitio o ya no existe, la copia actual sobra (se rehace con los datos nuevos). Una marioneta de una
        // sombra que ya no existe murió en el PC que la movía: se ve morir
        if (gone && state.Copy != null && state.Puppet) {
            DissolvePuppet(state);
        } else if (moved) {
            DestroyCopy(state);
        }

        if (moved) {
            state.HasMotion = false;
        }
    }

    /// <summary>El host reenvía la sombra de un jugador a todos menos a su dueño.</summary>
    private void ForwardState(State state, ushort except) {
        foreach (var player in _session.Players) {
            if (player.Connection == null || player.Id == except || player.Id == state.Owner) {
                continue;
            }

            var writer = _session.BeginTo(player, ShadeState);
            writer.WriteUShort(state.Owner);
            state.Write(writer);
            _session.EndTo();
        }
    }

    private void OnKilled(SessionPlayer from, PacketReader reader) {
        var owner = reader.ReadUShort();
        var killerId = reader.ReadUShort();
        // Solo vale el primer aviso por sombra: el geo no se cobra dos veces
        if (_session == null || !_session.IsHost || !_states.TryGetValue(owner, out var state) || !_claimed.Add(owner)) {
            return;
        }

        // Quien le dio el último golpe (puede no ser el PC que la movía); si no es un jugador de la partida, quien avisa
        var killer = killerId != 0 && _session.TryGetPlayer(killerId, out var killerPlayer) ? killerPlayer.Name : from.Name;
        Log.Info($"{killer} mató la sombra de {NameOf(owner)}");
        state.HasShade = false;
        if (state.Copy != null && state.Puppet) {
            DissolvePuppet(state);
        } else {
            DestroyCopy(state);
        }

        // A los demás: ya no hay sombra; al dueño: que la recupere
        ForwardState(state, 0);
        if (owner == _session.LocalId) {
            RecoverOwnShade(killer);
            return;
        }

        var target = PartyState.Current?.Get(owner)?.Player;
        if (target?.Connection != null) {
            var writer = _session.BeginTo(target, KillYourShade);
            writer.WriteString(killer);
            _session.EndTo();
        }
    }

    /// <summary>Dueños cuya sombra ya se dio por muerta (hasta que informen de una nueva).</summary>
    private readonly HashSet<ushort> _claimed = new();

    private void OnKillYours(SessionPlayer from, PacketReader reader) {
        var killer = reader.ReadString(64);
        if (_session != null && !_session.IsHost && from.Id == GameSession.HostPlayerId) {
            RecoverOwnShade(killer);
        }
    }

    private void OnMotion(SessionPlayer from, PacketReader reader) {
        var owner = reader.ReadUShort();
        var x = reader.ReadFloat();
        var y = reader.ReadFloat();
        var scaleX = reader.ReadFloat();
        var clip = reader.ReadShort();
        var flags = reader.ReadByte();
        // La propia la mueve siempre este PC; lo que no es un número razonable se descarta
        if (_session == null || owner == _session.LocalId || !_states.TryGetValue(owner, out var state) ||
            !IsSane(x) || !IsSane(y) || !IsSane(scaleX) || Mathf.Abs(scaleX) > 10f) {
            return;
        }

        state.HasMotion = true;
        state.Target = new Vector2(x, y);
        state.ScaleX = scaleX;
        state.Clip = clip;
        state.Visible = (flags & 1) != 0;
        state.Slashing = (flags & 2) != 0;
    }

    private static bool IsSane(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && Mathf.Abs(value) < 100000f;

    /// <summary>Un golpe de este jugador a la marioneta: a la sala, y lo aplica el PC que mueve esa sombra.</summary>
    private void SendHit(ushort owner, HitInstance hit) {
        if (_session == null || !_session.CanSend) {
            return;
        }

        var writer = _session.Begin(ShadeHit);
        writer.WriteUShort(owner);
        writer.WriteInt(hit.DamageDealt);
        writer.WriteByte((byte) hit.AttackType);
        writer.WriteFloat(hit.Direction);
        writer.WriteFloat(hit.MagnitudeMultiplier);
        writer.WriteFloat(hit.Multiplier);
        writer.WriteBool(hit.IgnoreInvulnerable);
        _session.End();
    }

    private void OnHit(SessionPlayer from, PacketReader reader) {
        var owner = reader.ReadUShort();
        var hit = new HitInstance {
            DamageDealt = Mathf.Clamp(reader.ReadInt(), 0, 1000),
            AttackType = (AttackTypes) reader.ReadByte(),
            Direction = reader.ReadFloat(),
            MagnitudeMultiplier = reader.ReadFloat(),
            Multiplier = reader.ReadFloat(),
            IgnoreInvulnerable = reader.ReadBool()
        };
        if (_session == null || !IsSane(hit.Direction) || !IsSane(hit.MagnitudeMultiplier) || !IsSane(hit.Multiplier)) {
            return;
        }

        hit.Multiplier = Mathf.Clamp(hit.Multiplier, 0f, 10f);
        hit.MagnitudeMultiplier = Mathf.Clamp(hit.MagnitudeMultiplier, 0f, 10f);
        HealthManager target;
        var scene = UnitySceneManager.GetActiveScene().name;
        if (owner == _session.LocalId) {
            // La propia, la del juego
            target = OwnShadeHere(scene) ?? FindOwnShade();
        } else if (_states.TryGetValue(owner, out var state) && state.Copy != null && !state.Puppet) {
            // La copia que mueve este PC
            target = state.Copy.GetComponent<HealthManager>();
        } else {
            // La mueve otro PC (o ya no existe): lo aplica él
            return;
        }

        if (target == null || target.isDead) {
            return;
        }

        hit.Source = MultiplayerRunner.Instance != null && MultiplayerRunner.Instance.Players.TryGetAvatarObject(from.Id, out var avatar)
            ? avatar
            : target.gameObject;
        _hitBy = from.Id;
        try {
            EnemySync.ApplyForeignHit(target, hit, from.Id);
        } finally {
            _hitBy = 0;
        }

        if (owner == _session.LocalId && (target == null || target.isDead || target.hp <= 0)) {
            // La propia murió con su golpe: se recupera aquí por la vía normal del juego
            Log.Info($"{from.Name} mató nuestra sombra aquí");
            if (HostSettings.Current.ShowNotices) {
                Notice.Show(Lang.F("Recuperaste tu sombra gracias a {0}", "You got your shade back thanks to {0}", from.Name), 5f);
            }
        }
    }

    private void OnPlayerJoined(SessionPlayer player) {
        if (_session == null || !_session.IsHost || player.Connection == null) {
            return;
        }

        // Quien entra recibe las sombras que ya había (la del host incluida)
        foreach (var state in _states.Values) {
            if (!state.HasShade || state.Owner == player.Id) {
                continue;
            }

            var writer = _session.BeginTo(player, ShadeState);
            writer.WriteUShort(state.Owner);
            state.Write(writer);
            _session.EndTo();
        }
    }

    private void OnPlayerLeft(SessionPlayer player) {
        if (!_states.TryGetValue(player.Id, out var state)) {
            return;
        }

        // La sombra de quien no está conectado no se ve
        state.HasShade = false;
        DestroyCopy(state);
        _states.Remove(player.Id);
        _claimed.Remove(player.Id);
    }

    // =====================================================================================================
    // Recuperar la propia
    // =====================================================================================================

    private void RecoverOwnShade(string killer) {
        var pd = PlayerData.instance;
        if (pd == null || !pd.soulLimited || _recovering) {
            return;
        }

        Log.Info($"{killer} mató nuestra sombra: se recupera el geo y el alma");
        if (HostSettings.Current.ShowNotices) {
            Notice.Show(Lang.F("Recuperaste tu sombra gracias a {0}", "You got your shade back thanks to {0}", killer), 5f);
        }
        MultiplayerRunner.Instance.StartCoroutine(KillOwnShade());
    }

    /// <summary>
    /// Mata la sombra propia por la vía normal del juego (devuelve el geo, quita la grieta del alma). Si no está en esta
    /// sala, se crea un momento junto al caballero para matarla ahí.
    /// </summary>
    private IEnumerator KillOwnShade() {
        _recovering = true;
        try {
            // Sin caballero o sin sala (en una cinemática, en el ciervo) se espera a tenerlos, como mucho un minuto: antes se
            // rendía sin volver a informar, el host ya la daba por muerta y la sombra desaparecía para los demás sin
            // devolver el geo
            var waitUntil = Time.unscaledTime + 60f;
            while ((Knight.Instance == null || GameManager.instance == null || GameManager.instance.sm == null) &&
                   Time.unscaledTime < waitUntil) {
                yield return new WaitForSecondsRealtime(1f);
            }

            var shade = FindOwnShade();
            if (shade == null) {
                var prefab = GameManager.instance != null && GameManager.instance.sm != null
                    ? GameManager.instance.sm.hollowShadeObject
                    : null;
                var hero = Knight.Instance;
                if (prefab == null || hero == null) {
                    yield break;
                }

                var position = hero.transform.position;
                var spawned = Object.Instantiate(prefab, new Vector3(position.x, position.y + 1.5f, prefab.transform.position.z),
                    Quaternion.identity);
                Disarm(spawned);
                // Su lógica se prepara antes de matarla
                yield return new WaitForSeconds(0.3f);
                shade = spawned != null ? spawned.GetComponent<HealthManager>() : null;
            }

            if (shade != null) {
                shade.Die(0f, AttackTypes.Nail, true);
            }

            // Se informa enseguida de cómo quedó (si no se pudo, la sombra sigue y los demás vuelven a verla)
            yield return new WaitForSeconds(1f);
        } finally {
            _ownSent = false;
            _nextPoll = 0f;
            _recovering = false;
        }
    }

    /// <summary>
    /// Deja sin daño la sombra que se crea junto al caballero solo para matarla: nace encima de él y, en el rato que su
    /// lógica tarda en prepararse, su cuerpo le pegaba (issue #7). Se quita el componente porque su FSM vuelve a fijar
    /// el daño al empezar, y el colisionador porque el caballero daña con cualquiera que lo lleve, encendido o no.
    /// </summary>
    private static void Disarm(GameObject shade) {
        if (shade == null) {
            return;
        }

        foreach (var damage in shade.GetComponentsInChildren<DamageHero>(true)) {
            Object.DestroyImmediate(damage);
        }

        foreach (var collider in shade.GetComponentsInChildren<Collider2D>(true)) {
            collider.enabled = false;
        }
    }

    private static HealthManager FindOwnShade() {
        foreach (var health in HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) {
            if (health.gameObject.name.StartsWith("Hollow Shade", System.StringComparison.Ordinal) &&
                !Copies.ContainsKey(health.gameObject)) {
                return health;
            }
        }

        return null;
    }

    private static string NameOf(ushort id) => PartyState.Current?.Get(id)?.Name ?? id.ToString();

    // =====================================================================================================
    // Diagnóstico
    // =====================================================================================================

    /// <summary>Mata la primera copia de sombra ajena de la sala como si la golpeara el jugador.</summary>
    public bool TestKillCopy() {
        foreach (var pair in Copies) {
            if (pair.Key == null) {
                continue;
            }

            // La marioneta muere en el PC que la mueve: un golpe que la mata
            if (pair.Value.Puppet) {
                SendHit(pair.Value.Owner, new HitInstance {
                    AttackType = AttackTypes.Nail, DamageDealt = 1000, Multiplier = 1f, MagnitudeMultiplier = 1f
                });
            } else {
                pair.Key.GetComponent<HealthManager>().Die(0f, AttackTypes.Nail, true);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Golpe de aguijón del caballero de este PC a la sombra más cercana (la propia o la copia de la de un compañero), por la
    /// vía normal del juego, como al pegarle.
    /// </summary>
    public bool TestHitNearest(int damage) {
        var hero = Knight.Instance;
        if (hero == null) {
            return false;
        }

        HealthManager nearest = null;
        var best = float.MaxValue;
        foreach (var health in HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) {
            if (health.isDead || !health.gameObject.name.StartsWith("Hollow Shade", System.StringComparison.Ordinal)) {
                continue;
            }

            var distance = (health.transform.position - hero.transform.position).sqrMagnitude;
            if (distance < best) {
                best = distance;
                nearest = health;
            }
        }

        if (nearest == null) {
            return false;
        }

        nearest.Hit(new HitInstance {
            Source = hero.gameObject,
            AttackType = AttackTypes.Nail,
            DamageDealt = damage,
            Direction = nearest.transform.position.x >= hero.transform.position.x ? 0f : 180f,
            Multiplier = 1f,
            MagnitudeMultiplier = 1f
        });
        return true;
    }

    public string Describe() {
        var text = new System.Text.StringBuilder();
        text.Append($"propia={(_own.HasShade ? $"{_own.Scene}({_own.X:0.0},{_own.Y:0.0})" : "-")} copias aquí={Copies.Count} ");
        // Dónde está cada sombra de esta sala en este PC (la del juego y las copias)
        var own = FindOwnShade();
        if (own != null) {
            var p = own.transform.position;
            text.Append($"objeto propio=({p.x:0.00},{p.y:0.00}) hp={own.hp} ");
        }

        foreach (var pair in Copies) {
            if (pair.Key != null) {
                var p = pair.Key.transform.position;
                var health = pair.Key.GetComponent<HealthManager>();
                text.Append($"objeto de {NameOf(pair.Value.Owner)}=({p.x:0.00},{p.y:0.00}) hp={(health != null ? health.hp : 0)} " +
                            $"{(pair.Value.Puppet ? "marioneta" : "mueve-aquí")} ");
            }
        }

        foreach (var state in _states.Values) {
            text.Append($"[{NameOf(state.Owner)}: {(state.HasShade ? $"{state.Scene}({state.X:0.0},{state.Y:0.0})" : "-")}" +
                        $"{(state.Copy != null ? " copia" : "")}] ");
        }

        return text.ToString();
    }
}
