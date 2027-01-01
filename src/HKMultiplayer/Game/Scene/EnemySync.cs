using System;
using System.Collections.Generic;
using System.Text;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Util;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;
using HKMultiplayer.UI;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Enemigos compartidos. Cada enemigo lo mueve el PC del jugador más cercano (lo reparte el dueño de la sala, el primero
/// que entró), porque su lógica solo ataca al caballero de su PC. Ese PC lo hace funcionar normal y envía su estado
/// (posición, orientación, animación, piezas) 30 veces por segundo y cada cambio de vida o muerte. En los demás PCs es una
/// marioneta: su lógica (FSM, movimiento, física) se pausa y se dibuja con lo recibido, interpolado; sigue haciendo daño
/// al tocarla.
/// <list type="bullet">
/// <item>Los golpes a una marioneta van al PC que la mueve, que los aplica al enemigo real. El que golpea ve los efectos
/// y gana su alma como siempre; los demás ven el golpe.</item>
/// <item>Al cambiar quién lo mueve, el anterior envía cómo iba y el nuevo lo sigue desde ahí.</item>
/// <item>Lo que crean en combate (proyectiles, crías) aparece también en los demás PCs.</item>
/// <item>Al entrar alguien en la sala, el dueño envía qué enemigos están muertos y su vida: los muertos no
/// reaparecen y los heridos siguen heridos.</item>
/// </list>
/// Los enemigos se identifican por su ruta en la jerarquía de la sala (igual en todos los PCs).
/// </summary>
internal sealed partial class EnemySync {
    public const MessageType EnemyStates = (MessageType) 43;
    public const MessageType EnemyHit = (MessageType) 44;
    public const MessageType EnemyHealth = (MessageType) 45;

    /// <summary>
    /// Daño a una marioneta que no pasa por <c>HealthManager.Hit</c> (marioneta → sala; lo aplica quien la mueve): nubes de
    /// Spore Shroom y Defender's Crest (<c>ApplyExtraDamage</c>), moscas de Flukenest (<c>SpellFluke.DoDamage</c>) y muertes
    /// directas (<c>KillOnContact</c>, plataformas de liana que caen encima).
    /// </summary>
    public const MessageType EnemyDamage = (MessageType) 108;

    /// <summary>Un enemigo real recibió un golpe (dueño → sala): los demás ven el impacto, el destello y oyen el golpe.</summary>
    public const MessageType EnemyHitFx = (MessageType) 61;

    /// <summary>La lógica de un enemigo real entró en un estado con sonido (dueño → sala): las marionetas lo suenan.</summary>
    public const MessageType EnemySound = (MessageType) 62;

    /// <summary>La lógica de un enemigo real creó algo (proyectil, cría, efecto) (dueño → sala).</summary>
    public const MessageType EnemySpawn = (MessageType) 63;

    /// <summary>Una criatura con vida que ya estaba en la sala (quien la mueve → quien entra; mismo formato que EnemySpawn).</summary>
    public const MessageType EnemyCreature = (MessageType) 152;

    /// <summary>Algo creado por un enemigo desapareció en el PC del dueño (dueño → sala).</summary>
    public const MessageType EnemyDespawn = (MessageType) 64;

    /// <summary>Quién mueve cada enemigo (dueño de la sala → sala): el jugador más cercano.</summary>
    public const MessageType EnemyControl = (MessageType) 65;

    /// <summary>Cómo iba un enemigo (estado y números de una FSM) para quien pasa a moverlo.</summary>
    public const MessageType EnemyHandover = (MessageType) 66;

    /// <summary>
    /// Un aviso de fuera del enemigo llegó a su marioneta (parada aquí): el ataque de un jugador ("TAKE DAMAGE"), la zona
    /// de la arena en la que entró el caballero de este PC, la escena de batalla... Se reenvía al PC que lo mueve: con esos
    /// avisos despiertan o reaccionan muchos enemigos (Mamá Gruz dormida, la Vasija Rota al empezar la batalla).
    /// </summary>
    public const MessageType EnemyEvent = (MessageType) 67;

    /// <summary>Números de la FSM que viajan con sus efectos (los de una ráfaga: velocidad, ángulos...).</summary>
    private const int MaxEffectVars = 48;

    private const int MaxEffectVectors = 16;

    /// <summary>
    /// Objetos de las variables que van con cada efecto. La Radiancia Absoluta tiene unos 75 (el Señor de las Sombras, su
    /// mano, el abismo, las plataformas...): con los 16 de los vectores, los de su final no llegaban y en los demás PCs
    /// su escena final salía sin ellos.
    /// </summary>
    private const int MaxEffectObjects = 128;

    /// <summary>Si cada efecto reproducido en una marioneta se registra.</summary>
    private static readonly bool TestMode = HKMultiplayer.Testing.TestDriver.IsEnabled();

    /// <summary>Lo más a menudo que se reenvía el mismo aviso a un mismo enemigo (hay zonas que avisan cada frame).</summary>
    private const float EventForwardInterval = 0.25f;

    /// <summary>Aviso con el que el HealthManager dice a la lógica de un enemigo que su vida llegó a cero.</summary>
    private const string ZeroHpEvent = "ZERO HP";

    /// <summary>Lo que se espera tras ZERO HP para ver si la vida vuelve a subir (cambio de fase).</summary>
    private const float ZeroHpPhaseSeconds = 0.5f;

    /// <summary>Estados de muerte de la lógica de un jefe (la del Falso Caballero: Death Land, Death Open..., Cough).</summary>
    private static bool IsDeathState(string name) =>
        name.StartsWith("Death", StringComparison.Ordinal) || name == "Cough";

    private static bool InDeathState(Enemy enemy) {
        if (enemy.Fsms == null) {
            return false;
        }

        foreach (var fsm in enemy.Fsms) {
            if (fsm != null && fsm.ActiveStateName is { } state && IsDeathState(state)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Piezas que se mueven aparte (hijos con animación o que dañan) (dueño → sala, no fiable).</summary>
    public const MessageType EnemyParts = (MessageType) 68;

    /// <summary>Objetos de la arena que la lógica del enemigo enciende y apaga (al cambiar, y todos a quien entra).</summary>
    public const MessageType EnemyLinked = (MessageType) 69;

    /// <summary>El bicho que soltó un tarro original del Coleccionista: los demás crean una copia que lo sigue.</summary>
    public const MessageType EnemyJar = (MessageType) 71;

    /// <summary>
    /// La lógica de un enemigo real sacó de su jaula un enemigo de la sala que vuelve a ella al morir (las crías de la
    /// Colmena que suelta el Zombie Hive): los demás sacan el mismo de su jaula como copia que lo sigue.
    /// </summary>
    public const MessageType EnemyRelease = (MessageType) 98;

    /// <summary>
    /// Un enemigo que el dueño de la sala no tiene (una parte de la sala que en su PC no se cargó): el dueño reparte los
    /// suyos y a este no lo veía, así que se quedaba con él sin moverlo. Con 0, quien lo envía lo tiene; con un jugador,
    /// lo mueve ese (lo decide el de número más bajo de los que lo tienen, como el dueño: el más cercano) (→ sala).
    /// </summary>
    public const MessageType EnemyOrphan = (MessageType) 115;

    /// <summary>
    /// Tiempo sin reparto ni noticias del dueño para dar por hecho que no tiene el enemigo (su estado llega al menos cada
    /// medio segundo aunque esté quieto, y el reparto se repite cada 2 s).
    /// </summary>
    private const float OrphanSeconds = 5f;

    /// <summary>Tiempo sin noticias de quien mueve la copia de un proyectil para quitarla (ver <see cref="CopyAbandoned"/>).</summary>
    private const float CopySilentSeconds = 3f;

    /// <summary>Hasta dónde se busca la pared de un `Climber` al retomarlo (ver <see cref="PlaceClimber"/>).</summary>
    private const float ClimberAttachRadius = 2.5f;

    /// <summary>Cada cuánto se mira si los `Climber` que mueve este PC siguen en su pared.</summary>
    private const float ClimberCheckInterval = 0.25f;

    /// <summary>Rato sin pared para darlo por perdido: doblar una esquina dura mucho menos.</summary>
    private const float ClimberLostSeconds = 1f;

    /// <summary>Hasta dónde se busca pared para uno perdido en el aire.</summary>
    private const float ClimberLostRadius = 10f;

    /// <summary>Cada cuánto se mira si otro jugador tiene en pantalla un enemigo que en este PC sigue dormido.</summary>
    private const float ActivatorCheckInterval = 0.25f;

    /// <summary>Zona activa de la cámara si no se encuentra la de este PC (algo más que la pantalla).</summary>
    private static readonly Vector2 DefaultActiveRegionExtents = new(16f, 10f);

    private static readonly System.Reflection.FieldInfo FsmActivatorActivated =
        typeof(FSMActivator).GetField("activated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>Aviso con el que un enemigo de jaula sale de ella (la plantilla de las crías de los Hatcher).</summary>
    private const string CageReleaseEvent = "SPAWN";

    /// <summary>Variable de la FSM de un enemigo de jaula con la jaula a la que vuelve al morir.</summary>
    private const string CageVariable = "Cage";

    private const int MaxLinked = 64;

    /// <summary>Tras encontrar un enemigo, cuándo buscar los objetos que enciende (su lógica ya los tiene apuntados).</summary>
    private const float LinkedResolveDelay = 1f;

    /// <summary>
    /// Piezas que se siguen de cada enemigo. Con 24, la Radiancia Absoluta (unas 40) se quedaba sin las últimas: el rayo de
    /// la subida (Eye Beam Glow/Ascend Beam) no se veía en los demás PCs.
    /// </summary>
    private const int MaxParts = 64;

    /// <summary>Tras morir, lo que se sigue copiando su cadáver (lo que tarda en caer y, si explota, en explotar).</summary>
    private const float CorpseFollowSeconds = 5f;

    /// <summary>A partir de aquí, los estados de los enemigos siguientes van en otro mensaje.</summary>
    private const int StatesMessageLimit = 900;

    /// <summary>Piezas de fuera del enemigo (su rayo, su impacto...) que como mucho se siguen.</summary>
    private const int MaxExternalParts = 32;

    /// <summary>Trampas de la sala que como mucho van con un enemigo.</summary>
    private const int MaxSatellites = 8;

    /// <summary>En el mensaje de piezas, en lugar del número de pieza: va una de fuera, identificada por su clave.</summary>
    private const byte ExternalPartIndex = byte.MaxValue;

    /// <summary>
    /// Entrada de las piezas que no es una pieza sino la forma de la caja del propio enemigo, que su lógica cambia y en la
    /// marioneta está parada: el Inflater de los Canales la agranda de 0,43 a 2,2 al inflarse. Sin ella, en los demás PCs
    /// se veía inflado con la caja pequeña: no dañaba al tocarlo y los golpes le pasaban de largo.
    /// </summary>
    private const byte RootShapeIndex = byte.MaxValue - 1;

    /// <summary>A partir de aquí, las piezas siguientes van en otro mensaje (cada pieza ocupa 28 bytes, 32 las de fuera).</summary>
    private const int PartsMessageLimit = 900;

    /// <summary>El otro jugador tiene que estar al menos esto más cerca para que el enemigo pase a su PC.</summary>
    private const float SwitchMargin = 4f;

    /// <summary>El margen cuando los dos están dentro de su zona de alerta (ver AssignControllers).</summary>
    private const float ZoneSwitchMargin = 8f;

    /// <summary>Tiempo mínimo entre cambios de quién mueve un enemigo (más en los jefes: cada cambio corta su ataque).</summary>
    private const float SwitchInterval = 5f;

    private const float BossSwitchInterval = 8f;

    /// <summary>
    /// Amenaza: quien le pegó hace poco cuenta como si estuviera esto más cerca. Así el enemigo elige entre todos y no solo
    /// por distancia: con dos jugadores casi igual de cerca iba al que no le hacía nada y daba la espalda al que le pegaba.
    /// Con <see cref="SwitchMargin"/>, quien le pega se lo queda estando hasta 3 más lejos que uno que no le pega; si le
    /// pegan los dos, decide la distancia. Un atacante lejano no se lo quita al que está encima.
    /// </summary>
    private const float ThreatBonus = 7f;

    /// <summary>Lo que dura la amenaza de un golpe.</summary>
    private const float ThreatSeconds = 3f;

    /// <summary>
    /// Un jefe solo cambia de PC entre dos ataques: en un estado de reposo de su lógica ("Idle", "Move Choice"...). Si
    /// cambiaba a mitad de un ataque, el nuevo lo retomaba desde el principio de ese estado hacia su caballero y el ataque
    /// se cortaba. Si no llega a reposar en este tiempo, cambia igualmente.
    /// </summary>
    private const float MaxCalmWait = 4f;

    /// <summary>
    /// Los dos Grimm siempre vuelven a elegir ataque («Move Choice»), pero el globo que suelta bolas de fuego y su
    /// aturdimiento (se deshace en murciélagos) duran más de <see cref="MaxCalmWait"/>: pasado de PC a mitad se cortaban.
    /// </summary>
    private const float GrimmMaxCalmWait = 20f;

    private static float MaxCalmWaitOf(Enemy enemy) =>
        enemy.Root.name is "Grimm Boss" or "Nightmare Grimm Boss" ? GrimmMaxCalmWait : MaxCalmWait;

    /// <summary>
    /// Tras salir de un estado de reposo, cuánto sigue contando como en reposo: los de elegir ataque ("Move Choice") duran
    /// cero fotogramas y si no nunca se verían.
    /// </summary>
    private const float CalmGrace = 0.15f;

    /// <summary>
    /// Nombres de los estados de reposo entre ataques de los jefes, y los de dormido: Grey
    /// Prince Zote espera en "Dormant" a que empiece su combate y pasaba de PC a la fuerza cada 4 s.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex CalmStateName = new(
        "idle|choice|choose|decide|select|dormant|sleep", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>En el mensaje de estados: el enemigo está en reposo entre dos ataques.</summary>
    private const byte CalmStateFlag = 4;

    /// <summary>En el mensaje de estados: el enemigo está en una escena guionizada (ver <see cref="ScriptedScenes"/>).</summary>
    private const byte ScriptedStateFlag = 8;

    /// <summary>
    /// En el mensaje de estados: no se le puede hacer pogo (su <see cref="NonBouncer"/> está activo). El caballero musgoso lo
    /// activa dormido (es un arbusto) y lo apaga al despertar, solo en el PC que lo mueve: en los demás seguía activo todo el
    /// combate y el aguijón hacia abajo lo atravesaba sin rebotar.
    /// </summary>
    private const byte NoBounceStateFlag = 16;

    /// <summary>
    /// Escenas guionizadas de un jefe que no se cortan pasándolo a otro PC: enemigo, FSM y estado que dura toda la escena.
    /// El Hollow Knight, con el Corazón del Vacío, espera en «Waiting for Hornet Scene» desde que llega a su última fase
    /// hasta que se suelta de Hornet: el rugido largo, Hornet clavándolo y la entrada al sueño. Pasado a otro PC a mitad,
    /// el nuevo lo retomaba desde «Idle»: Hornet no aparecía, el jefe seguía con todos sus ataques y, si moría en el aire,
    /// su cuerpo salía volando fuera de la arena y no había final (issue #25).
    /// </summary>
    private static readonly (string Enemy, string Fsm, string State)[] ScriptedScenes = {
        ("Hollow Knight Boss", "Phase Control", "Waiting for Hornet Scene")
    };

    /// <summary>
    /// Velocidad (unidades/s, medida entre dos repartos) a partir de la cual no cambia de PC: va embistiendo o lanzándose.
    /// El Moss Charger embiste a 15 y cruzaba de un jugador al otro: pasaba al PC del otro a mitad de la embestida, su
    /// lógica seguía allí con ese caballero y daba la vuelta (se veía derrapar al revés).
    /// </summary>
    private const float FastSpeed = 9f;

    /// <summary>Vida a partir de la cual un enemigo se trata como jefe.</summary>
    private const int BossHp = 150;

    /// <summary>Tiempo que el caballero de quien mueve un jefe puede estar tapado por el terreno antes de pasarlo a otro.</summary>
    private const float HiddenSwitchSeconds = 2f;

    /// <summary>Distancia al jefe a la que tienen que estar todos para que despierte.</summary>
    private const float WakeRange = 25f;

    /// <summary>
    /// Tras caer todos en una sala, durante este tiempo su jefe también espera a los que aún no volvieron a ella. Sin esto,
    /// el primero que volvía del banco despertaba a Hornet (su revancha empieza en cuanto alguien entra en su zona) y los
    /// demás llegaban con el combate empezado y las rejas cerradas: solo se esperaba a quien ya estaba en la sala.
    /// </summary>
    private const float RegroupWindowSeconds = 300f;

    /// <summary>Lo que un jefe espera como mucho a los que vuelven tras caer todos (alguno puede no volver).</summary>
    private const float RegroupHoldSeconds = 60f;

    /// <summary>Sala donde cayeron todos la última vez y hasta cuándo su jefe espera a los que vuelven.</summary>
    private static string _regroupScene;

    private static float _regroupUntil;

    /// <summary>Cayeron todos en esa sala (ver <see cref="RegroupWindowSeconds"/>).</summary>
    public static void NoteWipe(string scene) {
        if (string.IsNullOrEmpty(scene)) {
            return;
        }

        _regroupScene = GameManager.GetBaseSceneName(scene);
        _regroupUntil = Time.unscaledTime + RegroupWindowSeconds;
    }

    /// <summary>Si el grupo vuelve a esta sala tras caer en ella: su jefe espera también a los que aún no llegaron.</summary>
    private bool Regrouping() =>
        _regroupScene != null && Time.unscaledTime < _regroupUntil && GameManager.GetBaseSceneName(_scene) == _regroupScene;

    /// <summary>Batalla de arena a la que pertenece un enemigo (privado en <see cref="HealthManager"/>).</summary>
    private static readonly System.Reflection.FieldInfo BattleSceneField = typeof(HealthManager).GetField("battleScene",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>Cambio de estado pendiente de una FSM (privado en PlayMaker): se anula al retener el despertar.</summary>
    private static readonly System.Reflection.FieldInfo SwitchToStateField = typeof(HutongGames.PlayMaker.Fsm).GetField(
        "switchToState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>Tras encontrar un enemigo, se le deja iniciar su lógica antes de pararla (si no, la retoma sin iniciar).</summary>
    private const float PuppetDelay = 0.5f;

    private const int MaxHandoverVars = 48;

    /// <summary>Largo máximo de cada texto del traspaso (nombres de eventos y de estados).</summary>
    private const int MaxHandoverString = 64;

    /// <summary>Si no llega cómo iba, el nuevo lo mueve igualmente pasado este tiempo (desde el principio de su lógica).</summary>
    private const float HandoverTimeout = 1.5f;

    /// <summary>Un traspaso más viejo que esto no se usa (ver HandoverUsable).</summary>
    private const float HandoverMaxAge = 5f;

    /// <summary>Los objetos creados durante el combate llevan ids con este bit (los de la sala, su ruta).</summary>
    private const uint SpawnedIdFlag = 0x80000000u;

    /// <summary>Enemigos muertos en una sala (dueño → host, que los recuerda hasta que alguien descansa).</summary>
    public const MessageType EnemyKilled = (MessageType) 46;

    /// <summary>Un jugador descansó en un banco (→ host): los enemigos vuelven a aparecer.</summary>
    public const MessageType Rested = (MessageType) 47;

    private const int StateTickDivider = 2; // 60 / 2 = 30 envíos por segundo
    private const int KeepAliveTicks = 30;

    /// <summary>
    /// Al pararse se repite dos veces dónde quedó (por si se pierde una). Sin cambios no se manda nada, y los demás PC, que
    /// siguen su velocidad cuando no llega nada nuevo, lo dejaban pasado de largo hasta medio segundo: Sly, a 55 por segundo
    /// en su última fase, quedaba dos unidades bajo el suelo o detrás de la pared en la que se había parado.
    /// </summary>
    private const byte MaxStopRepeats = 2;
    private const int MaxEntriesPerMessage = 50;

    // Banderas extra del estado de un enemigo (los 4 bits altos: desde qué dirección es invencible)
    private const byte ShownFlag = 1;
    private const byte SolidFlag = 2;
    private const byte InvincibleFlag = 4;
    private const byte FlippedYFlag = 8;

    private enum HealthKind : byte {
        Update = 0,
        Died = 1,
        AlreadyDead = 2
    }

    /// <summary>Componentes que siguen activos en una marioneta (dibujo, daño al tocar, vida y efectos).</summary>
    private static readonly string[] KeepOnPuppet = {
        "HealthManager", "tk2d", "DamageHero", "SpriteFlash", "EnemyDeathEffects", "EnemyHitEffects",
        "InfectedEnemyEffects", "ExtraDamageable", "EnemyDreamnailReaction", "NonBouncer", "DisableWatch",
        // La descarga de Uumuu: chispea, daña y se acaba ella sola, por tiempo. Parada, en los demás PCs no se veía
        "MegaJellyZap"
    };

    private sealed class Enemy {
        public uint Id;
        public HealthManager Health;
        public GameObject Root;
        public Transform Transform;
        public tk2dSpriteAnimator Animator;
        public Rigidbody2D Body;
        public Renderer Renderer;
        public Collider2D Collider;

        /// <summary>Daño al tocarlo: su lógica lo cambia (p. ej. 0 durante la presentación de un jefe).</summary>
        public DamageHero Damage;

        /// <summary>Amuleto que lo hace amistoso (<see cref="CharmFriendship"/>), su daño normal y la vida más alta vista.</summary>
        public byte CharmFriend;

        public int BaseDamage;
        public int MaxHp;

        /// <summary>FSM del enemigo y sus hijos, en el mismo orden en todos los PCs (para los sonidos).</summary>
        public PlayMakerFSM[] Fsms;

        /// <summary>Ya se buscaron aquí las piezas que sus FSM sin arrancar guardan en su estado inicial (ver PrepareUnstarted).</summary>
        public bool StartPrepared;

        /// <summary>
        /// Piezas apagadas que su propia lógica suelta al encenderse (Hornet herida, que sale despedida al soltarse el Hollow
        /// Knight): en la marioneta se sueltan cuando su efecto las enciende (ver PrepareUnstarted). Null si ninguna.
        /// </summary>
        public List<GameObject> PendingLaunch;

        /// <summary>
        /// La cámara de este PC quiso despertar su lógica (`FSMActivator`) siendo marioneta: se despierta al pasar a moverlo
        /// este PC (ver HoldPuppetActivation).
        /// </summary>
        public bool ActivationHeld;

        /// <summary>Piezas que se mueven aparte (null si no tiene).</summary>
        public Part[] Parts;

        /// <summary>Hijos que su propia lógica suelta en la sala (ver DetachablePieces); van como piezas de fuera.</summary>
        public HashSet<Transform> Detachable;

        /// <summary>Objetos de la arena que su lógica enciende y apaga (se buscan tras prepararse).</summary>
        public Linked[] Linked;

        public bool LinkedResolved;

        /// <summary>Este PC acaba de retomarlo: se envían todas sus piezas y objetos (el anterior los tenía como él los dejó).</summary>
        public bool SendFull;

        /// <summary>Lo que llegó antes de tenerlos localizados (quien acaba de entrar): se aplica al localizarlos.</summary>
        public Dictionary<uint, bool> PendingLinked;
        public bool Puppet;

        /// <summary>Creado durante el combate (no es de la sala); si vino del pool, vuelve a él al desaparecer.</summary>
        public bool Spawned;

        /// <summary>Enemigo de este PC cuya lógica lo creó (solo lo creado aquí; ver <see cref="DissolveAttachedSpawns()"/>).</summary>
        public Enemy Creator;

        public bool Pooled;

        /// <summary>Enemigo de jaula fuera de ella (null si no lo es): al volver a su jaula desaparece como lo creado.</summary>
        public CagedEnemy Caged;

        /// <summary>Ya se le vio fuera de su jaula (antes de eso, estar en su estado de reposo no es haber vuelto).</summary>
        public bool LeftCage;

        /// <summary>
        /// Creado por un objeto de la sala, al cargarla o durante la partida (las jaulas del Coliseo): no queda muerto
        /// para siempre.
        /// </summary>
        public bool Created;

        /// <summary>
        /// Si el juego lo deja muerto hasta el banco (lleva <c>PersistentBoolItem</c>). Los que no lo llevan (los jefes de
        /// arena, como el primer Señor Mantis) vuelven cada vez que se carga la sala; si el host los recordaba muertos,
        /// al volver a intentarlo el combate empezaba sin ellos.
        /// </summary>
        public bool StaysDead;

        /// <summary>Quién lo mueve (0: el dueño de la sala) y quién lo movía antes del último cambio.</summary>
        public ushort Controller;

        public ushort PreviousController;
        public float LastSwitch;

        /// <summary>Número de asignación (ver <see cref="OwnershipEpoch"/>): decide qué traspaso vale en cada cambio.</summary>
        public OwnershipEpoch Ownership;

        /// <summary>
        /// Su lógica principal con estados de reposo entre ataques (ver <see cref="CalmFsmOf"/>): -2 sin buscar, -1 ninguna.
        /// </summary>
        public int CalmFsm = -2;

        /// <summary>Cuándo salió por última vez de un estado de reposo en este PC (moviéndolo este PC).</summary>
        public float CalmLeftAt = -1f;

        /// <summary>Estado de su lógica principal que se vigila, desde cuándo y dónde estaba al entrar.</summary>
        public HutongGames.PlayMaker.FsmState WatchState;

        public float WatchSince;
        public Vector2 WatchPosition;

        /// <summary>
        /// Desde cuándo corre sin acercarse al caballero al que persigue (0: no lo hace) y dónde estaba en la última mirada.
        /// Ver EndRunawayChase.
        /// </summary>
        public float RunawaySince;

        public Vector2 RunawayPosition;

        /// <summary>Desde cuándo el caballero de quien lo mueve está tapado por el terreno (0: a la vista).</summary>
        public float HiddenSince;

        /// <summary>Retorcedor de Almas de una oleada del Coliseo: el nombre de esa oleada (ver <see cref="RewakeColosseumMage"/>).</summary>
        public string MageWave;

        /// <summary>Ya se miró si es un mago de oleada.</summary>
        public bool MageWaveChecked;

        /// <summary>La batalla ya llegó a su oleada (desde entonces cuenta para las siguientes hasta morir).</summary>
        public bool MageWaveReached;

        /// <summary>Si estaba en reposo según lo último que envió el PC que lo mueve.</summary>
        public bool RemoteCalm;

        /// <summary>Lo último enviado de si estaba en reposo (si cambia, se envía aunque no se haya movido).</summary>
        public bool LastSentCalm;

        /// <summary>Si estaba en una escena guionizada según lo último que envió el PC que lo mueve.</summary>
        public bool RemoteScripted;

        /// <summary>Lo último enviado de si estaba en una escena guionizada.</summary>
        public bool LastSentScripted;

        /// <summary>Lo que impide hacerle pogo (su lógica lo enciende y apaga: ver <see cref="NoBounceStateFlag"/>).</summary>
        public NonBouncer NonBouncer;

        /// <summary>Lo último enviado de si no se le podía hacer pogo.</summary>
        public bool LastSentNoBounce;

        /// <summary>Desde cuándo el dueño quiere pasar el jefe a otro y espera a que acabe su ataque (0: no espera).</summary>
        public float SwitchWantedSince;

        /// <summary>Cuándo le pegó por última vez cada jugador (la amenaza del reparto, ver <see cref="ThreatBonus"/>).</summary>
        public Dictionary<ushort, float> LastHitBy;

        /// <summary>Su zona de alerta (ver AlertZone) y si ya se buscó.</summary>
        public Collider2D AlertZone;

        public bool AlertZoneSearched;

        /// <summary>Dónde estaba y cuándo en el reparto anterior (para saber si va rápido).</summary>
        public Vector2 AssignPosition;

        public float AssignAt;

        /// <summary>
        /// Enemigo del que cuelga este (la cabeza del Falso Caballero): lo mueve siempre el mismo PC que a él (ver
        /// <see cref="AssignControllers"/>). Null si no cuelga de ninguno.
        /// </summary>
        public Enemy Parent;

        /// <summary>Si <see cref="Parent"/> es el que lo saca o con quien pelea (por nombre), no aquel del que cuelga.</summary>
        public bool ParentByName;

        /// <summary>Veces que se buscó (el padre puede apuntarse después que el hijo al entrar en la sala).</summary>
        public int ParentChecks;
        public float ScannedAt;

        // Jefe dormido: su lógica principal, el estado en el que espera y si ya despertó. Si quiere despertar sin estar
        // todos cerca, el cambio se retiene (invulnerable mientras) hasta que lleguen
        public int WakeFsm = -1;
        public string DormantState;
        public bool Awake;
        public HutongGames.PlayMaker.FsmState HeldWake;
        public bool WaitingWake;
        /// <summary>Cuándo se le volvió a avisar de que el caballero estaba en su zona de alerta (ver RefireAlertZone).</summary>
        public float AlertRefiredAt = -100f;

        /// <summary>
        /// Zonas del juego que lo despiertan cuando entra el caballero (<c>EnemyWakeRegion</c>: los Saltarines del Borde del
        /// Reino); null hasta que se buscan (ver RefireWakeRegions).
        /// </summary>
        public List<EnemyWakeRegion> WakeRegions;
        public float WakeRefiredAt = -100f;
        public bool WakeRefireLogged;
        public bool BodyWakeLogged;

        /// <summary>
        /// Zonas que avisan a su lógica de que entró un caballero, para mirar también a los compañeros (ver
        /// WakeForPartners); null hasta que se buscan.
        /// </summary>
        public List<PartnerZone> PartnerZones;

        /// <summary>Faltaba saber a quién avisa alguna de esas zonas la última vez que se buscaron.</summary>
        public bool PartnerZonesPending;

        public int PartnerZoneTries;

        public float PartnerZoneCheckAt;
        public bool PartnerZoneLogged;

        /// <summary>Desde cuándo retiene su despertar (para el límite de <see cref="RegroupHoldSeconds"/>).</summary>
        public float WaitingSince;

        /// <summary>Desde cuándo un `Climber` que mueve este PC no tiene pared (0: la tiene).</summary>
        public float ClimberLostAt;

        /// <summary>El tipo de ataque con el que murió aquí (va en el aviso de su muerte).</summary>
        public AttackTypes KilledBy;

        /// <summary>
        /// Murió en otro PC y aquí su lógica hace su muerte: lo que saque del pool no se envía (el otro ya lo hizo; antes
        /// los efectos de muerte salían dobles).
        /// </summary>
        public bool DiedElsewhere;

        /// <summary>Su cadáver, si lo que toque decide algo del combate (ver <see cref="IsDecidingCorpse"/>); null si no.</summary>
        public PlayMakerFSM DecidingCorpse;

        /// <summary>Si su arena espera a todos (<see cref="ArenaWaits"/>): 0 sin mirar aún, 1 sí, -1 no.</summary>
        public sbyte ArenaWaits;

        /// <summary>
        /// Combate de arena al que cuenta su muerte (<c>battleScene</c> del juego, ya puesto en la escena aunque su
        /// oleada siga apagada); nulo si no es de una arena.
        /// </summary>
        public GameObject Arena;
        public bool WasInvincible;
        public float NextWaitNotice;

        /// <summary>Cómo iba, recibido del que lo movía antes (al pasar a moverlo este PC).</summary>
        public HandoverFsm[] Handover;

        public bool HandoverReady;

        /// <summary>
        /// Quien envió el traspaso salió de la sala después: vale aunque vuelva a estar en ella. Si volvía a cargar la misma
        /// sala, constaba como que seguía dentro, el traspaso se descartaba y el jefe (Nosk alado) se quedaba dormido.
        /// </summary>
        public bool HandoverLeft;

        /// <summary>Quién envió el traspaso guardado y cuándo llegó su primer mensaje (ver HandoverUsable).</summary>
        public ushort HandoverFrom;

        public float HandoverAt;

        /// <summary>Número de asignación en la que el remitente movía el enemigo (si lo sabía), según su traspaso.</summary>
        public uint HandoverEpoch;

        public bool HandoverEpochKnown;

        /// <summary>Avisos reenviados a este PC que llegaron cuando aún no lo movía (se atienden al tomarlo).</summary>
        public List<(byte Fsm, string Event, float At, ushort From)> PendingEvents;

        /// <summary>Golpes de otros que llegaron mientras este PC esperaba el traspaso para tomarlo.</summary>
        public List<(HitInstance Hit, ushort From, float At)> PendingHits;

        public readonly List<Behaviour> Disabled = new();

        /// <summary>Desde qué FSM de la lista son de las trampas de la sala que dispara (0: ninguna).</summary>
        public int FirstSatellite;

        public bool SatellitesReleased;

        /// <summary>Se vio encendido en la sala (ver <see cref="ReleaseSatellites"/>: el que huye se apaga sin morir).</summary>
        public bool SeenActive;

        /// <summary>Último estado recibido del PC que lo mueve (ver <see cref="OrphanSeconds"/>).</summary>
        public float LastStateAt;

        /// <summary>
        /// El PC del que llegaron los últimos estados y piezas de esta marioneta (0: ninguno). Sus ticks son de su propio reloj
        /// (el tiempo desde que abrió el juego): al cambiar, lo guardado con el reloj del anterior no vale (ver
        /// <see cref="ForgetSenderClock"/>).
        /// </summary>
        public ushort ClockFrom;

        /// <summary>
        /// Forma de su caja (ver <see cref="ReadShape"/>): la última enviada (dueño) o recibida (marioneta), si ya se
        /// conoce, si alguna vez cambió (entonces va también en los repasos) y el tick con que llegó la última.
        /// </summary>
        public Vector4 ShapeSent;

        public bool ShapeKnown;
        public bool ShapeChanged;
        public long ShapeTick = -1;

        /// <summary>
        /// Va pegado a este otro, sin cuerpo físico propio (la larva del Falso Caballero, el sombrero del Shrumal Bruto): se
        /// coloca a la distancia que tiene de él en el PC que los mueve. Colocado aparte iba un poco por detrás en los saltos
        /// y, si en ese momento cambiaba quién lo movía, se quedaba torcido: se veían dos larvas, una hundida en el suelo
        /// (reporte de Discord del 26/12). Null si va suelto.
        /// </summary>
        public HealthManager AttachedTo;

        /// <summary>La cámara de su entrada ya se soltó en este PC (ver <see cref="ReleaseIntroCamera"/>).</summary>
        public bool IntroCameraOff;

        /// <summary>Fotograma y sitio de la última muestra, tal como llegó (ver <see cref="PlaceAttached"/>).</summary>
        public int SampleFrame = -1;
        public Vector3 Sample;

        /// <summary>El dueño de la sala no lo tiene: los PCs que sí (ver <see cref="EnemyOrphan"/>); null si no es el caso.</summary>
        public HashSet<ushort> OrphanHolders;

        public float NextOrphanAssign;

        /// <summary>
        /// Su estado en el PC que lo mueve espera el botón de atacar del caballero (<c>ListenForAttack</c>): qué FSM y qué
        /// aviso manda. Ver <see cref="UpdateAttackListens"/>.
        /// </summary>
        public (byte Fsm, string Event)? AttackListen;

        /// <summary>FSM paradas en la marioneta y si antes reiniciaban al reactivarse (se pausan, no se reinician).</summary>
        public readonly List<(PlayMakerFSM Fsm, bool Restart)> PausedFsms = new();

        /// <summary>FSM pausadas a las que se les paró el andar (`WalkLeftRight`): al retomarlo, vuelve a andar.</summary>
        public readonly List<PlayMakerFSM> StoppedWalks = new();

        /// <summary>
        /// FSM de piezas que se soltaron de la marioneta al morir (el cadáver del Hollow Knight): ya funcionan solas en este
        /// PC y no siguen los efectos del original. Null si ninguna.
        /// </summary>
        public List<PlayMakerFSM> Detached;

        /// <summary>
        /// Su lógica recibió y atendió ZERO HP en este PC (su muerte va por ella, no por HealthManager.Die). Se quita si la
        /// vida vuelve a subir de 0: era un cambio de fase (el Falso Caballero en cada armadura rota, Sly, Oro y Mato con
        /// `SetHP`). Antes no se quitaba nunca y desde el primer cambio de fase el jefe quedaba "muriendo": no cambiaba de
        /// PC aunque su jugador cayera y la marioneta repetía sus avisos a todos como si ya hubiera muerto.
        /// </summary>
        public bool ZeroHp;

        public float ZeroHpAt;

        /// <summary>
        /// Su lógica entró en un estado de muerte (`Death...`, `Cough`): la del Falso Caballero va por su cabeza y su cuerpo
        /// nunca queda muerto en su HealthManager. Solo se quita si entró sin vida y la recuperó (<see cref="DeathStateAtZeroHp"/>).
        /// </summary>
        public bool DeathState;

        /// <summary>
        /// Entró en el estado de muerte sin vida. Si después la recupera, esa muerte era un cambio de fase: la última fase de
        /// Sly y el segundo asalto de Oro y Mato pasan por estados `Death...` y luego les vuelve la vida. Al Falso Caballero
        /// no le vale: su cuerpo entra en ellos con la vida ya repuesta.
        /// </summary>
        public bool DeathStateAtZeroHp;

        /// <summary>El PC que lo mueve avisó de que allí ya murió (sus efectos llegan con su muerte en marcha).</summary>
        public bool DeadThere;

        /// <summary>
        /// Su muerte está en marcha aunque su vida no lo diga: la del Falso Caballero va por su cabeza (otro enemigo) y su
        /// cuerpo nunca queda muerto en su HealthManager.
        /// </summary>
        public bool Dying => ZeroHp || DeadThere || DeathState;
        public RigidbodyType2D BodyType;

        /// <summary>
        /// Si su cuerpo estaba simulado antes de pasar a marioneta (ver SetPuppet). Un jefe dormido suele no estarlo: el
        /// Príncipe Gris Zote lo apaga en "Dormant" y lo enciende al aparecer.
        /// </summary>
        public bool Simulated = true;
        public readonly SnapshotBuffer Buffer = new();

        // Lo último enviado (dueño)
        public int LastHp;
        public bool ReportedDead;

        /// <summary>Cuándo murió (o llegó su muerte): su cadáver se sigue un rato más.</summary>
        public float DiedAt = -1f;

        /// <summary>Murió en otro PC: su cadáver sigue al de allí (no al que lanza la física de este PC).</summary>
        public bool CorpseFollows;
        public PlayerSnapshot LastSent;
        public uint LastSentTick;

        /// <summary>Veces que se repitió su último estado al pararse (ver <see cref="MaxStopRepeats"/>).</summary>
        public byte StopRepeats;
        public tk2dSpriteAnimationClip LastClip;
        public ushort LastClipIndex;
    }

    /// <summary>
    /// Enemigo de la sala que espera en una jaula fuera de la vista y vuelve a ella al morir (las crías de la Colmena: su
    /// FSM tiene la variable "Cage" y sale con "SPAWN"). No es un enemigo de la sala más: lo saca la lógica de otro
    /// enemigo, que solo funciona en el PC que lo mueve, así que se sigue como lo creado en combate.
    /// </summary>
    private sealed class CagedEnemy {
        public HealthManager Health;
        public PlayMakerFSM Fsm;

        /// <summary>Su jaula al cargar la sala (null si no tenía padre).</summary>
        public Transform Cage;

        /// <summary>El estado en el que espera en la jaula (el que sale con "SPAWN").</summary>
        public string RestState;

        /// <summary>Su ruta en la sala al cargarla, dentro de la jaula: igual en todos los PCs.</summary>
        public uint Path;

        /// <summary>Su vida en la jaula al cargar la sala (la que tiene al volver a salir).</summary>
        public int FullHp;
    }

    /// <summary>Pieza de un enemigo y lo último enviado de ella.</summary>
    private sealed class Linked {
        public GameObject Object;
        public uint Path;
        public bool Active;
    }

    private sealed class Part {
        /// <summary>Su cadáver (escondido hasta que muere): se sigue unos segundos tras la muerte.</summary>
        public bool IsCorpse;

        /// <summary>
        /// Cadáver con lógica propia (una FSM): de él se sigue solo la posición, no la animación. Su lógica espera a que
        /// acabe la animación que ella pone (el del Maestro de Almas, "Stun Start 2"); si se le cambiaba por la del otro PC,
        /// ese final no llegaba nunca y el cadáver se quedaba parado, sin teletransportes ni el orbe falso de la fase 2.
        /// </summary>
        public bool OwnLogic;

        /// <summary>Solo las de fuera del enemigo: qué variable de qué FSM la apunta (igual en todos los PCs).</summary>
        public uint Key;

        public Transform Transform;
        public tk2dSpriteAnimator Animator;
        public Collider2D Collider;
        public Renderer Renderer;
        public DamageHero Damage;
        public byte DamageSent;
        public float ScaleX;
        public float ScaleY;
        public tk2dSpriteAnimationClip LastClipRef;
        public ushort ClipIndex;
        public byte Flags;
        public float X;
        public float Y;
        public float Z;
        public ushort Rotation;
        public ushort Clip;
        public byte Frame;

        /// <summary>
        /// En una marioneta, los encendidos y apagados que llegaron para esta pieza que hace daño, con la hora a la que se
        /// aplican (en ticks del PC que la mueve, ver <see cref="QueueDamagePart"/>), en orden.
        /// </summary>
        public List<(double Tick, float Queued, bool Active, bool Collider)> Pending;

        /// <summary>Lo último que se pidió (encendida y caja), aplicado o en la cola; vale si <see cref="HasWanted"/>.</summary>
        public bool WantedActive;
        public bool WantedCollider;
        public bool HasWanted;

        /// <summary>Tick del PC que la mueve de lo último pedido: lo que llega con uno anterior es viejo.</summary>
        public double WantedTick;
    }

    private sealed class HandoverFsm {
        public ushort State;

        /// <summary>El jefe ya había despertado en el PC que lo soltó.</summary>
        public bool Awake;

        /// <summary>Estado al que iba su despertar retenido en el PC que lo soltó (+1; 0 si no esperaba).</summary>
        public ushort HeldWake;

        /// <summary>Cómo iba su `Walker` en el PC que lo soltó (null si no tiene).</summary>
        public WalkerData? Walker;

        /// <summary>
        /// Su etiqueta en el PC que lo movía. El Príncipe Gris Zote cuenta los Zotelings libres (`Boss`) y los que atacan
        /// (`Boss Attack`) por ella y escupe uno libre; la cambia la lógica de cada Zoteling, solo en el PC que lo mueve.
        /// Sin esto, el que los tomaba podía escupir uno que ya volaba o creer que había 3 fuera y no escupir ninguno.
        /// </summary>
        public string Tag;

        /// <summary>
        /// Si su caja era un trigger (atraviesa el suelo). El Príncipe Gris Zote la vuelve trigger para hundirse en el suelo
        /// ("FT Through") y la devuelve al caer desde arriba ("FT Fall"), solo en el PC que lo mueve: si cambiaba de PC
        /// entre medias, el que lo había soltado se quedaba con la caja de atravesar y, al retomarlo, Zote se hundía.
        /// </summary>
        public bool Trigger;

        public int[] Ints;
        public float[] Floats;
        public bool[] Bools;

        /// <summary>
        /// Sus textos: algunos ataques eligen en uno el lado y lo usan en otro (los Señores Mantis de la segunda fase
        /// guardan en `Shot Event` hacia dónde va su guadaña).
        /// </summary>
        public string[] Strings;

        /// <summary>Sus vectores (la aguja de Hornet guarda en `Return Vector` adónde vuelve).</summary>
        public Vector3[] Vectors;

        public ObjectRef[] Objects;
        public bool HasBody;
        public Vector2 Velocity;
        public float Gravity;
        public RigidbodyType2D BodyType;

        /// <summary>
        /// Si su cuerpo estaba simulado en el PC que lo movía. El Príncipe Gris Zote lo apaga en "Dormant" y lo enciende al
        /// aparecer, pero solo en el PC que lo mueve: el que lo tomaba después lo tenía apagado y se quedaba quieto en el
        /// aire para siempre, saltando sin moverse (issue #15).
        /// </summary>
        public bool Simulated;

        /// <summary>Lo que llevaba su estado esperando (Wait o WaitRandom; 0 si no espera).</summary>
        public float Waited;

        /// <summary>Si estaba encendido en el PC que lo movía.</summary>
        public bool Active;

        /// <summary>Si se dibujaba, si chocaba y si era invencible (y desde dónde), como en su estado continuo.</summary>
        public byte Look;

        /// <summary>Cuánto dañaba al tocarlo.</summary>
        public byte Damage;

        /// <summary>
        /// Hacia dónde miraba allí (escala x negativa). La marioneta de quien lo toma lo dibuja con retraso: si se dio la
        /// vuelta justo antes, aquí seguía mirando al lado de antes, y su lógica (que no vuelve a girarlo) lo movía hacia
        /// donde no miraba, con sus zonas de pared y de enemigos detrás. El Durandoo andaba así de espaldas hasta meterse
        /// en la roca y se quedaba ahí andando en el sitio.
        /// </summary>
        public bool FacingRight;

        /// <summary>Si su lógica ya lo había soltado de su padre en la sala (los Mage del Coliseo al despertar).</summary>
        public bool Detached;
    }

    /// <summary>A qué apunta una variable de objeto, de forma que otro PC encuentre su equivalente.</summary>
    private enum ObjectKind : byte {
        None = 0,

        /// <summary>El caballero del que lo movía: en quien lo recibe, su propio caballero.</summary>
        Hero = 1,

        /// <summary>El enemigo o una pieza suya, por su ruta dentro de él.</summary>
        Own = 2,

        /// <summary>Un objeto de la sala, por su ruta en la sala.</summary>
        Scene = 3
    }

    private struct ObjectRef {
        public ObjectKind Kind;
        public uint Path;
    }

    /// <summary>FSM de enemigos que tienen estados con sonido: su enemigo, su posición y qué estados suenan.</summary>
    private sealed class SoundFsm {
        public Enemy Enemy;
        public byte Index;
        public bool[] SoundStates;

        /// <summary>
        /// Por estado, sus efectos que siguen cada frame mientras dura (null si no tiene): partículas con
        /// <c>everyFrame</c>, salpicaduras continuas, y las cuentas con sus números que esos efectos usan (el humo del
        /// Falso Caballero al morir sube 5 cada frame).
        /// </summary>
        public HutongGames.PlayMaker.FsmStateAction[][] Continuous;

        /// <summary>En el PC que lo mueve: el último estado enviado tenía efectos continuos (al salir hay que avisar).</summary>
        public bool Running;
    }

    /// <summary>En una marioneta: los efectos continuos del estado en el que está su FSM en el PC que la mueve.</summary>
    private struct RunningEffect {
        public Enemy Enemy;
        public byte Fsm;
        public HutongGames.PlayMaker.FsmState State;
        public HutongGames.PlayMaker.FsmStateAction[] Actions;
    }

    private readonly List<RunningEffect> _runningEffects = new();

    /// <summary>En una marioneta: un evento que su lógica envía con retraso (pendiente hasta su hora).</summary>
    private struct DelayedSend {
        public Enemy Enemy;
        public HutongGames.PlayMaker.FsmState State;
        public HutongGames.PlayMaker.Actions.SendEventByName Action;
        public float At;
    }

    private readonly List<DelayedSend> _delayedSends = new();

    /// <summary>
    /// Una marca (ver <see cref="IsWatchedFlag"/>) que se quita cuando la marioneta llega a donde estaba el original. Su
    /// posición va con el retraso de la red: quitada al momento, el final del picado ya no levantaba polvo.
    /// </summary>
    private struct PendingFlag {
        public Enemy Enemy;
        public HutongGames.PlayMaker.FsmState State;
        public HutongGames.PlayMaker.Actions.SetBoolValue Action;
        public uint Tick;
        public float Until;
    }

    private const float FlagMaxWait = 0.5f;

    private readonly List<PendingFlag> _pendingFlags = new();

    private readonly Dictionary<HutongGames.PlayMaker.Fsm, SoundFsm> _soundFsms = new();

    /// <summary>Todas las FSM de los enemigos: a qué enemigo pertenecen y en qué posición (para lo que crean).</summary>
    private readonly Dictionary<HutongGames.PlayMaker.Fsm, (Enemy Enemy, byte Index)> _enemyFsms = new();

    private uint _spawnCounter;

    /// <summary>Lo que crearon los enemigos de este PC y aún no se envió (se envía con su tamaño y giro finales).</summary>
    private const int MaxPendingSpawns = 32;

    private struct PendingSpawn {
        public GameObject Object;
        public uint CreatorId;
        public byte FsmIndex;
        public ushort StateIndex;
        public byte ActionIndex;
        public uint Id;

        /// <summary>Nombre del prefab (el otro PC lo busca si su acción lo toma de una variable que allí está vacía).</summary>
        public string Prefab;
    }

    private readonly PendingSpawn[] _pendingSpawns = new PendingSpawn[MaxPendingSpawns];
    private int _pendingSpawnCount;

    /// <summary>
    /// Estados en los que ya entró lo creado antes de apuntarlo: lo que el pool reutiliza rehace su primer estado al
    /// encenderse, dentro de la propia acción que lo saca, y sus efectos no llegaban a los demás (el destello de los
    /// murciélagos de Grimm solo se veía en el PC que lo movía). Se envían detrás de lo creado, con hasta dónde llegó.
    /// </summary>
    private readonly List<(uint Id, HutongGames.PlayMaker.Fsm Fsm, HutongGames.PlayMaker.FsmState State, ushort RanTo)>
        _enteredStates = new();

    /// <summary>FSM de lo creado cuyos números viajan con ello (las primeras).</summary>
    private const int MaxSpawnFsms = 4;

    private readonly List<PlayMakerFSM> _spawnFsms = new();

    /// <summary>Se está creando aquí la copia de algo que creó un enemigo en otro PC (no se vuelve a avisar).</summary>
    private static bool _spawningCopy;

    /// <summary>La marioneta está haciendo los efectos que le llegaron, o recibe un golpe solo de efectos: lo que eso le
    /// avise a ella misma no se reenvía (ya pasó en el PC que la mueve).</summary>
    private static bool _replaying;

    private readonly Dictionary<(uint Id, byte Fsm, string Event), float> _lastForward = new();

    /// <summary>Este PC está retomando un enemigo: lo que cree al ponerse en su estado no se replica.</summary>
    private static bool _takingOver;

    /// <summary>Tiempo tras encontrar un enemigo en que lo que crea es de su preparación (no se replica).</summary>
    private const float PreparationSeconds = 1.5f;

    /// <summary>Cada cuánto, como mucho, se vuelve a avisar a un jefe dormido de que el caballero está en su zona.</summary>
    private const float AlertRefireSeconds = 2f;

    private readonly List<Enemy> _enemies = new();

    /// <summary>Enemigos de jaula de la sala (estén dentro o fuera), por su HealthManager y por su ruta al cargarla.</summary>
    private readonly Dictionary<HealthManager, CagedEnemy> _caged = new();

    private readonly Dictionary<uint, CagedEnemy> _cagedByPath = new();
    private readonly Dictionary<uint, Enemy> _byId = new();
    private readonly Dictionary<HealthManager, Enemy> _byHealth = new();
    private readonly Dictionary<uint, (HealthKind Kind, int Hp)> _pendingHealth = new();

    /// <summary>
    /// Quién mueve enemigos que aquí aún no existen: los que crea una jaula del Coliseo se crean en cada PC cuando su
    /// jaula llega a ese estado, y el aviso del dueño de la sala puede llegar antes. Perderlo dejaba el enemigo como
    /// marioneta en los dos PCs (quieto e imposible de matar: la oleada no acababa).
    /// </summary>
    private readonly Dictionary<uint, (ushort Controller, uint Epoch)> _pendingControl = new();
    private readonly List<(uint Id, HealthKind Kind, int Hp)> _healthOut = new();
    private readonly List<uint> _killedOut = new();

    /// <summary>
    /// Solo en el host: enemigos muertos de cada sala. Siguen muertos aunque la sala se quede vacía, hasta que
    /// cualquier jugador descansa en un banco.
    /// </summary>
    private readonly Dictionary<string, HashSet<uint>> _deadByScene = new();

    private readonly MessageHandler _onKilled;
    private readonly MessageHandler _onRested;
    private float _lastRest = -10f;
    private readonly MessageHandler _onStates;
    private readonly MessageHandler _onHit;
    private readonly MessageHandler _onDamage;
    private readonly MessageHandler _onHealth;
    private readonly MessageHandler _onHitFx;
    private readonly MessageHandler _onSound;
    private readonly MessageHandler _onSpawn;
    private readonly MessageHandler _onDespawn;
    private readonly MessageHandler _onControl;
    private readonly MessageHandler _onHandover;
    private readonly MessageHandler _onEvent;
    private readonly MessageHandler _onParts;
    private readonly MessageHandler _onLinked;
    private readonly MessageHandler _onJar;
    private readonly MessageHandler _onRelease;
    private readonly MessageHandler _onOrphan;

    /// <summary>Alguien entró en la sala: le llegan los objetos encendidos y apagados de los enemigos que mueve este PC.</summary>
    private bool _sendLinkedSnapshot;
    private uint _lastPartsKeepAlive;
    private uint _lastLinkedRefresh;
    private bool _linkedRefreshDue;

    /// <summary>Cada cuánto se repasan todos los objetos de la arena aunque no hayan cambiado (2 s).</summary>
    private const uint LinkedRefreshTicks = 120;
    private readonly List<(uint Id, ushort Controller, uint Epoch)> _controlOut = new();
    private float _nextAssign;
    private float _nextClimberCheck;
    private float _nextActivatorCheck;
    private ActiveRegion _activeRegion;

    /// <summary>
    /// Cuándo repite el dueño de la sala quién mueve cada enemigo (a todos). Los avisos de cambio solo llegan al cambiar:
    /// quien recargó la sala (revivir, desatascarse, entrar otra vez) o perdió uno por un cambio de dueño se quedaba con
    /// otro reparto y cada PC creía que el enemigo lo movía el otro (quieto en los dos).
    /// </summary>
    private float _nextControlResync;

    private const float ControlResyncInterval = 2f;

    /// <summary>
    /// Cada cuánto repite el dueño de la sala la vida y las muertes de todos (la misma foto que recibe quien entra): si un
    /// aviso se perdió o llegó tarde, un enemigo muerto para todos seguía vivo en un PC. Se corrige y queda en el registro.
    /// </summary>
    private const float HealthCheckInterval = 10f;

    /// <summary>Lo que lleva un enemigo en este PC antes de que una muerte de la foto cuente como desincronización.</summary>
    private const float DesyncGrace = 5f;

    private float _nextHealthCheck;

    /// <summary>Enemigos que estaban vivos aquí y muertos para el dueño de la sala (desde que se abrió el juego).</summary>
    public static int Desyncs { get; private set; }
    private readonly Action<SessionPlayer> _onPlayerScene;

    private GameSession _session;
    private PlayerSync _players;
    private string _scene = string.Empty;
    private ushort _sceneHash;
    private float _rescanAt;
    private int _seenLoads;
    private float _loadRescanAt;
    private uint _lastTick;
    private bool _sendSnapshot;
    private PlayerSnapshot _incoming;

    private static EnemySync _active;
    private static bool _hooked;
    private static bool _applyingRemoteHit;

    /// <summary>Quién dio el golpe que se está aplicando desde otro PC (para que él no repita sus propios efectos).</summary>
    private static ushort _remoteHitter;

    /// <summary>Se reproducen en una marioneta los efectos de un golpe que dio otro: ni se reenvía ni quita vida.</summary>
    private static bool _playingFx;

    static EnemySync() {
        MessageRoutes.Register(EnemyStates, Route.SameScene, reliable: false);
        // A la sala: lo aplica el PC que mueve ese enemigo (los demás lo tienen como marioneta)
        MessageRoutes.Register(EnemyHit, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyHealth, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyDamage, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyHitFx, Route.SameScene, ReliableChannel.Combat);
        // Fiable en Combate: activar y desactivar objetos de la arena tiene que llegar, y en orden, sin esperar a Bulk/Social
        MessageRoutes.Register(EnemySound, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemySpawn, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyDespawn, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyControl, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyHandover, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyEvent, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyParts, Route.SameScene, reliable: false);
        MessageRoutes.Register(EnemyLinked, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyJar, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyRelease, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyParticles, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(PaintHit, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyCreature, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyOrphan, Route.SameScene, ReliableChannel.Combat);
        MessageRoutes.Register(EnemyKilled, Route.Server, ReliableChannel.Combat);
        MessageRoutes.Register(Rested, Route.Server, ReliableChannel.Combat);
    }

    public EnemySync() {
        _onStates = OnStates;
        _onHit = OnHit;
        _onDamage = OnDamage;
        _onHealth = OnHealth;
        _onHitFx = OnHitFx;
        _onSound = OnSound;
        _onSpawn = OnSpawn;
        _onDespawn = OnDespawn;
        _onControl = OnControl;
        _onHandover = OnHandover;
        _onEvent = OnEnemyEvent;
        _onParts = OnParts;
        _onLinked = OnLinked;
        _onJar = OnJar;
        _onRelease = OnRelease;
        _onOrphan = OnOrphan;
        _onPlayerScene = OnPlayerScene;
        _onKilled = OnKilled;
        _onLeft = OnPlayerLeft;
        _onRested = (from, _) => {
            Log.Info($"{from.Name} descansó en un banco o murió: los enemigos vuelven a aparecer");
            ClearDead();
        };
    }

    public void Attach(GameSession session, PlayerSync players) {
        _session = session;
        _players = players;
        session.On(EnemyStates, _onStates);
        session.On(EnemyHit, _onHit);
        session.On(EnemyDamage, _onDamage);
        session.On(EnemyHealth, _onHealth);
        session.On(EnemyHitFx, _onHitFx);
        session.On(EnemySound, _onSound);
        session.On(EnemySpawn, _onSpawn);
        session.On(EnemyCreature, (from, reader) => OnSpawn(from, reader, existing: true));
        session.On(EnemyDespawn, _onDespawn);
        session.On(EnemyParticles, OnParticles);
        session.On(PaintHit, OnPaintHit);
        session.On(EnemyControl, _onControl);
        session.On(EnemyHandover, _onHandover);
        session.On(EnemyEvent, _onEvent);
        session.On(EnemyParts, _onParts);
        session.On(EnemyLinked, _onLinked);
        session.On(EnemyJar, _onJar);
        session.On(EnemyRelease, _onRelease);
        session.On(EnemyOrphan, _onOrphan);
        session.On(EnemyKilled, _onKilled);
        session.On(Rested, _onRested);
        session.PlayerLeft += _onLeft;
        session.PlayerSceneChanged += _onPlayerScene;
        _deadByScene.Clear();
        _active = this;
        InstallHooks();
        Clear();
    }

    public void Detach() {
        if (_session != null) {
            _session.On(EnemyStates, null);
            _session.On(EnemyHit, null);
            _session.On(EnemyDamage, null);
            _session.On(EnemyHealth, null);
            _session.On(EnemyHitFx, null);
            _session.On(EnemySound, null);
            _session.On(EnemySpawn, null);
            _session.On(EnemyCreature, null);
            _session.On(EnemyDespawn, null);
            _session.On(EnemyControl, null);
            _session.On(EnemyHandover, null);
            _session.On(EnemyEvent, null);
            _session.On(EnemyParts, null);
            _session.On(EnemyLinked, null);
            _session.On(EnemyJar, null);
            _session.On(EnemyRelease, null);
            _session.On(EnemyOrphan, null);
            _session.On(EnemyParticles, null);
            _session.On(PaintHit, null);
            _session.On(EnemyKilled, null);
            _session.On(Rested, null);
            _session.PlayerLeft -= _onLeft;
            _session.PlayerSceneChanged -= _onPlayerScene;
        }

        // Lo creado en otro PC se quita antes: sin marioneta, RemoveSpawnedCopies ya no lo reconocía y los disparos, crías y
        // bichos de los tarros copiados seguían como objetos de verdad al cerrar la sesión
        RemoveSpawnedCopies();

        // Las marionetas vuelven a funcionar solas
        foreach (var enemy in _enemies) {
            SetPuppet(enemy, false);
        }

        _session = null;
        if (_active == this) {
            _active = null;
        }

        Clear();
    }

    private void ClearPendingSpawns() {
        for (var i = 0; i < _pendingSpawnCount; i++) {
            _pendingSpawns[i].Object = null;
        }

        _pendingSpawnCount = 0;
        _enteredStates.Clear();
        _creatures.Clear();
    }

    private void Clear() {
        ClearPendingSpawns();
        ClearPaint();
        RemoveSpawnedCopies();
        _enemies.Clear();
        _byId.Clear();
        _byHealth.Clear();
        _caged.Clear();
        _cagedByPath.Clear();
        _soundFsms.Clear();
        _runningEffects.Clear();
        _delayedSends.Clear();
        _pendingFlags.Clear();
        _enemyFsms.Clear();
        _pendingHealth.Clear();
        _pendingControl.Clear();
        _wakeRegionCache = null;
        _scene = string.Empty;
        _sceneHash = 0;
    }

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    /// <summary>
    /// Pasa a la sala nueva (vacía: fuera de una partida). <see cref="MultiplayerRunner"/> lo llama antes de recibir lo
    /// del frame, justo después de avisar del cambio: en el frame en que se cambia de sala se tarda (los objetos de la sala
    /// se preparan), y lo que el dueño contestaba al aviso en ese mismo frame, los muertos de la sala, llegaba con la sala
    /// vieja aún puesta y se descartaba. Quien entraba después veía vivos los enemigos que el otro ya había matado, le
    /// pegaban, y a los 10 s (la siguiente foto) desaparecían sin morir (issue #35).
    /// </summary>
    public void SetScene(string scene) {
        if (_session == null || scene == _scene) {
            return;
        }

        SaveWonArenaDeaths();
        var hash = PlayerSnapshot.HashScene(scene);
        ClearPendingSpawns();
        // Las manchas de Sheo son de su sala: guardadas, le llegaban a quien entrara en la pelea siguiente
        ClearPaint();
        RemoveSpawnedCopies();
        _enemies.Clear();
        _byId.Clear();
        _byHealth.Clear();
        _caged.Clear();
        _cagedByPath.Clear();
        _soundFsms.Clear();
        _runningEffects.Clear();
        _delayedSends.Clear();
        _pendingFlags.Clear();
        _enemyFsms.Clear();
        _pendingControl.Clear();
        if (hash != _sceneHash) {
            _pendingHealth.Clear();
        }

        _scene = scene;
        _sceneHash = hash;
        if (scene.Length == 0) {
            return;
        }

        // El host sabe qué murió aquí antes (aunque la sala estuviera vacía)
        if (_session.IsHost && _deadByScene.TryGetValue(scene, out var dead)) {
            foreach (var id in dead) {
                _pendingHealth[id] = (HealthKind.AlreadyDead, 0);
            }
        }

        Scan();
        _rescanAt = Time.unscaledTime + 1.5f;
    }

    public void Update(string scene) {
        if (_session == null) {
            return;
        }

        SaveWonArenaDeaths();
        SetScene(scene);
        if (scene.Length == 0) {
            return;
        }

        FlushSpawns();
        if (_rescanAt > 0f && Time.unscaledTime >= _rescanAt) {
            _rescanAt = 0f;
            Scan();
        }

        // Una parte de la sala cargada aparte después (la del jefe; en un PC lento tarda más que el repaso de arriba)
        if (SceneLoads.ShouldRescan(ref _seenLoads, ref _loadRescanAt)) {
            Scan();
        }

        var owner = _session.OwnerOf(scene);
        var isOwner = owner == _session.LocalId;
        var now = Time.unscaledTime;
        if (owner != 0) {
            if (isOwner && now >= _nextAssign && _session.CanSend) {
                _nextAssign = now + 0.5f;
                AssignControllers();
                if (now >= _nextControlResync) {
                    _nextControlResync = now + ControlResyncInterval;
                    ResendControllers();
                }
            }

            for (var i = _enemies.Count - 1; i >= 0; i--) {
                var enemy = _enemies[i];
                if (!enemy.LinkedResolved && now - enemy.ScannedAt >= LinkedResolveDelay) {
                    ResolveLinked(enemy);
                    AddSatellites(enemy);
                    CollectExternalParts(enemy);
                }

                // Un ZERO HP tras el que la vida volvió a subir era un cambio de fase, no la muerte
                if (enemy.ZeroHp && !enemy.Puppet && enemy.Health != null && !enemy.Health.isDead && enemy.Health.hp > 0 &&
                    now - enemy.ZeroHpAt > ZeroHpPhaseSeconds) {
                    enemy.ZeroHp = false;
                    Log.Info($"{enemy.Root.name}: ZERO HP era un cambio de fase (vuelve a tener {enemy.Health.hp} de vida)");
                }

                // Y lo mismo si su lógica pasó por estados de muerte: si no, quedaba "muriendo" para siempre y al caer quien
                // lo movía seguía en su PC, persiguiendo al caído y sin atacar a quien seguía en pie (la última fase de Sly)
                if (enemy.DeathState && enemy.DeathStateAtZeroHp && !enemy.ZeroHp && !enemy.Puppet && enemy.Health != null &&
                    !enemy.Health.isDead && enemy.Health.hp > 0 && !InDeathState(enemy)) {
                    enemy.DeathState = false;
                    enemy.DeathStateAtZeroHp = false;
                    _nextAssign = 0f;
                    Log.Info($"{enemy.Root.name}: su muerte era un cambio de fase; vuelve a poder cambiar de PC");
                }

                if (enemy.Spawned) {
                    // Copia de algo creado por quien ya no está en la sala: aquí ya nadie la mueve
                    if (enemy.Puppet && !InScene(enemy.Controller)) {
                        RemoveSpawned(enemy);
                        continue;
                    }

                    // Un proyectil sin nadie que lo mueva se quedaba quieto en el aire, dañando: los enemigos de quien
                    // pausa pasan a otro PC, pero lo que dispararon sigue con él (ver CopyAbandoned)
                    if (enemy.Puppet && enemy.Health == null && CopyAbandoned(enemy, now)) {
                        Log.Info($"{enemy.Root.name}: se quita la copia, {enemy.Controller} ya no la mueve");
                        RemoveSpawned(enemy);
                        continue;
                    }

                    // Los proyectiles siguen siempre a quien los creó; los bichos con vida pueden pasar a otro (ver
                    // AssignControllers) y siguen como los demás enemigos
                    if (enemy.Health == null) {
                        continue;
                    }
                }

                // Los muertos se quedan como están (su muerte sigue su curso), también los que murieron en otro PC: los de
                // muerte especial no quedan muertos para el juego hasta acabarla y se volvían a hacer marioneta a mitad
                if (enemy.Health == null || enemy.Health.isDead || enemy.DiedElsewhere) {
                    ReleaseSatellites(enemy);
                    continue;
                }

                // El que huye en vez de morir (el Guardián de Cristal la primera vez) se apaga: sus trampas también se
                // sueltan. Si no, en las marionetas se quedaba un rayo de las torretas a medias, que además seguía dañando
                if (enemy.Root != null && enemy.Root.activeInHierarchy) {
                    enemy.SeenActive = true;
                } else if (enemy.SeenActive) {
                    ReleaseSatellites(enemy);
                }

                // El dueño nunca lo repartió ni llega nada suyo de él: no lo tiene (una parte de la sala que en su PC no se
                // cargó). Lo reclama este PC; si no, nadie lo movía y el jefe se quedaba quieto en todos
                if (enemy.Puppet && !isOwner && enemy.Controller == 0 && enemy.OrphanHolders == null && !enemy.Spawned &&
                    enemy.LastStateAt < enemy.ScannedAt && now - enemy.ScannedAt > OrphanSeconds && _session.CanSend) {
                    AnnounceOrphan(enemy);
                }

                // El que lo reparte entre los que lo tienen: al más cercano, como el dueño con los suyos
                if (enemy.OrphanHolders != null && now >= enemy.NextOrphanAssign && OrphanAssigner(enemy) == _session.LocalId &&
                    _session.CanSend) {
                    enemy.NextOrphanAssign = now + 0.5f;
                    var next = PickController(enemy, ControllerOf(enemy, owner), enemy.OrphanHolders, now);
                    if (next != 0) {
                        // Primero se aplica: el número de asignación nuevo sale de ahí
                        ApplyControl(enemy, next);
                        SendOrphan(enemy, next, enemy.Ownership.Current);
                    }
                }

                var local = ControllerOf(enemy, owner) == _session.LocalId;
                if (local && enemy.HandoverReady && !HandoverUsable(enemy, now, enemy.Puppet)) {
                    enemy.Handover = null;
                    enemy.HandoverReady = false;
                }

                if (local && enemy.Puppet) {
                    // Pasa a moverlo este PC: desde como lo dejó el anterior (si sigue aquí, espera a saberlo)
                    if (enemy.HandoverReady || enemy.PreviousController == _session.LocalId ||
                        !InScene(enemy.PreviousController) || now - enemy.LastSwitch > HandoverTimeout) {
                        TakeOver(enemy);
                    }
                } else if (local && enemy.HandoverReady) {
                    // Recién llegado a la sala (sus enemigos aún no son marionetas) y ya se lo dieron: sigue desde como lo
                    // dejó el anterior. Antes el traspaso se descartaba y seguía con lo recién cargado (un jefe a mitad del
                    // combate empezaba de nuevo y la marioneta del otro saltaba al sitio del principio)
                    TakeOver(enemy);
                } else if (!local && !enemy.Puppet && now - enemy.ScannedAt >= PuppetDelay) {
                    SetPuppet(enemy, true);
                    _released.Add(enemy);
                }
            }
        }

        DissolveAttachedSpawns();
        UpdateCorpses();
        UpdateReal(isOwner);
        UpdatePuppets();
        UpdateClimbers();
        UpdateActivators();
        UpdateAttackListens();
        UpdateRunningEffects();
        UpdateDelayedSends();
        UpdatePendingFlags();
        UpdateWakeGates();
        UpdateCreatedResends();
    }

    /// <summary>
    /// Si el traspaso guardado es el de este cambio. El traspaso va a toda la sala, sin destino: un PC que solo miraba
    /// lo guardaba y, si mucho después pasaba a moverlo él (el dueño nunca recibe sus propios cambios, así que no se le
    /// borraba), lo tomaba con aquel estado y el jefe volvía a un ataque o una fase anterior. Vale si es reciente y lo
    /// envió quien lo movía antes según este PC (o alguien que ya salió de la sala, que lo deja al irse). Un recién
    /// llegado a la sala (<paramref name="puppet"/> falso) aún no sabe quién lo movía: solo se mira que sea reciente.
    /// </summary>
    private bool HandoverUsable(Enemy enemy, float now, bool puppet) {
        if (now - enemy.HandoverAt > HandoverMaxAge) {
            Log.Info($"{enemy.Root.name}: traspaso de hace {now - enemy.HandoverAt:0.0} s, se descarta");
            return false;
        }

        if (puppet && !enemy.HandoverLeft && enemy.HandoverFrom != enemy.PreviousController && InScene(enemy.HandoverFrom)) {
            Log.Info($"{enemy.Root.name}: traspaso de {enemy.HandoverFrom}, pero lo movía {enemy.PreviousController}: " +
                     "se descarta");
            return false;
        }

        // El mismo remitente puede aparecer dos veces como anterior (A→B→A→D en menos de 5 s): solo vale el traspaso de
        // la asignación inmediatamente anterior a la de este PC
        if (!enemy.Ownership.AcceptsHandover(enemy.HandoverEpochKnown, enemy.HandoverEpoch)) {
            Log.Info($"{enemy.Root.name}: traspaso de la asignación {enemy.HandoverEpoch}, pero la anterior era la " +
                     $"{enemy.Ownership.Previous}: se descarta");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Si la copia de un proyectil se quedó sin quien la mueve: su creador tiene el juego en pausa (allí está parado), o no
    /// llega nada de él (hasta un proyectil quieto, como un cristal clavado, envía su estado cada medio segundo). Pasa
    /// también si su aviso de crearse llegó después del de acabarse.
    /// </summary>
    private static bool CopyAbandoned(Enemy enemy, float now) =>
        (Features.HostSettings.Current.PauseStopsGame && Features.PartyState.IsPaused(enemy.Controller)) ||
        now - Mathf.Max(enemy.LastStateAt, enemy.ScannedAt) > CopySilentSeconds;

    /// <summary>El juego está cambiando de sala (desde que empieza hasta que la nueva está lista).</summary>
    internal static bool InSceneTransition() => GameManager.instance != null && GameManager.instance.IsInSceneTransition;

    private bool OthersInScene() {
        foreach (var player in _session.Players) {
            if (!player.IsLocal && player.Scene == _scene) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Los enemigos que mueve este PC: su vida, muerte y estado a los demás (el dueño de la sala, también la foto).</summary>
    private void UpdateReal(bool roomOwner) {
        if (!_session.CanSend) {
            return;
        }

        var others = OthersInScene();
        // Solo repaso: de los que mueve otro PC se envían solo las muertes (su vida vista aquí puede ir por detrás de la
        // que ya mandó quien lo mueve, y la pisaría)
        var checkOnly = false;
        if (roomOwner && others && Time.unscaledTime >= _nextHealthCheck) {
            _nextHealthCheck = Time.unscaledTime + HealthCheckInterval;
            checkOnly = !_sendSnapshot;
            _sendSnapshot = true;
        }

        var snapshot = _sendSnapshot && roomOwner;

        // Jefes atascados que mueve este PC, también a solas en la sala (ver UnstickBoss)
        if (Time.unscaledTime >= _nextUnstickCheck) {
            _nextUnstickCheck = Time.unscaledTime + 0.5f;
            foreach (var enemy in _enemies) {
                if (enemy.Root != null && !enemy.MageWaveChecked) {
                    NoteMageWave(enemy);
                }

                if (enemy.Root != null && !enemy.ReportedDead && !enemy.Puppet) {
                    UnstickBoss(enemy);
                    EndRunawayChase(enemy);
                    RewakeColosseumMage(enemy);
                }
            }
        }

        // Vida y muertes (fiable). Las muertes se apuntan en el host aunque no haya nadie más en la sala
        _healthOut.Clear();
        _killedOut.Clear();
        ReportWonArenaKills();
        for (var i = _enemies.Count - 1; i >= 0; i--) {
            var enemy = _enemies[i];
            // Lo creado en combate que ya no está (vuelto al pool o destruido): desaparece también en los demás. Si era
            // una copia, solo aquí: el original lo quita quien lo mueve (una copia puede acabar sola, como el tarro del
            // Coleccionista al llegar abajo, y borraría el original antes de que soltara su bicho)
            if (enemy.Spawned && (enemy.Root == null || !enemy.Root.activeInHierarchy || BackInCage(enemy))) {
                if (KeepForCorpse(enemy)) {
                    enemy.ReportedDead = true;
                    continue;
                }

                // Salvo un disparo: si su copia chocó (con el caballero de este PC o con una pared), en los demás también
                // se acaba ahí, en vez de seguir y atravesar a este jugador
                if (!enemy.Puppet || enemy.Root != null && enemy.Root.GetComponent<EnemyBullet>() != null) {
                    SendDespawn(enemy.Id);
                }

                // Una copia que volvió sola al pool (una bala, `EnemyBullet` se recicla aunque esté apagado) vuelve a estar
                // como el juego la dejó: si no, la siguiente vez que este PC la sacara para un enemigo suyo salía apagada,
                // sin gravedad y sin reciclarse
                if (enemy.Puppet && enemy.Root != null) {
                    SetPuppet(enemy, false);
                }

                Forget(enemy);
                continue;
            }

            if (enemy.Spawned && enemy.Health == null) {
                continue;
            }

            // Los que mueve otro PC: solo entran en la foto para quien llega
            if (enemy.Puppet) {
                if (snapshot && enemy.Health != null) {
                    if (enemy.ReportedDead || enemy.Health.isDead) {
                        _healthOut.Add((enemy.Id, HealthKind.AlreadyDead, 0));
                    } else if (!checkOnly) {
                        _healthOut.Add((enemy.Id, HealthKind.Update, enemy.Health.hp));
                    }
                }

                continue;
            }

            // Los muertos se recuerdan aunque su objeto ya no exista (el juego lo destruye al morir); dentro de la
            // sala, un enemigo destruido es un enemigo muerto
            if (enemy.ReportedDead) {
                if (snapshot) {
                    _healthOut.Add((enemy.Id, HealthKind.AlreadyDead, 0));
                }

                continue;
            }

            // Destruido durante un cambio de sala no es muerto: la sala se está descargando. Al volver a cargar la misma
            // sala ("Recargar sala", "Ir con" a la sala en la que ya se está) su nombre no cambia hasta que la nueva está
            // lista, y antes todos sus enemigos se daban por muertos hasta el banco (el Falso Caballero no salía)
            if (enemy.Health == null && InSceneTransition()) {
                continue;
            }

            var dead = enemy.Health == null || enemy.Health.isDead;
            if (dead) {
                enemy.ReportedDead = true;
                enemy.DiedAt = Time.unscaledTime;
                // Con el tipo de ataque que lo mató (en el número, que en una muerte no se usaba): las muertes por
                // salpicadura o por el agua de la Ciudad no sueltan geo y las de ácido, agua o hechizo dejan otro cadáver
                _healthOut.Add((enemy.Id, HealthKind.Died, (int) enemy.KilledBy));
                if (enemy.StaysDead && !enemy.Spawned && !enemy.Created && !RepeatsEveryVisit(_scene)) {
                    // De una arena sin ganar: el host lo recuerda muerto solo cuando se gane (si se sale antes, la arena
                    // empieza de cero con todos)
                    if (InUnwonArena(enemy)) {
                        _arenaKillsPending.Add((enemy.Id, enemy.Arena));
                    } else {
                        _killedOut.Add(enemy.Id);
                    }
                }
            } else if (enemy.Health.hp != enemy.LastHp || snapshot) {
                enemy.LastHp = enemy.Health.hp;
                _healthOut.Add((enemy.Id, HealthKind.Update, enemy.LastHp));
            }
        }

        if (roomOwner) {
            _sendSnapshot = false;
        }

        ReportKilled();
        if (!others) {
            return;
        }

        SendHealth();

        // Estado continuo (no fiable), 30 veces por segundo; las piezas, a la vez
        var tick = (uint) (Time.unscaledTimeAsDouble * NetConstants.TickRate);
        if (tick / StateTickDivider == _lastTick / StateTickDivider) {
            return;
        }

        _lastTick = tick;
        if (_lastForward.Count > 256) {
            _lastForward.Clear();
        }

        SendParts(tick);
        SendLinked(_sendLinkedSnapshot || _linkedRefreshDue);
        _sendLinkedSnapshot = false;
        _linkedRefreshDue = false;
        foreach (var enemy in _enemies) {
            enemy.SendFull = false;
        }
        PacketWriter writer = null;
        var countPosition = 0;
        var count = 0;
        for (var i = 0; i < _enemies.Count; i++) {
            var enemy = _enemies[i];
            if (enemy.Root == null || enemy.ReportedDead || enemy.Puppet) {
                continue;
            }

            var state = Capture(enemy, tick);
            var calm = IsCalmHere(enemy);
            var scripted = InScriptedSceneHere(enemy);
            var noBounce = enemy.NonBouncer != null && enemy.NonBouncer.active;
            if (state.X != enemy.LastSent.X || state.Y != enemy.LastSent.Y) {
                enemy.StopRepeats = 0;
            } else if (enemy.StopRepeats <= MaxStopRepeats) {
                enemy.StopRepeats++;
            }

            var settling = enemy.StopRepeats is > 0 and <= MaxStopRepeats;
            if (!settling && state.SameLook(enemy.LastSent) && state.Rotation == enemy.LastSent.Rotation &&
                state.Extra == enemy.LastSent.Extra && state.Damage == enemy.LastSent.Damage && state.Z == enemy.LastSent.Z &&
                calm == enemy.LastSentCalm && scripted == enemy.LastSentScripted && noBounce == enemy.LastSentNoBounce &&
                tick - enemy.LastSentTick < KeepAliveTicks) {
                continue;
            }

            enemy.LastSent = state;
            enemy.LastSentCalm = calm;
            enemy.LastSentScripted = scripted;
            enemy.LastSentNoBounce = noBounce;
            enemy.LastSentTick = tick;
            // Cada enemigo ocupa 24 bytes: en salas con muchos (las jaulas del Coliseo) van en varios mensajes
            if (writer == null || count == MaxEntriesPerMessage || writer.Position > StatesMessageLimit) {
                if (writer != null) {
                    FinishStates(writer, countPosition, count);
                }

                writer = _session.Begin(EnemyStates);
                writer.WriteUShort(_sceneHash);
                writer.WriteUInt(tick);
                countPosition = writer.Position;
                writer.WriteByte(0);
                count = 0;
            }

            writer.WriteUInt(enemy.Id);
            writer.WriteFloat(state.X);
            writer.WriteFloat(state.Y);
            writer.WriteFloat(state.Z);
            writer.WriteByte((byte) ((state.FacingRight ? 1 : 0) | (state.Visible ? 2 : 0) | (calm ? CalmStateFlag : 0) |
                                     (scripted ? ScriptedStateFlag : 0) | (noBounce ? NoBounceStateFlag : 0)));
            writer.WriteUShort(state.SpriteId);
            writer.WriteByte(state.Collection);
            writer.WriteUShort(state.Rotation);
            writer.WriteByte(state.Extra);
            writer.WriteByte(state.Damage);
            count++;
        }

        if (writer != null) {
            FinishStates(writer, countPosition, count);
        }
    }

    private void FinishStates(PacketWriter writer, int countPosition, int count) {
        var end = writer.Position;
        writer.Seek(countPosition);
        writer.WriteByte((byte) count);
        writer.Seek(end);
        _session.End();
    }

    /// <summary>
    /// Estado del enemigo: posición, orientación y giro, si está activo, si se dibuja y si choca (los que se entierran o
    /// se vuelven intangibles), si es invencible y desde dónde, y animación (clip en SpriteId, fotograma en Collection).
    /// </summary>
    private static PlayerSnapshot Capture(Enemy enemy, uint tick) {
        var transform = enemy.Transform;
        var position = transform.position;
        var scale = transform.localScale;
        var health = enemy.Health;
        var extra = health != null ? (health.InvincibleFromDirection & 0x0F) << 4 : 0;
        if (enemy.Renderer == null || enemy.Renderer.enabled) {
            extra |= ShownFlag;
        }

        if (enemy.Collider == null || enemy.Collider.enabled) {
            extra |= SolidFlag;
        }

        if (health != null && health.IsInvincible) {
            extra |= InvincibleFlag;
        }

        if (scale.y < 0f) {
            extra |= FlippedYFlag;
        }

        var state = new PlayerSnapshot {
            Tick = tick,
            X = position.x,
            Y = position.y,
            Z = position.z,
            FacingRight = scale.x < 0f,
            Visible = enemy.Root.activeInHierarchy,
            Rotation = (ushort) Mathf.RoundToInt(Mathf.Repeat(transform.eulerAngles.z, 360f) * 100f),
            Extra = (byte) extra,
            // Retenido dormido (esperando a que lleguen todos) no daña: duerme al fondo, pero su caja está en el plano del
            // caballero y, sin despertar, golpeaba sin verse (issue #34, Mawlek)
            Damage = enemy.Damage != null && !enemy.WaitingWake ? (byte) Mathf.Clamp(enemy.Damage.damageDealt, 0, 255) : (byte) 0
        };

        var animator = enemy.Animator;
        var clip = animator != null ? animator.CurrentClip : null;
        if (clip != null) {
            if (clip != enemy.LastClip) {
                enemy.LastClip = clip;
                var index = Array.IndexOf(animator.Library.clips, clip);
                enemy.LastClipIndex = index < 0 ? ushort.MaxValue : (ushort) index;
            }

            state.SpriteId = enemy.LastClipIndex;
            state.Collection = (byte) Mathf.Clamp(animator.CurrentFrame, 0, 255);
        } else {
            state.SpriteId = ushort.MaxValue;
        }

        return state;
    }

    private void SendHealth() {
        if (_healthOut.Count == 0) {
            return;
        }

        for (var start = 0; start < _healthOut.Count; start += MaxEntriesPerMessage) {
            var count = Math.Min(MaxEntriesPerMessage, _healthOut.Count - start);
            var writer = _session.Begin(EnemyHealth);
            writer.WriteUShort(_sceneHash);
            writer.WriteByte((byte) count);
            for (var i = start; i < start + count; i++) {
                var (id, kind, hp) = _healthOut[i];
                writer.WriteUInt(id);
                writer.WriteByte((byte) kind);
                writer.WriteInt(hp);
            }

            _session.End();
        }
    }

    private void ReportKilled() {
        if (_killedOut.Count == 0) {
            return;
        }

        if (_session.IsHost) {
            RememberDead(_scene, _killedOut);
            return;
        }

        for (var start = 0; start < _killedOut.Count; start += MaxEntriesPerMessage) {
            var count = Math.Min(MaxEntriesPerMessage, _killedOut.Count - start);
            var writer = _session.Begin(EnemyKilled);
            writer.WriteString(_scene);
            writer.WriteByte((byte) count);
            for (var i = start; i < start + count; i++) {
                writer.WriteUInt(_killedOut[i]);
            }

            _session.End();
        }
    }

    /// <summary>
    /// Salas cuyo combate empieza de cero cada vez que se entra (las pruebas del Coliseo): sus enemigos no quedan muertos
    /// hasta el banco. Si no, al repetir una prueba sin descansar, los Mage de las oleadas (son de la sala, no de una
    /// jaula) no aparecían y la oleada 46 de Oro esperaba para siempre a uno que el host daba por muerto.
    /// </summary>
    private static bool RepeatsEveryVisit(string scene) => scene.StartsWith("Room_Colosseum_", StringComparison.Ordinal);

    /// <summary>
    /// Si el enemigo cuenta para una arena (Battle Scene, fuera del Coliseo) cuyo combate aún no se ganó (su FSM
    /// «Battle Control» tiene <c>Activated</c> en falso). Esa arena empieza de cero cada vez que se carga la sala, con
    /// todos sus enemigos; en el juego de uno no se puede salir a mitad (las puertas se cierran y morir olvida a los
    /// muertos), pero en coop sí («Ir con», recargar la sala), y al volver la oleada esperaba para siempre a un enemigo
    /// que el host o el propio juego daban por muerto.
    /// </summary>
    private static bool InUnwonArena(Enemy enemy) => ArenaUnwon(enemy.Arena);

    private static bool ArenaUnwon(GameObject arena) {
        if (arena == null) {
            return false;
        }

        var won = FSMUtility.LocateFSM(arena, "Battle Control")?.FsmVariables.FindFsmBool("Activated");
        return won != null && !won.Value;
    }

    /// <summary>
    /// Que el juego no guarde la muerte de un enemigo de arena mientras su combate no se gane: su
    /// <c>PersistentBoolItem</c> la apunta al morir (<c>EnemyDeathEffects</c>) y al salir de la sala, y al volver sin
    /// descansar el juego lo apagaba sin descontarlo de la oleada; el que entraba así se lo contaba además al dueño de
    /// la sala como muerto. Ganado el combate sí se guarda, como siempre. Va justo después de
    /// <c>HealthManager.Awake</c>, que pone el suyo: el último en el evento decide. Solo en coop.
    /// </summary>
    private static void KeepArenaRestartable(HealthManager health) {
        var arena = BattleSceneField?.GetValue(health) as GameObject;
        var item = arena != null ? health.GetComponent<PersistentBoolItem>() : null;
        if (item == null) {
            return;
        }

        item.OnGetSaveState += (ref bool dead) => {
            if (dead && _active != null && ArenaUnwon(arena)) {
                dead = false;
                // Se apunta el dato, no el objeto: muchos se destruyen al morir (el Mantis Heavy de Fungus3_39)
                var data = item.persistentBoolData;
                if (!ArenaDeathsPending.Exists(p => p.Data.sceneName == data.sceneName && p.Data.id == data.id)) {
                    ArenaDeathsPending.Add((new PersistentBoolData {
                        sceneName = data.sceneName, id = data.id, activated = true, semiPersistent = data.semiPersistent
                    }, arena));
                }
            }
        };
    }

    /// <summary>
    /// Muertes de enemigos de arena que no se guardaron porque su combate aún no estaba ganado (ver
    /// <see cref="KeepArenaRestartable"/>). El último en caer muere antes de que la arena se dé por ganada, y los que no
    /// van en una oleada (el Mantis Heavy de Fungus3_39, el Mage de Ruins1_09) solo siguen muertos por ese dato.
    /// </summary>
    private static readonly List<(PersistentBoolData Data, GameObject Arena)> ArenaDeathsPending = new();

    /// <summary>
    /// Ganada la arena, se guarda la muerte de los suyos que quedó pendiente, como hace el juego. Si la sala se
    /// descarga antes (se sale a mitad del combate), se olvidan y la arena vuelve a empezar con todos.
    /// </summary>
    private static void SaveWonArenaDeaths() {
        for (var i = ArenaDeathsPending.Count - 1; i >= 0; i--) {
            var (data, arena) = ArenaDeathsPending[i];
            if (arena == null) {
                ArenaDeathsPending.RemoveAt(i);
            } else if (!ArenaUnwon(arena)) {
                ArenaDeathsPending.RemoveAt(i);
                SceneData.instance.SaveMyState(data);
            }
        }
    }

    /// <summary>Muertos de este PC en una arena aún sin ganar, que el host recordará cuando se gane.</summary>
    private readonly List<(uint Id, GameObject Arena)> _arenaKillsPending = new();

    /// <summary>
    /// Ganada la arena, sus muertos pasan a ser de los que el host recuerda hasta el banco (y cuenta a quien llegue
    /// tarde). Si la sala se descarga antes, se olvidan.
    /// </summary>
    private void ReportWonArenaKills() {
        for (var i = _arenaKillsPending.Count - 1; i >= 0; i--) {
            var (id, arena) = _arenaKillsPending[i];
            if (arena == null) {
                _arenaKillsPending.RemoveAt(i);
            } else if (!ArenaUnwon(arena)) {
                _arenaKillsPending.RemoveAt(i);
                _killedOut.Add(id);
            }
        }
    }

    private void RememberDead(string scene, List<uint> ids) {
        if (!_deadByScene.TryGetValue(scene, out var dead)) {
            dead = new HashSet<uint>();
            _deadByScene[scene] = dead;
        }

        foreach (var id in ids) {
            dead.Add(id);
        }
    }

    private void OnKilled(SessionPlayer from, PacketReader reader) {
        var scene = reader.ReadString(128);
        var count = reader.ReadByte();
        _killedOut.Clear();
        for (var i = 0; i < count; i++) {
            _killedOut.Add(reader.ReadUInt());
        }

        // Solo se acepta de quien está en esa sala
        if (_session.IsHost && from.Scene == scene) {
            RememberDead(scene, _killedOut);
        }

        _killedOut.Clear();
    }

    /// <summary>Alguien descansó: el host olvida los muertos (vuelven al entrar de nuevo en cada sala).</summary>
    private void ClearDead() {
        if (_session != null && _session.IsHost) {
            _deadByScene.Clear();
        }
    }

    /// <summary>Este jugador descansó en un banco o murió.</summary>
    private void OnLocalRest() {
        if (_session == null || Time.unscaledTime - _lastRest < 3f) {
            return;
        }

        _lastRest = Time.unscaledTime;
        if (_session.IsHost) {
            Log.Info("Banco o muerte: los enemigos vuelven a aparecer");
            ClearDead();
        } else if (_session.CanSend) {
            Log.Info("Banco o muerte: se avisa al host para que los enemigos vuelvan a aparecer");
            _session.Begin(Rested);
            _session.End();
        }
    }

    /// <summary>
    /// Los finales de la Radiancia: la del Panteón de Hallownest (Radiancia Absoluta) y la del sueño del Hollow Knight
    /// (final de Sueño Eterno). Recibe el golpe final y empieza la escena de la sombra del caballero, con los golpes que da
    /// cada jugador con su botón. Desde ese estado, cada PC sigue el final con su propia lógica: antes lo llevaba el PC que
    /// la movía, el jefe podía pasar a otro a mitad (su espera de esos golpes parecía un reposo), los golpes del que la
    /// movía salían solos en los demás y su escena se veía a medias o se quedaba esperando en los otros PCs (issue #25).
    /// </summary>
    private static readonly HashSet<string> FinaleBosses = new() { "Absolute Radiance", "Radiance" };

    private static bool IsFinaleBoss(string name) => FinaleBosses.Contains(name);

    private const string FinaleState = "Final Impact";

    /// <summary>Sala en la que este PC lleva su propio final (ver <see cref="FinaleRunning"/>).</summary>
    private string _finaleScene;

    /// <summary>Este PC sigue por su cuenta el final de la Radiancia (ver <see cref="FinaleBosses"/>).</summary>
    public static bool FinaleRunning => _active != null && _active._finaleScene != null && _active._finaleScene == _active._scene;

    /// <summary>
    /// Deja de seguir al jefe en este PC: su lógica sigue aquí sola. En una marioneta, desde el estado al que llegó el
    /// que lo movía (<paramref name="fsm"/>).
    /// </summary>
    private void StartFinale(Enemy enemy, PlayMakerFSM fsm) {
        Log.Info($"{enemy.Root.name}: su final sigue en cada PC por su cuenta");
        _finaleScene = _scene;
        if (fsm != null) {
            SetPuppet(enemy, false);
            fsm.SetState(FinaleState);
        }

        BringHeroToFinale(enemy);
        Forget(enemy);
    }

    /// <summary>Lo que puede quedar el caballero por debajo de la Radiancia en su final sin subirlo.</summary>
    private const float FinaleReach = 15f;

    /// <summary>Las zonas de la subida final, con su punto de reaparición en cada plataforma.</summary>
    private const string AscendRespawns = "Ascend Respawns";

    /// <summary>
    /// El caballero de este PC se quedó abajo (en el abismo, reapareciendo) cuando otro dio el golpe final: su final
    /// sale donde está él (el caballero se parte en su sitio) y no lo veía. Se sube a la última plataforma.
    /// </summary>
    private static void BringHeroToFinale(Enemy enemy) {
        var hero = Knight.Instance;
        if (hero == null || enemy.Root == null || hero.transform.position.y >= enemy.Transform.position.y - FinaleReach) {
            return;
        }

        Transform top = null;
        foreach (var marker in UnityEngine.Object.FindObjectsByType<HazardRespawnMarker>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None)) {
            var parent = marker.transform.parent;
            if (parent != null && parent.parent != null && parent.parent.name == AscendRespawns &&
                marker.gameObject.scene == enemy.Root.scene && (top == null || marker.transform.position.y > top.position.y)) {
                top = marker.transform;
            }
        }

        if (top == null) {
            return;
        }

        Log.Info($"{enemy.Root.name}: el caballero de este PC estaba abajo; sube a la última plataforma para su final");
        hero.SetHazardRespawn(top.position, hero.cState.facingRight);
        hero.transform.position = new Vector3(top.position.x, top.position.y, hero.transform.position.z);
        if (hero.GetComponent<Rigidbody2D>() is { } body) {
            body.velocity = Vector2.zero;
        }
    }

    /// <summary>Apunta si el estado al que pasó allí espera el botón de atacar (o deja de esperarlo).</summary>
    private static void NoteAttackListen(Enemy enemy, byte fsmIndex, HutongGames.PlayMaker.FsmState state) {
        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.ListenForAttack { Enabled: true, wasPressed: { } pressed } &&
                !string.IsNullOrEmpty(pressed.Name)) {
                enemy.AttackListen = (fsmIndex, pressed.Name);
                return;
            }
        }

        if (enemy.AttackListen is { } listen && listen.Fsm == fsmIndex) {
            enemy.AttackListen = null;
        }
    }

    /// <summary>
    /// El botón de atacar de este jugador, a un jefe que lo espera en el PC que lo mueve: su lógica solo escucha al caballero
    /// de ese PC. Al final del Panteón de Hallownest (la Radiancia Absoluta en el suelo), solo el que la movía podía dar
    /// los golpes de sombra; los demás miraban.
    /// </summary>
    private void UpdateAttackListens() {
        // Como ListenForAttack: el botón tal cual, aunque el caballero no tenga el control (en ese final no lo tiene)
        var input = InputHandler.Instance;
        if (input == null || !input.inputActions.attack.WasPressed ||
            GameManager.instance != null && GameManager.instance.isPaused) {
            return;
        }

        foreach (var enemy in _enemies) {
            if (enemy.Puppet && enemy.AttackListen is { } listen) {
                Log.Info($"{enemy.Root.name}: botón de atacar de este jugador, al PC que lo mueve ({listen.Event})");
                ForwardEvent(enemy, listen.Fsm, listen.Event);
            }
        }
    }

    /// <summary>Capa del suelo y las paredes.</summary>
    private const int TerrainMask = 1 << 8;

    /// <summary>
    /// Dibujado por delante de lo último que llegó (siguiendo su velocidad), no atraviesa el suelo ni las paredes: allí se
    /// habría parado, y el aviso de que se paró aún viene de camino.
    /// </summary>
    private static void StopAheadAtTerrain(Enemy enemy, ref PlayerSnapshot state) {
        if (!enemy.Buffer.TryGetNewest(out var newest)) {
            return;
        }

        var from = new Vector2(newest.X, newest.Y);
        var step = new Vector2(state.X, state.Y) - from;
        var distance = step.magnitude;
        if (distance < 0.1f) {
            return;
        }

        var size = Vector2.zero;
        var center = Vector2.zero;
        if (enemy.Collider != null && enemy.Collider.enabled) {
            // Un poco más pequeña: apoyado en el suelo o pegado a la pared, moverse a lo largo no cuenta como choque
            var bounds = enemy.Collider.bounds;
            size = (Vector2) bounds.size - new Vector2(0.1f, 0.1f);
            center = bounds.center - enemy.Transform.position;
        }

        var hit = size.x > 0f && size.y > 0f
            ? Physics2D.BoxCast(from + center, size, 0f, step / distance, distance, TerrainMask)
            : Physics2D.Raycast(from, step / distance, distance, TerrainMask);
        if (hit.collider != null) {
            var stop = from + step / distance * hit.distance;
            state.X = stop.x;
            state.Y = stop.y;
        }
    }

    /// <summary>El enemigo del que cuelga si no tiene cuerpo físico propio (ver <see cref="Enemy.AttachedTo"/>).</summary>
    private static HealthManager AttachedTo(HealthManager health) {
        var parent = health.transform.parent;
        return parent != null && health.GetComponent<Rigidbody2D>() == null
            ? parent.GetComponentInParent<HealthManager>(true)
            : null;
    }

    /// <summary>
    /// Los que van pegados a otro, cuando ese ya está en su sitio: a la misma distancia de él que en el PC que los mueve. El
    /// juego también los esconde así (la larva del Falso Caballero espera muy por encima de la sala con la armadura cerrada).
    /// </summary>
    private void PlaceAttached() {
        var frame = Time.frameCount;
        for (var i = 0; i < _enemies.Count; i++) {
            var enemy = _enemies[i];
            if (enemy.AttachedTo is null || enemy.SampleFrame != frame || enemy.Transform == null) {
                continue;
            }

            enemy.Transform.position = enemy.AttachedTo != null && _byHealth.TryGetValue(enemy.AttachedTo, out var body) &&
                                       body.SampleFrame == frame && body.Transform != null
                ? body.Transform.position + (enemy.Sample - body.Sample)
                : enemy.Sample;
        }
    }

    private void UpdatePuppets() {
        var time = Time.unscaledTimeAsDouble;
        var frame = Time.frameCount;
        for (var i = 0; i < _enemies.Count; i++) {
            var enemy = _enemies[i];
            // Antes de todo: una pieza retenida se apaga a su hora aunque el enemigo acabe de morir o de pasar a este PC
            ApplyQueuedParts(enemy);
            if (!enemy.Puppet || enemy.Root == null || enemy.Health != null && enemy.Health.isDead ||
                !enemy.Buffer.Sample(time, out var state)) {
                continue;
            }

            if (enemy.Root.activeSelf != state.Visible) {
                enemy.Root.SetActive(state.Visible);
            }

            // También la profundidad: un jefe dormido al fondo (Mawlek) pasa al primer plano al despertar, y lo que crea
            // sale desde ahí (al fondo quedaría tapado por el decorado)
            var transform = enemy.Transform;
            enemy.SampleFrame = frame;
            enemy.Sample = new Vector3(state.X, state.Y, state.Z);
            if (enemy.AttachedTo is null) {
                if (enemy.Buffer.Ahead) {
                    StopAheadAtTerrain(enemy, ref state);
                }

                transform.position = new Vector3(state.X, state.Y, state.Z);
            }

            var scale = transform.localScale;
            var flippedY = (state.Extra & FlippedYFlag) != 0;
            if ((scale.x < 0f) != state.FacingRight || (scale.y < 0f) != flippedY) {
                scale.x = state.FacingRight ? -Mathf.Abs(scale.x) : Mathf.Abs(scale.x);
                scale.y = flippedY ? -Mathf.Abs(scale.y) : Mathf.Abs(scale.y);
                transform.localScale = scale;
            }

            var rotation = state.Rotation / 100f;
            if (Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.z, rotation)) > 0.5f) {
                transform.rotation = Quaternion.Euler(0f, 0f, rotation);
            }

            // Lo que decide la lógica del dueño: si se dibuja, si choca y si los golpes le entran
            var shown = (state.Extra & ShownFlag) != 0;
            if (enemy.Renderer != null && enemy.Renderer.enabled != shown) {
                enemy.Renderer.enabled = shown;
            }

            var solid = (state.Extra & SolidFlag) != 0;
            if (enemy.Collider != null && enemy.Collider.enabled != solid) {
                enemy.Collider.enabled = solid;
            }

            if (enemy.Health != null) {
                enemy.Health.IsInvincible = (state.Extra & InvincibleFlag) != 0;
                enemy.Health.InvincibleFromDirection = state.Extra >> 4;
            }

            // Cuánto daña al tocarlo lo decide su lógica (parada aquí): sin esto, un jefe que empieza sin dañar no
            // dañaría nunca al jugador de este PC
            if (enemy.Damage != null) {
                enemy.Damage.damageDealt = FriendlyDamage(enemy, state.Damage);
            }

            var animator = enemy.Animator;
            if (animator != null && state.SpriteId != ushort.MaxValue && animator.Library != null &&
                state.SpriteId < animator.Library.clips.Length) {
                var clip = animator.Library.clips[state.SpriteId];
                if (clip != null && (animator.CurrentClip != clip || Math.Abs(animator.CurrentFrame - state.Collection) > 1)) {
                    animator.PlayFromFrame(clip, Mathf.Min(state.Collection, Math.Max(0, clip.frames.Length - 1)));
                }
            }
        }

        PlaceAttached();
    }

    // =====================================================================================================
    // Enemigos de la sala
    // =====================================================================================================

    /// <summary>Busca los enemigos de la sala, también los aún inactivos (solo crea memoria al entrar en una sala).</summary>
    private void Scan() {
        var start = ScanBudget.Begin();
        _creatorIds = null;
        // Las zonas de despertar se vuelven a buscar: la sala cambió o cargó otra parte
        _wakeRegionCache = null;
        ScanScenes();
        _creatorIds = null;
        ScanBudget.End(start);
    }

    /// <summary>El enemigo que guarda apagado un invocador hasta soltarlo (campo privado de EnemySpawner).</summary>
    private static readonly System.Reflection.FieldInfo SpawnerEnemyField =
        typeof(EnemySpawner).GetField("spawnedEnemy", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private readonly HashSet<GameObject> _spawnerHeld = new();

    private void ScanScenes() {
        // Lo que guardan los invocadores (EnemySpawner crea su enemigo apagado en Awake; el Rey Vengamosca del Salón de
        // los Dioses crea 30 al empezar) no es de la sala: se sigue al soltarlo, como lo que crea un enemigo. Si no, al
        // soltarlo quedaba apuntado dos veces y en el otro PC se encendía también el suyo, en el mismo sitio que la copia
        _spawnerHeld.Clear();
        if (SpawnerEnemyField != null) {
            foreach (var spawner in UnityEngine.Object.FindObjectsByType<EnemySpawner>(FindObjectsInactive.Include,
                         FindObjectsSortMode.None)) {
                if (SpawnerEnemyField.GetValue(spawner) is GameObject held && held != null) {
                    _spawnerHeld.Add(held);
                }
            }
        }

        for (var s = 0; s < UnitySceneManager.sceneCount; s++) {
            var unityScene = UnitySceneManager.GetSceneAt(s);
            if (!unityScene.isLoaded) {
                continue;
            }

            foreach (var root in unityScene.GetRootGameObjects()) {
                foreach (var health in root.GetComponentsInChildren<HealthManager>(true)) {
                    // La sombra es de cada jugador (su geo perdido): no es un enemigo compartido
                    if (_byHealth.ContainsKey(health) ||
                        health.gameObject.name.StartsWith("Hollow Shade", StringComparison.Ordinal)) {
                        continue;
                    }

                    // Un objeto con dos HealthManager (la segunda fase del Tirano de Almas del sueño lleva el suyo
                    // repetido, el segundo invulnerable) es un solo enemigo: el primero. Si no, salían dos enemigos con
                    // el mismo objeto y en la marioneta cada uno lo ponía en su sitio (saltaba entre dos posiciones)
                    if (health.GetComponent<HealthManager>() != health) {
                        continue;
                    }

                    if (_spawnerHeld.Contains(health.gameObject)) {
                        continue;
                    }

                    // Los de jaula (las crías de la Colmena) no son de la sala: los saca la lógica de otro enemigo
                    if (TryCage(health)) {
                        continue;
                    }

                    // Los clonados en la raíz de la sala (los de las jaulas del Coliseo) se llaman igual y Unity les da a
                    // todos el mismo puesto entre hermanos: se distinguen por dónde están al cargarla, igual en todos
                    var cloned = health.transform.parent == null && health.name.EndsWith("(Clone)", StringComparison.Ordinal);
                    var id = cloned ? CreatorId(health.gameObject) ?? PlacedId(health.transform) : ScenePaths.StableHash(health.transform);
                    if (_byId.ContainsKey(id)) {
                        id = PlacedId(health.transform) ^ 0x5bd1e995u;
                        if (_byId.ContainsKey(id)) {
                            continue;
                        }
                    }

                    // Los crea la sala al cargarse (las jaulas del Coliseo preparan así los de cada oleada): como los que
                    // crea durante la partida, no quedan muertos para siempre. Si no, al repetir una prueba sin pasar por
                    // un banco la oleada esperaba a enemigos que el host daba por muertos y el Coliseo no avanzaba
                    AddEnemy(health, id).Created = cloned;
                }
            }
        }
    }

    /// <summary>Durante un repaso de la sala: clonados en la raíz y su identificador por quién los apunta.</summary>
    private Dictionary<GameObject, uint> _creatorIds;

    /// <summary>
    /// Clonados en la raíz que apunta una FSM de la sala que no es un enemigo (la jaula del Coliseo que lo creó guarda
    /// su enemigo en una variable): su identificador sale de esa FSM y esa variable. Por su sitio no basta: en Oro hay
    /// jaulas de oleadas distintas en el mismo punto, sus enemigos tenían la misma huella y cada PC le daba la de
    /// repuesto a uno distinto (el enemigo de una oleada era, en el otro PC, el de otra: no salía nunca).
    /// </summary>
    private uint? CreatorId(GameObject clone) {
        if (_creatorIds == null) {
            _creatorIds = new Dictionary<GameObject, uint>();
            foreach (var fsm in UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include,
                         FindObjectsSortMode.None)) {
                if (fsm.gameObject.scene.buildIndex < 0 || IsEnemyObject(fsm.transform)) {
                    continue;
                }

                uint path = 0;
                foreach (var variable in fsm.FsmVariables.GameObjectVariables) {
                    var value = variable.Value;
                    if (value == null || value.transform.parent != null || value.GetComponent<HealthManager>() == null) {
                        continue;
                    }

                    if (path == 0) {
                        path = ScenePaths.StableHash(fsm.transform) ^ ScenePaths.Fnv(fsm.FsmName);
                    }

                    var id = (path ^ ScenePaths.Fnv(variable.Name) * 16777619u) & ~SpawnedIdFlag;
                    // Si lo apuntan varias, la menor: igual en todos los PCs, sea cual sea el orden en que se recorren
                    if (!_creatorIds.TryGetValue(value, out var known) || id < known) {
                        _creatorIds[value] = id;
                    }
                }
            }
        }

        return _creatorIds.TryGetValue(clone, out var found) ? found : null;
    }

    /// <summary>Número compartido del enemigo (igual en todos los PCs), o 0 si no es uno de los compartidos.</summary>
    /// <summary>
    /// Si el enemigo ya está muriendo (aquí o en el PC que lo mueve), aunque su vida no llegue a 0: el Falso Caballero
    /// muere por la cabeza y su cuerpo vuelve a tener vida en cada fase.
    /// </summary>
    internal static bool IsDying(HealthManager health) =>
        health != null && _active != null && _active._byHealth.TryGetValue(health, out var enemy) &&
        (enemy.DeathState || enemy.Puppet && enemy.DeadThere);

    /// <summary>
    /// Si este PC mueve el enemigo vivo de la sala con ese nombre (true), lo mueve otro (false) o no está (null). Para los
    /// objetos que van con un enemigo sin ser parte de él (la guadaña de Galien, ver <see cref="FsmStateSync"/>).
    /// </summary>
    internal static bool? MovesHere(string rootName) {
        var sync = _active;
        if (sync == null) {
            return null;
        }

        foreach (var enemy in sync._enemies) {
            if (enemy.Root != null && enemy.Health != null && !enemy.Health.isDead && enemy.Root.name == rootName) {
                // Apagado (antes del combate) aún no lo mueve nadie de verdad
                return enemy.Root.activeInHierarchy ? !enemy.Puppet : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Añade al resumen de desincronía (<see cref="World.DesyncCheck"/>) los enemigos vivos de la sala por su número estable.
    /// Solo cuentan los de la sala (no los creados en la partida) y los que no están muriendo: un muerto y uno que no está
    /// dan lo mismo, así que la diferencia es siempre «vivo aquí y no allí».
    /// </summary>
    public void CollectDigest(List<DigestEntry> into) {
        foreach (var enemy in _enemies) {
            // Sin mirar si está "muriendo" (Dying): es una marca de paso que cada PC pone a su ritmo. La cabeza del Falso
            // Caballero llega a cero en cada golpe del aturdimiento; el dueño se quita la marca a los 0,5 s y la marioneta
            // la recibe con los efectos y la conserva hasta el siguiente, y su cuerpo nunca muere en su vida. Con ella,
            // cada combate con él daba avisos falsos. Solo cuentan las muertes, que sí se avisan entre PCs
            if (enemy.Spawned || enemy.Created || enemy.Root == null || enemy.Health == null || enemy.Health.isDead ||
                enemy.ReportedDead || enemy.DiedAt >= 0f) {
                continue;
            }

            into.Add(new DigestEntry("en:" + enemy.Id.ToString("x8"), 1));
        }
    }

    internal static uint SyncIdOf(HealthManager health) =>
        health != null && _active != null && _active._byHealth.TryGetValue(health, out var enemy) ? enemy.Id : 0u;

    /// <summary>Huella de un objeto por su sala, su nombre y su posición (redondeada a una décima).</summary>
    internal static uint PlacedId(Transform transform) {
        var hash = 2166136261u;
        foreach (var c in transform.gameObject.scene.name) {
            hash = (hash ^ c) * 16777619u;
        }

        foreach (var c in transform.name) {
            hash = (hash ^ c) * 16777619u;
        }

        var position = transform.position;
        hash = (hash ^ (uint) Mathf.RoundToInt(position.x * 10f)) * 16777619u;
        hash = (hash ^ (uint) Mathf.RoundToInt(position.y * 10f)) * 16777619u;
        return hash & ~SpawnedIdFlag;
    }

    /// <summary>
    /// El daño al tocarlo que manda la lógica del dueño, ajustado al amuleto del caballero de este PC si es un enemigo que
    /// un amuleto vuelve amistoso (ver <see cref="CharmFriendship"/>).
    /// </summary>
    private static int FriendlyDamage(Enemy enemy, int received) {
        if (enemy.CharmFriend == CharmFriendship.None) {
            return received;
        }

        if (enemy.Health != null && enemy.Health.hp > enemy.MaxHp) {
            enemy.MaxHp = enemy.Health.hp;
        }

        if (received > enemy.BaseDamage) {
            enemy.BaseDamage = received;
        }

        return CharmFriendship.LocalDamage(enemy.CharmFriend, received, enemy.BaseDamage, enemy.Health, enemy.MaxHp);
    }

    private Enemy AddEnemy(HealthManager health, uint id) {
        var enemy = new Enemy {
            Id = id,
            Health = health,
            Root = health.gameObject,
            Transform = health.transform,
            Animator = health.GetComponent<tk2dSpriteAnimator>(),
            Body = health.GetComponent<Rigidbody2D>(),
            Renderer = health.GetComponent<Renderer>(),
            Collider = health.GetComponent<Collider2D>(),
            Damage = health.GetComponent<DamageHero>(),
            NonBouncer = health.GetComponent<NonBouncer>(),
            LastHp = health.hp,
            AttachedTo = AttachedTo(health),
            StaysDead = health.GetComponent<PersistentBoolItem>() != null,
            Arena = BattleSceneField?.GetValue(health) as GameObject
        };
        enemy.ScannedAt = Time.unscaledTime;
        enemy.CharmFriend = CharmFriendship.KindOf(health.gameObject);
        enemy.BaseDamage = enemy.Damage != null ? enemy.Damage.damageDealt : 0;
        enemy.MaxHp = health.hp;
        _enemies.Add(enemy);
        _byId[id] = enemy;
        _byHealth[health] = enemy;
        WatchDisable(enemy);
        RegisterFsms(enemy);
        if (_pendingHealth.TryGetValue(id, out var pending)) {
            ApplyHealth(enemy, pending.Kind, pending.Hp);
        }

        if (_pendingControl.TryGetValue(id, out var pendingControl)) {
            _pendingControl.Remove(id);
            ApplyControl(enemy, pendingControl.Controller, pendingControl.Epoch, false);
        }

        return enemy;
    }

    /// <summary>
    /// Un enemigo se acaba de encender: si es el bicho que suelta un tarro del Coleccionista al romperse (lo hace el código
    /// del tarro, no una FSM), está justo donde el tarro y es del tipo que lleva. Solo lo crea el tarro original: este PC
    /// lo sigue como algo creado en combate y los demás crean una copia que lo sigue (sus copias del tarro van vacías y
    /// se rompen sin soltar nada). Así hay siempre el mismo bicho en todos, aunque el jefe cambie de PC a mitad.
    /// </summary>
    private void NoteEnabled(HealthManager health) {
        if (_session == null || _scene.Length == 0 || _byHealth.ContainsKey(health) || _spawningCopy) {
            return;
        }

        var position = health.transform.position;
        foreach (var enemy in _enemies) {
            if (!enemy.Spawned || enemy.Puppet || enemy.Root == null || !enemy.Root.activeInHierarchy ||
                (enemy.Transform.position - position).sqrMagnitude > JarReach * JarReach) {
                continue;
            }

            var jar = enemy.Root.GetComponent<SpawnJarControl>();
            var prefab = jar != null ? JarEnemyField?.GetValue(jar) as GameObject : null;
            if (prefab == null || !health.name.StartsWith(prefab.name, StringComparison.Ordinal)) {
                continue;
            }

            var id = NextSpawnedId();
            Track(health.gameObject, id, pooled: true, puppet: false, _session.LocalId);
            if (_session.CanSend && OthersInScene()) {
                var writer = _session.Begin(EnemyJar);
                writer.WriteUShort(_sceneHash);
                writer.WriteUInt(id);
                writer.WriteString(prefab.name);
                writer.WriteInt(health.hp);
                writer.WriteFloat(position.x);
                writer.WriteFloat(position.y);
                _session.End();
            }

            return;
        }
    }

    /// <summary>Otro PC soltó el bicho de un tarro original: aquí se crea una copia que lo sigue.</summary>
    private void OnJar(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var prefabName = reader.ReadName(128);
        var hp = reader.ReadInt();
        var position = new Vector3(reader.ReadFloat(), reader.ReadFloat(), 0f);
        if (sceneHash != _sceneHash || (id & SpawnedIdFlag) == 0 || _byId.ContainsKey(id)) {
            return;
        }

        var prefab = FindPrefab(prefabName);
        if (prefab == null) {
            return;
        }

        GameObject copy;
        _spawningCopy = true;
        try {
            copy = prefab.Spawn(position, Quaternion.identity);
        } finally {
            _spawningCopy = false;
        }

        if (copy == null) {
            return;
        }

        var health = copy.GetComponent<HealthManager>();
        if (health != null) {
            health.hp = hp;
        }

        Track(copy, id, pooled: true, puppet: true, from.Id);
    }

    /// <summary>El prefab con ese nombre que tiene apuntado la lógica de algún enemigo (el jefe que llena los tarros).</summary>
    private GameObject FindPrefab(string name) {
        foreach (var enemy in _enemies) {
            if (enemy.Fsms == null) {
                continue;
            }

            foreach (var fsm in enemy.Fsms) {
                if (fsm == null) {
                    continue;
                }

                foreach (var variable in fsm.FsmVariables.GameObjectVariables) {
                    if (variable.Value != null && variable.Value.name == name) {
                        return variable.Value;
                    }
                }
            }
        }

        return null;
    }

    // =====================================================================================================
    // Enemigos de jaula (las crías de la Colmena)
    // =====================================================================================================

    /// <summary>
    /// Si es un enemigo de jaula (su FSM tiene la variable "Cage" y un estado que sale con "SPAWN"), se apunta y no se
    /// sigue como enemigo de la sala. Al morir no muere: vuelve a su jaula con la vida repuesta, y el que los suelta (el
    /// Zombie Hive) saca uno cualquiera. Como enemigos de la sala, cada PC tenía vivos unos distintos.
    /// </summary>
    private bool TryCage(HealthManager health) {
        if (_caged.ContainsKey(health)) {
            return true;
        }

        foreach (var fsm in health.GetComponents<PlayMakerFSM>()) {
            // Cuelga de su jaula (la variable, si ya apunta a algo, es ella): Flukemarm también tiene "Cage" (la jaula de
            // la que saca sus moscas) y el aviso SPAWN, pero está en la raíz de su sala; tomada por enemigo de jaula, no
            // se sincronizaba y cada PC tenía la suya
            var cage = fsm.FsmVariables.FindFsmGameObject(CageVariable);
            if (cage == null || health.transform.parent == null ||
                cage.Value != null && cage.Value.transform != health.transform.parent) {
                continue;
            }

            string rest = null;
            foreach (var state in fsm.FsmStates) {
                foreach (var transition in state.Transitions) {
                    if (transition.EventName == CageReleaseEvent) {
                        rest = state.Name;
                    }
                }
            }

            if (rest == null) {
                continue;
            }

            var caged = new CagedEnemy {
                Health = health, Fsm = fsm, Cage = health.transform.parent, RestState = rest,
                Path = ScenePaths.StableHash(health.transform), FullHp = health.hp
            };
            _caged[health] = caged;
            if (!_cagedByPath.ContainsKey(caged.Path)) {
                _cagedByPath[caged.Path] = caged;
            }

            return true;
        }

        return false;
    }

    /// <summary>El enemigo de jaula que este aviso saca de ella, si lo manda un enemigo real de este PC (si no, null).</summary>
    private CagedEnemy ReleaseTarget(HutongGames.PlayMaker.Actions.SendEventByName send) {
        if (_session == null || _caged.Count == 0 || _replaying || _playingFx || _spawningCopy ||
            send.sendEvent?.Value != CageReleaseEvent || !_enemyFsms.TryGetValue(send.Fsm, out var sender) ||
            sender.Enemy.Puppet) {
            return null;
        }

        var target = send.eventTarget;
        if (target == null || target.target != HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject &&
            target.target != HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObjectFSM) {
            return null;
        }

        var receiver = send.Fsm.GetOwnerDefaultTarget(target.gameObject);
        var health = receiver != null ? receiver.GetComponent<HealthManager>() : null;
        return health != null && _caged.TryGetValue(health, out var caged) && !_byHealth.ContainsKey(health) ? caged : null;
    }

    /// <summary>
    /// Un enemigo real de este PC sacó uno de su jaula: este PC lo mueve hasta que vuelve a ella (muere) y los demás sacan
    /// el mismo de la suya como copia que lo sigue.
    /// </summary>
    private void OnReleased(CagedEnemy caged) {
        if (caged.Health == null || _byHealth.ContainsKey(caged.Health)) {
            return;
        }

        var id = NextSpawnedId();
        var enemy = Track(caged.Health.gameObject, id, pooled: false, puppet: false, _session.LocalId);
        enemy.Caged = caged;
        if (TestMode) {
            Log.Info($"[TEST] sale de su jaula {caged.Health.name} id={id:x8}");
        }

        if (!_session.CanSend || !OthersInScene()) {
            return;
        }

        var writer = _session.Begin(EnemyRelease);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(id);
        writer.WriteUInt(caged.Path);
        writer.WriteInt(caged.Health.hp);
        _session.End();
    }

    /// <summary>Otro PC sacó un enemigo de su jaula: aquí sale el mismo, como copia parada que sigue al original.</summary>
    private void OnRelease(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var path = reader.ReadUInt();
        var hp = reader.ReadInt();
        if (sceneHash != _sceneHash || (id & SpawnedIdFlag) == 0 || _byId.ContainsKey(id) ||
            !_cagedByPath.TryGetValue(path, out var caged) || caged.Health == null) {
            return;
        }

        if (_byHealth.TryGetValue(caged.Health, out var previous)) {
            // Lo movía este PC (los dos lo sacaron a la vez): se queda el de aquí
            if (!previous.Puppet || !previous.Spawned) {
                return;
            }

            // Una copia anterior cuya vuelta a la jaula aún no había llegado
            RemoveSpawned(previous);
        }

        // Sale como en el PC de origen (deja la jaula y su lógica pasa a perseguir) y enseguida se para como marioneta
        _spawningCopy = true;
        try {
            if (caged.Fsm != null) {
                caged.Fsm.SendEvent(CageReleaseEvent);
            }
        } finally {
            _spawningCopy = false;
        }

        caged.Health.transform.SetParent(null, true);
        caged.Health.hp = hp;
        Track(caged.Health.gameObject, id, pooled: false, puppet: true, from.Id).Caged = caged;
    }

    /// <summary>Un enemigo de jaula que mueve este PC volvió a ella (murió y su lógica lo devolvió).</summary>
    private static bool BackInCage(Enemy enemy) {
        var caged = enemy.Caged;
        if (caged == null || enemy.Puppet || enemy.Root == null) {
            return false;
        }

        var resting = caged.Fsm != null && caged.Fsm.ActiveStateName == caged.RestState;
        var inCage = caged.Cage != null ? enemy.Transform.parent == caged.Cage && resting : resting;
        if (!inCage) {
            enemy.LeftCage = true;
            return false;
        }

        return enemy.LeftCage;
    }

    /// <summary>La copia de un enemigo de jaula vuelve a ella en reposo (su original ya volvió o ya no hay quien lo mueva).</summary>
    private static void ReturnToCage(CagedEnemy caged) {
        if (caged.Health == null) {
            return;
        }

        var transform = caged.Health.transform;
        if (caged.Cage != null && transform.parent != caged.Cage) {
            transform.SetParent(caged.Cage, true);
            transform.localPosition = new Vector3(0f, 0f, transform.localPosition.z);
        }

        caged.Health.SetIsDead(false);
        // Vuelve con la vida de la jaula: si después este PC la soltaba como original, enviaba a todos su vida vieja
        if (caged.FullHp > 0) {
            caged.Health.hp = caged.FullHp;
        }

        if (caged.Health.GetComponent<Rigidbody2D>() is { } body) {
            body.velocity = Vector2.zero;
        }

        if (caged.Fsm != null && caged.Fsm.ActiveStateName != caged.RestState) {
            caged.Fsm.SetState(caged.RestState);
        }
    }

    /// <summary>Distancia del tarro a la que aparece su bicho.</summary>
    private const float JarReach = 4f;

    /// <summary>
    /// Enemigo creado durante la partida por un objeto de la sala que no es enemigo (cada jaula del Coliseo crea el suyo
    /// cuando se activa su oleada, después de repasar la sala). Cada PC lo crea igual, así que se sigue como uno de la
    /// sala; su identificador sale de quién lo creó (su sitio en la sala, la FSM, el estado y la acción), que es el mismo
    /// en todos los PCs aunque el orden de los objetos de la sala no lo sea. No se apunta como muerto para siempre.
    /// </summary>
    private void OnSceneCreated(HutongGames.PlayMaker.FsmStateAction action, GameObject created) {
        if (_session == null || _scene.Length == 0 || created == null || _spawningCopy || _enemyFsms.ContainsKey(action.Fsm)) {
            return;
        }

        var health = created.GetComponent<HealthManager>();
        var owner = action.Fsm.GameObject;
        if (health == null || _byHealth.ContainsKey(health) || owner == null || owner.scene.buildIndex < 0 ||
            IsEnemyObject(owner.transform)) {
            return;
        }

        var stateIndex = Array.IndexOf(action.Fsm.States, action.State);
        var actionIndex = action.State != null ? Array.IndexOf(action.State.Actions, action) : -1;
        var id = ScenePaths.StableHash(owner.transform);
        id = (id ^ ScenePaths.Fnv(action.Fsm.Name)) * 16777619u;
        id = (id ^ (uint) (stateIndex << 8 | actionIndex & 0xFF)) * 16777619u;
        id &= ~SpawnedIdFlag;
        if (_byId.ContainsKey(id)) {
            return;
        }

        AddEnemy(health, id).Created = true;
    }

    /// <summary>Apunta las FSM del enemigo: de quién son y qué estados suenan (solo al entrar o al crearse).</summary>
    private void RegisterFsms(Enemy enemy) {
        CollectParts(enemy);
        enemy.Fsms = enemy.Root.GetComponentsInChildren<PlayMakerFSM>(true);
        for (var i = 0; i < enemy.Fsms.Length && i < byte.MaxValue; i++) {
            RegisterFsm(enemy, i);
        }
    }

    /// <summary>
    /// Una lógica hecha de una plantilla se rehace al encenderse su objeto por primera vez: la que se apuntó al cargar la
    /// sala, con el jefe aún apagado, ya no es la que cambia de estado. Sin volver a apuntarla no se veía nada de lo que
    /// hacía: Grimm constaba dormido todo el combate (se pasaba de PC a mitad de sus ataques) y los demás no recibían sus
    /// murciélagos, sus pinchos ni sus efectos.
    /// </summary>
    private void ReplaceFsm(PlayMakerFSM component, HutongGames.PlayMaker.Fsm old) {
        if (old == null || component.Fsm == old || !_enemyFsms.TryGetValue(old, out var owner)) {
            return;
        }

        _enemyFsms.Remove(old);
        _soundFsms.Remove(old);
        var enemy = owner.Enemy;
        if (enemy.Fsms == null || owner.Index >= enemy.Fsms.Length || enemy.Fsms[owner.Index] != component) {
            return;
        }

        // Lo que quedó suelto al morir el enemigo (Hornet herida, que espera a que le hablen para irse y abrir las rejas)
        // ya no es suyo: funciona solo en cada PC
        if (enemy.Root == null) {
            return;
        }

        // Parada (marioneta): la nueva trae el valor de la plantilla y al retomarla volvería a empezar desde el principio
        var paused = enemy.PausedFsms.FindIndex(entry => entry.Fsm == component);
        if (paused >= 0) {
            enemy.PausedFsms[paused] = (component, component.Fsm.RestartOnEnable);
            component.Fsm.RestartOnEnable = false;
        }

        RegisterFsm(enemy, owner.Index);
        Log.Info($"{enemy.Root.name}: {component.gameObject.name}/{component.FsmName} se rehace al encenderse; se vuelve a apuntar");
    }

    private void RegisterFsm(Enemy enemy, int i) {
        _enemyFsms[enemy.Fsms[i].Fsm] = (enemy, (byte) i);

        // Las FSM de daño solo avisan de un golpe al objeto tocado (no se ve nada): sus avisos se enviaban en cada
        // contacto (los barriles del Falso Caballero, cientos por minuto) y la marioneta no hacía nada con ellos
        if (DamageFsms.Contains(enemy.Fsms[i].FsmName)) {
            return;
        }

        var states = enemy.Fsms[i].FsmStates;
        bool[] soundStates = null;
        // De un cadáver que decide, los demás necesitan todos sus estados, también los que no suenan
        if (IsDecidingCorpse(enemy.Fsms[i])) {
            enemy.DecidingCorpse = enemy.Fsms[i];
            soundStates = new bool[states.Length];
            Array.Fill(soundStates, true);
        }

        HutongGames.PlayMaker.FsmStateAction[][] continuous = null;
        for (var s = 0; s < states.Length; s++) {
            foreach (var action in states[s].Actions) {
                if (IsEffectAction(action)) {
                    soundStates ??= new bool[states.Length];
                    soundStates[s] = true;
                    break;
                }
            }

            if (soundStates != null && soundStates[s] && ContinuousActions(states[s]) is { } running) {
                continuous ??= new HutongGames.PlayMaker.FsmStateAction[states.Length][];
                continuous[s] = running;
            }
        }

        if (soundStates != null) {
            _soundFsms[enemy.Fsms[i].Fsm] = new SoundFsm {
                Enemy = enemy, Index = (byte) i, SoundStates = soundStates, Continuous = continuous
            };
        }
    }

    /// <summary>FSM que solo pasan un golpe al objeto que tocan: sin efectos que copiar en la marioneta.</summary>
    private static readonly HashSet<string> DamageFsms = new() { "damages_enemy", "damages_hero" };

    /// <summary>Efectos que siguen cada frame mientras dura el estado (su <c>OnUpdate</c> solo hace lo que se ve).</summary>
    private static readonly HashSet<string> ContinuousEffectActions = new() {
        "SetParticleEmission", "SetParticleEmissionRate", "SetParticleEmissionSpeed", "ActivateGameObject",
        // Salpicaduras continuas: no hacen nada al entrar, todo en OnUpdate (la muerte del Falso Caballero y del
        // Campeón Fallido)
        "SpawnBloodTime", "SpawnRandomObjectsOverTime",
        // Lo que va dejando mientras dura el estado: la estela de fuego de las embestidas del Rey Pesadilla (quemaba solo en
        // el PC que lo movía, y en los demás ni se veía) y las salpicaduras del vapor de otros jefes
        "SpawnObjectFromGlobalPoolOverTime", "SpawnObjectFromGlobalPoolOverTimeV2", "FlingObjectsFromGlobalPoolTime",
        "PlayParticleEmitterInState", "AudioPlayInState",
        // El volumen de un sonido que sube o baja poco a poco: al entrar solo lo pone en su valor de partida. Sin seguirlo,
        // el zumbido de Hu no se oía en quien no lo movía, y los que bajan no se callaban
        "FadeAudio"
    };

    /// <summary>
    /// Efectos que duran lo que dura el estado y se paran al salir de él: el polvo de las embestidas de Sly, Oro y Mato (en
    /// la marioneta no salía) y los pasos o ruedas en bucle (empezaban y no se paraban). También los sonidos que suben o bajan
    /// poco a poco: si el estado acaba antes, quedan en su volumen final.
    /// </summary>
    private static bool LastsWithState(HutongGames.PlayMaker.FsmStateAction action) =>
        action is HutongGames.PlayMaker.Actions.PlayParticleEmitterInState or HutongGames.PlayMaker.Actions.AudioPlayInState or
            HutongGames.PlayMaker.Actions.FadeAudio;

    /// <summary>Lo que crea objetos cada poco mientras dura el estado, todo en <c>OnUpdate</c>.</summary>
    private static bool SpawnsOverTime(HutongGames.PlayMaker.FsmStateAction action) =>
        action is HutongGames.PlayMaker.Actions.SpawnRandomObjectsOverTime or
            HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTime or
            HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTimeV2 or
            HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolTime;

    /// <summary>
    /// Cuentas con los números de su FSM que un efecto continuo puede usar (el ritmo del humo sube cada frame). En la
    /// marioneta su lógica está parada, así que tocar sus números no decide nada; al llegar el siguiente estado se
    /// ponen otra vez los del PC que la mueve.
    /// </summary>
    private static readonly HashSet<string> ContinuousVariableActions = new() {
        "FloatAdd", "FloatSubtract", "FloatMultiply", "FloatDivide", "FloatClamp", "FloatOperator", "IntAdd",
        "IntOperator", "IntClamp", "SetFloatValue", "SetIntValue",
        // Con tiempo: empieza al entrar (el humo baja a 0 en medio segundo antes de acabar). Su aviso al acabar no se manda
        // en la marioneta (movería su lógica parada): ver WithoutFinishEvent
        "EaseFloat"
    };

    private static readonly Dictionary<Type, System.Reflection.FieldInfo> EveryFrameFields = new();

    /// <summary>Si la acción sigue cada frame (su campo <c>everyFrame</c>, o las que solo trabajan en OnUpdate).</summary>
    private static bool RunsEveryFrame(HutongGames.PlayMaker.FsmStateAction action) {
        var type = action.GetType();
        if (type.Name == "SpawnBloodTime" || SpawnsOverTime(action) || LastsWithState(action)) {
            return true;
        }

        // Con aviso al acabar también: en la marioneta se hace sin él (ver WithoutFinishEvent)
        if (action is HutongGames.PlayMaker.Actions.EaseFsmAction) {
            return true;
        }

        if (!EveryFrameFields.TryGetValue(type, out var field)) {
            field = type.GetField("everyFrame");
            EveryFrameFields[type] = field != null && field.FieldType == typeof(bool) ? field : null;
            field = EveryFrameFields[type];
        }

        return field != null && (bool) field.GetValue(action);
    }

    /// <summary>
    /// Lo que la marioneta repite cada frame en este estado: sus efectos continuos y las cuentas que hacen cada frame (si
    /// hay alguno). Antes solo se hacía al entrar: el humo del vapor del Falso Caballero al morir salía con el ritmo del
    /// principio (más flojo) y la salpicadura continua no salía. Se calcula al apuntar el enemigo.
    /// </summary>
    private static HutongGames.PlayMaker.FsmStateAction[] ContinuousActions(HutongGames.PlayMaker.FsmState state) {
        List<HutongGames.PlayMaker.FsmStateAction> found = null;
        var effects = false;
        foreach (var action in state.Actions) {
            var name = action.GetType().Name;
            var effect = ContinuousEffectActions.Contains(name);
            if (!action.Enabled || !effect && !ContinuousVariableActions.Contains(name) || !RunsEveryFrame(action)) {
                continue;
            }

            effects |= effect;
            (found ??= new List<HutongGames.PlayMaker.FsmStateAction>()).Add(action);
        }

        return effects ? found.ToArray() : null;
    }

    /// <summary>
    /// Los efectos continuos de un estado, con las acciones que usa ahora: el juego las puede volver a crear después de
    /// apuntar el enemigo, y las apuntadas ya no eran las que se encendían (el sonido de arrastrarse de Grimm lo encendía
    /// la nueva y se mandaba parar a la vieja: seguía sonando el resto del combate).
    /// </summary>
    private static HutongGames.PlayMaker.FsmStateAction[] CurrentContinuous(SoundFsm sound,
        HutongGames.PlayMaker.FsmState state, int index) {
        if (sound.Continuous == null || index >= sound.Continuous.Length || sound.Continuous[index] is not { } actions) {
            return null;
        }

        if (Array.IndexOf(state.Actions, actions[0]) < 0) {
            actions = ContinuousActions(state);
            sound.Continuous[index] = actions;
        }

        return actions;
    }

    /// <summary>Acciones visuales que la marioneta también hace (además del sonido): no deciden nada de su lógica.</summary>
    private static readonly HashSet<string> EffectActions = new() {
        "ActivateGameObject", "PlayParticleEmitter", "StopParticleEmitter", "SetParticleEmission", "SetParticleEmissionRate",
        "SetParticleEmissionSpeed", "SpawnRandomObjects", "FlingObjectsFromGlobalPool", "FlingObjectsFromGlobalPoolVel",
        "SendEventByName", "CreateObject",
        // Los escombros que caen del techo al empezar el combate del Falso Caballero: piedras de su propio pool, que su
        // lógica enciende y lanza (solo se ven)
        "ActivateAllChildren", "SpawnFromPool",
        // Las salpicaduras al romperse (los barriles que caen en ese combate)
        "SpawnBlood",
        // Salpicaduras continuas (solo en OnUpdate: van con los efectos continuos del estado)
        "SpawnBloodTime", "SpawnRandomObjectsOverTime", "SpawnObjectFromGlobalPoolOverTime",
        "SpawnObjectFromGlobalPoolOverTimeV2", "FlingObjectsFromGlobalPoolTime", "PlayParticleEmitterInState",
        // Los destellos de la muerte de los dos Grimm y del ataque del Lord Mantis traidor
        "SpawnRandomObjectsV2",
        // Dónde se ve un efecto que su lógica coloca (ver ShouldRunEffect)
        "SetPosition",
        // El final que viene después (ver ShouldRunEffect)
        "SetStaticVariable",
        // Los avisos por registro que solo dan efectos de su ataque (ver ShouldRunEffect)
        "SendEventToRegister",
        // Lo que mueve de la sala con una animación (ver ShouldRunEffect)
        "iTweenMoveTo", "iTweenMoveBy",
        // La caja de colisión poligonal de un proyectil que cambia de forma al clavarse (el cristal del Cazador de Cristal)
        "SetPolygonCollider"
    };

    /// <summary>
    /// Avisos por registro (<c>SendEventToRegister</c>) que la marioneta también da: las burbujas del ataque de Focus del
    /// Recipiente Puro (cada una es un objeto de la sala que espera BLAST). No salían en los demás PCs. También los pinchos
    /// de Grimm (ver <see cref="IsGrimmSpike"/>). Los demás (abrir jaulas, matar a todos los enemigos, el ascensor...) no: son
    /// de la lógica del PC que lo mueve.
    /// </summary>
    private static readonly HashSet<string> EffectRegisterEvents = new() {
        "BLAST", GrimmSpikeAttackEvent, IntroCameraOffEvent
    };

    /// <summary>
    /// El Falso Caballero y el Campeón Fallido sueltan la cámara, fija en el centro durante su entrada. Sin él, en los demás
    /// PC se quedaba ahí toda la pelea y no se veían los bordes de la arena (reporte de Discord del 26/12).
    /// </summary>
    private const string IntroCameraOffEvent = "INTRO OFF";

    /// <summary>Estados a los que solo se llega después de la entrada (ver <see cref="ReleaseIntroCamera"/>).</summary>
    private static readonly HashSet<string> AfterIntroStates = new() {
        "Move Choice", "Voice?", "JA Check Hero Pos", "JA Jump", "JA Slam", "S Jump", "Walls Check", "Walls Check 2"
    };

    /// <summary>
    /// El aviso que suelta la cámara no siempre llega: el Falso Caballero lo manda a toda la sala (y esos avisos no viajan) y
    /// quien entra con la pelea empezada se lo perdió. Se suelta, una vez, cuando el jefe ya hace algo que solo hace después
    /// de su entrada.
    /// </summary>
    private static void ReleaseIntroCamera(Enemy enemy, PlayMakerFSM fsm, string state) {
        if (enemy.IntroCameraOff || fsm.FsmName != "FalseyControl" || !AfterIntroStates.Contains(state)) {
            return;
        }

        enemy.IntroCameraOff = true;
        PlayMakerFSM.BroadcastEvent(IntroCameraOffEvent);
    }

    /// <summary>
    /// Lo que la Radiancia Absoluta deja dicho al morir: tras el tiempo del Panteón sale la cinemática del final. Solo lo
    /// ponía el PC que la movía; los demás veían el tiempo y volvían al Atrio mientras ese veía el final.
    /// </summary>
    private const string CinematicEndingVariable = "ggCinematicEnding";

    /// <summary>
    /// Acciones de un estado que la marioneta hace cuando el enemigo real entra en él: sonido y música, y lo que se ve
    /// de la arena (objetos que se activan, partículas, ráfagas, efectos, avisos a otros objetos).
    /// </summary>
    private static bool IsEffectAction(HutongGames.PlayMaker.FsmStateAction action) {
        var name = action.GetType().Name;
        return name.IndexOf("Audio", StringComparison.Ordinal) >= 0 || name.IndexOf("Sound", StringComparison.Ordinal) >= 0 ||
               name.IndexOf("Music", StringComparison.Ordinal) >= 0 || EffectActions.Contains(name) || IsAreaTitleAction(action) ||
               IsHeroRespawnAction(action) || IsWatchedFlag(action);
    }

    /// <summary>
    /// Lo que un objeto de la sala mira de la lógica del enemigo para decidir su efecto: el polvo del suelo solo sale al pasar
    /// el Rey Vengamosca si va en picado (`Swooping`). En la marioneta esa marca no cambiaba nunca y el polvo solo se veía en
    /// el PC que lo movía.
    /// </summary>
    private static bool IsWatchedFlag(HutongGames.PlayMaker.FsmStateAction action) =>
        action is HutongGames.PlayMaker.Actions.SetBoolValue { boolVariable.Name: "Swooping" };

    /// <summary>
    /// La reaparición tras los pinchos que la lógica del jefe pone al caballero (ver ShouldRunEffect). Solo esa llamada:
    /// las demás <c>CallMethodProper</c> son de su lógica. Antes no contaba como efecto y la marioneta no la hacía: en la
    /// Radiancia Absoluta, los que no la movían seguían reapareciendo en el suelo de la arena, ya dentro del abismo.
    /// </summary>
    private static bool IsHeroRespawnAction(HutongGames.PlayMaker.FsmStateAction action) =>
        action is HutongGames.PlayMaker.Actions.CallMethodProper { methodName.Value: "SetHazardRespawn" };

    private static bool MovesSceneObject(Enemy enemy, GameObject moved) {
        var hero = Knight.Instance;
        return moved != null && enemy.Root != null && moved != enemy.Root && !moved.transform.IsChildOf(enemy.Root.transform) &&
               (hero == null || !moved.transform.IsChildOf(hero.transform)) &&
               moved.GetComponentInChildren<HealthManager>() == null && !IsEnemyObject(moved.transform);
    }

    private static bool IsPartOf(Enemy enemy, Transform transform) {
        if (enemy.Parts == null) {
            return false;
        }

        foreach (var part in enemy.Parts) {
            if (part.Transform == transform) {
                return true;
            }
        }

        return false;
    }

    private const string AreaTitleVariable = "Area Title";

    /// <summary>
    /// El nombre del jefe al despertar: su lógica busca el título de zona, lo enciende y le dice qué nombre poner. En la
    /// marioneta se hace todo (antes solo se encendía, vacío, y en ese PC no salía el nombre).
    /// </summary>
    private static bool IsAreaTitleAction(HutongGames.PlayMaker.FsmStateAction action) {
        return action switch {
            HutongGames.PlayMaker.Actions.SetGameObject set => set.variable?.Name == AreaTitleVariable,
            HutongGames.PlayMaker.Actions.SetFsmBool flag => TargetsAreaTitle(flag.gameObject),
            HutongGames.PlayMaker.Actions.SetFsmString text => TargetsAreaTitle(text.gameObject),
            _ => false
        };
    }

    private static bool TargetsAreaTitle(HutongGames.PlayMaker.FsmOwnerDefault target) =>
        target != null && target.OwnerOption == HutongGames.PlayMaker.OwnerDefaultOption.SpecifyGameObject &&
        target.GameObject?.Name == AreaTitleVariable;

    /// <summary>Si la marioneta crea ese objeto por su cuenta (lo demás llega como copia del PC que la mueve).</summary>
    private static bool RunsAsEffect(GameObject prefab) => prefab != null && !IsGeo(prefab) && !IsGameplay(prefab);

    /// <summary>
    /// Si la marioneta hace esta acción. No: lo que suelta geo; lo que crea con vida o daño (llega como copia); los avisos
    /// a todos, a sí mismo (son su lógica) o al caballero (el rugido lo bloquearía en este PC sin garantía de soltarlo).
    /// </summary>
    private static bool ShouldRunEffect(Enemy enemy, HutongGames.PlayMaker.FsmStateAction action) {
        switch (action) {
            case SetStaticVariable staticVariable:
                return staticVariable.variableName?.Value == CinematicEndingVariable;
            // La caja poligonal del propio proyectil (el cristal clavado del Cazador de Cristal la enciende al crecer y la
            // apaga al romperse)
            case HutongGames.PlayMaker.Actions.SetPolygonCollider polygon:
                return enemy.Spawned && action.Fsm.GetOwnerDefaultTarget(polygon.gameObject) == enemy.Root;
            // Algo de la sala que su lógica mueve con una animación: el abismo que sube en la Radiancia Absoluta (en los demás
            // PCs no subía: ni se veía ni empujaba a subir). Él mismo y sus piezas no (van por su posición), ni el caballero
            // ni otro enemigo
            case HutongGames.PlayMaker.Actions.iTweenMoveTo moveTo:
                return MovesSceneObject(enemy, action.Fsm.GetOwnerDefaultTarget(moveTo.gameObject));
            case HutongGames.PlayMaker.Actions.iTweenMoveBy moveBy:
                return MovesSceneObject(enemy, action.Fsm.GetOwnerDefaultTarget(moveBy.gameObject));
            case HutongGames.PlayMaker.Actions.SendEventToRegister register:
                return register.eventName?.Value != null && EffectRegisterEvents.Contains(register.eventName.Value);
            // Un efecto que su lógica pone en un punto (la carga del orbe del Maestro de Almas, en el punto al azar donde
            // saldrá): el punto llega con las variables del efecto. Sin esto la carga salía donde estuviera y el orbe en otro
            // sitio. Solo lo que solo se ve: ni él mismo ni sus piezas (van por su posición), ni el caballero, ni lo que
            // tiene vida, daño o choque
            case HutongGames.PlayMaker.Actions.SetPosition setPosition:
                var moved = action.Fsm.GetOwnerDefaultTarget(setPosition.gameObject);
                var movedHero = Knight.Instance;
                return moved != null && enemy.Root != null && moved != enemy.Root &&
                       (movedHero == null || !moved.transform.IsChildOf(movedHero.transform)) &&
                       moved.GetComponent<HealthManager>() == null && moved.GetComponent<DamageHero>() == null &&
                       moved.GetComponent<Collider2D>() == null && !IsPartOf(enemy, moved.transform);
            // La reaparición tras los pinchos es para el caballero de cada PC (la Radiancia la sube con la pelea en
            // `Climb Plats1`): sin ella, el compañero que caía al abismo reaparecía en el punto viejo
            case HutongGames.PlayMaker.Actions.CallMethodProper { methodName.Value: "SetHazardRespawn" } respawn:
                var respawnHero = Knight.Instance;
                return respawnHero != null && action.Fsm.GetOwnerDefaultTarget(respawn.gameObject) == respawnHero.gameObject;
            case HutongGames.PlayMaker.Actions.SpawnRandomObjects random:
                return random.gameObject.Value != null && !IsGeo(random.gameObject.Value);
            case HutongGames.PlayMaker.Actions.SpawnRandomObjectsOverTime overTime:
                return overTime.gameObject.Value != null && !IsGeo(overTime.gameObject.Value) &&
                       !IsGameplay(overTime.gameObject.Value);
            case HutongGames.PlayMaker.Actions.SpawnRandomObjectsV2 randomV2:
                return RunsAsEffect(randomV2.gameObject.Value);
            case HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTime trail:
                return RunsAsEffect(trail.gameObject.Value);
            case HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTimeV2 trailV2:
                return RunsAsEffect(trailV2.gameObject.Value);
            case HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolTime flingTime:
                return RunsAsEffect(flingTime.gameObject.Value);
            // Lo lanzado que hace daño llega como copia del original (ver _flinging): si la marioneta lo lanzaba también,
            // cada PC tenía sus propios proyectiles con otras trayectorias al azar, que dañaban aparte
            case HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPool fling:
                return fling.gameObject.Value != null && !IsGeo(fling.gameObject.Value) && !IsGameplay(fling.gameObject.Value);
            case HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolVel flingVel:
                return flingVel.gameObject.Value != null && !IsGeo(flingVel.gameObject.Value) &&
                       !IsGameplay(flingVel.gameObject.Value);
            case HutongGames.PlayMaker.Actions.CreateObject create:
                return create.gameObject.Value != null && !IsGameplay(create.gameObject.Value);
            case HutongGames.PlayMaker.Actions.SendEventByName send:
                var target = send.eventTarget;
                GameObject receiver;
                switch (target.target) {
                    case HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject:
                    case HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObjectFSM:
                        receiver = action.Fsm.GetOwnerDefaultTarget(target.gameObject);
                        break;
                    case HutongGames.PlayMaker.FsmEventTarget.EventTarget.FSMComponent:
                        receiver = target.fsmComponent != null ? target.fsmComponent.gameObject : null;
                        break;
                    // Grimm aturdido o vencido: sus pinchos bajan en todos los PCs
                    case HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll:
                        return send.sendEvent?.Value == GrimmSpikesDownEvent;
                    default:
                        return false;
                }

                // Sacar de su jaula a un enemigo de jaula: lo hace solo el PC que mueve al que lo saca (llega como copia)
                if (receiver != null && _active != null && receiver.GetComponent<HealthManager>() is { } released &&
                    _active._caged.ContainsKey(released)) {
                    return false;
                }

                // Lo que va con el enemigo (el invocador de barriles) solo funciona en el PC que lo mueve; lo que crea
                // llega como copia
                if (IsSatellite(enemy, receiver)) {
                    return false;
                }

                var hero = Knight.Instance;
                return receiver != null && receiver != enemy.Root &&
                       (hero == null || receiver.transform != hero.transform && !receiver.transform.IsChildOf(hero.transform));
            default:
                return true;
        }
    }

    private static bool IsGeo(GameObject prefab) => prefab.name.StartsWith("Geo", StringComparison.Ordinal);

    /// <summary>
    /// La lógica del enemigo suelta una pieza suya (la deja sin padre): el Hollow Knight al morir suelta su cadáver, que
    /// sigue solo en la sala (cae, humea y es donde el caballero absorbe el vacío para el final). En la marioneta su
    /// lógica estaba parada y el cadáver se apagaba con el enemigo: en ese PC no aparecía y nadie podía acabar. Aquí se
    /// suelta igual y sus FSM dejan de ser de la marioneta (funcionan solas, como en el PC que lo movía).
    /// </summary>
    private void DetachPart(Enemy enemy, HutongGames.PlayMaker.Actions.SetParent action) {
        var part = action.Fsm.GetOwnerDefaultTarget(action.gameObject);

        // La variable con la pieza la llena su preparación, que en la marioneta no se hizo; y en el original ya está
        // suelta cuando se envía el efecto, así que no llega como suya. Lo que se suelta al morir es su cadáver: se busca
        // entre sus hijos y se apunta en la variable (la acción siguiente lo enciende)
        var variable = action.gameObject?.GameObject;
        if (part == null && variable != null && !string.IsNullOrEmpty(variable.Name)) {
            foreach (var child in enemy.Transform.GetComponentsInChildren<Transform>(true)) {
                if (child != enemy.Transform && child.name.IndexOf("Corpse", StringComparison.Ordinal) >= 0 &&
                    child.GetComponent<PlayMakerFSM>() != null) {
                    part = child.gameObject;
                    variable.Value = part;
                    break;
                }
            }
        }

        if (part == null || action.parent.Value != null || part == enemy.Root || !part.transform.IsChildOf(enemy.Transform)) {
            if (TestMode) {
                Log.Info($"[TEST] {enemy.Root.name}: no se suelta {(part != null ? part.name : "(nada)")} " +
                         $"padre nuevo={(action.parent.Value != null ? action.parent.Value.name : "-")}");
            }

            return;
        }

        ReleasePart(enemy, part);
    }

    /// <summary>
    /// Suelta una pieza de la marioneta y le devuelve su lógica: sus FSM dejan de ser de la marioneta y funcionan solas en
    /// este PC, como en el que movía al enemigo (el cadáver del Hollow Knight, Hornet herida).
    /// </summary>
    private void ReleasePart(Enemy enemy, GameObject part) {
        part.transform.SetParent(null, true);
        foreach (var fsm in part.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (!enemy.Disabled.Remove(fsm)) {
                continue;
            }

            var paused = enemy.PausedFsms.FindIndex(entry => entry.Fsm == fsm);
            if (paused >= 0) {
                fsm.Fsm.RestartOnEnable = enemy.PausedFsms[paused].Restart;
                enemy.PausedFsms.RemoveAt(paused);
            }

            _enemyFsms.Remove(fsm.Fsm);
            _soundFsms.Remove(fsm.Fsm);
            (enemy.Detached ??= new List<PlayMakerFSM>()).Add(fsm);
            fsm.enabled = true;
        }

        Log.Info($"{enemy.Root.name}: suelta {part.name} como en el PC que lo movía");
    }

    /// <summary>
    /// Aviso a todos que manda el enemigo en el PC que lo mueve. Ya muerto, es lo que sigue en la sala tras vencerlo (Grimm
    /// manda GRIMM DEFEATED para que aparezca el Grimm que se inclina y habla; ver BroadcastFromDead); vivo, lo que cambia
    /// la sala durante el combate (ver BroadcastToRoom). En la marioneta su lógica está parada y ese aviso no salía.
    /// </summary>
    private static bool IsBroadcast(HutongGames.PlayMaker.FsmStateAction action, out string eventName) {
        eventName = null;
        if (action is not HutongGames.PlayMaker.Actions.SendEventByName send ||
            send.eventTarget.target != HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll) {
            return false;
        }

        eventName = send.sendEvent?.Value;
        return !string.IsNullOrEmpty(eventName);
    }

    /// <summary>
    /// Aviso a todos de un enemigo vivo, en la marioneta: solo a los objetos de la sala que lo esperan en su estado de ahora
    /// y que lleva cada PC por su cuenta. El Falso Caballero manda FK RAGE COMPLETE para que el suelo se pueda romper; en
    /// la marioneta su lógica está parada y ese suelo seguía entero en los demás PCs. Los objetos compartidos (rejas,
    /// ascensores...) siguen al PC que los mueve, los enemigos tienen su propia lógica y lo persistente o del caballero no
    /// es de la sala.
    /// </summary>
    private static void BroadcastToRoom(Enemy enemy, string eventName) {
        var hero = Knight.Instance;
        var receivers = new List<PlayMakerFSM>();
        foreach (var fsm in PlayMakerFSM.FsmList) {
            if (fsm == null || !fsm.enabled || !fsm.gameObject.activeInHierarchy || fsm.gameObject.scene.buildIndex < 0 ||
                IsEnemyObject(fsm.transform) || FsmStateSync.IsSharedController(fsm.Fsm) ||
                hero != null && fsm.transform.IsChildOf(hero.transform) || !Handles(fsm.Fsm, eventName)) {
                continue;
            }

            receivers.Add(fsm);
        }

        foreach (var fsm in receivers) {
            Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: {eventName} de {enemy.Root.name}, como en el PC que lo mueve");
            fsm.SendEvent(eventName);
        }
    }

    /// <summary>
    /// El aviso del jefe muerto a las FSM activas de la sala, como el aviso a todos del juego, salvo a las del propio
    /// enemigo (su lógica está parada en la marioneta) y a las del caballero.
    /// </summary>
    private static void BroadcastFromDead(Enemy enemy, string eventName) {
        var hero = Knight.Instance;
        var receivers = new List<PlayMakerFSM>();
        foreach (var fsm in PlayMakerFSM.FsmList) {
            if (fsm == null || !fsm.enabled || !fsm.gameObject.activeInHierarchy ||
                enemy.Transform != null && fsm.transform.IsChildOf(enemy.Transform) ||
                hero != null && fsm.transform.IsChildOf(hero.transform)) {
                continue;
            }

            receivers.Add(fsm);
        }

        Log.Info($"{enemy.Root.name} (muerto en el PC que lo movía) avisa a la sala: {eventName}");
        foreach (var fsm in receivers) {
            fsm.SendEvent(eventName);
        }
    }

    /// <summary>Hasta qué acción llegó un estado al entrar (todas si no se cortó): ver el final de <see cref="OnFsmState"/>.</summary>
    private static ushort RanTo(HutongGames.PlayMaker.Fsm fsm, HutongGames.PlayMaker.FsmState state) =>
        fsm.ActiveState != state || fsm.IsSwitchingState ? (ushort) Math.Max(0, state.ActiveActionIndex) : ushort.MaxValue;

    /// <summary>
    /// Una FSM entró en un estado: si es de un enemigo real de este PC y tiene efectos (sonido, arena), los demás los ven
    /// y oyen. No lo que pasa al prepararse ni al retomarlo (ya lo hizo cada PC, o no toca repetirlo).
    /// </summary>
    private void OnFsmState(HutongGames.PlayMaker.Fsm fsm, HutongGames.PlayMaker.FsmState state, ushort? ranTo = null) {
        // Lo creado en combate no se prepara en cada PC (su copia está parada desde que sale): todo lo suyo cuenta. Los
        // barriles del Falso Caballero se rompen antes de 1,5 s y en el otro PC desaparecían sin romperse
        if (_takingOver || !_soundFsms.TryGetValue(fsm, out var sound) || sound.Enemy.Puppet || !_session.CanSend ||
            !sound.Enemy.Spawned && Time.unscaledTime - sound.Enemy.ScannedAt < PreparationSeconds) {
            return;
        }

        var index = Array.IndexOf(fsm.States, state);
        if (index < 0 || index >= sound.SoundStates.Length) {
            return;
        }

        // Al salir de un estado con efectos continuos también se avisa (aunque el nuevo no tenga efectos): si no, la
        // marioneta los seguiría haciendo
        var continuous = sound.Continuous != null && sound.Continuous[index] != null;
        var stopping = sound.Running && !continuous;
        sound.Running = continuous;
        if (!sound.SoundStates[index] && !stopping || !OthersInScene()) {
            return;
        }

        // Lo creado antes llega antes que los efectos de este estado (que pueden actuar sobre ello), como en el original
        FlushSpawns();
        var writer = _session.Begin(EnemySound);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(sound.Enemy.Id);
        writer.WriteByte(sound.Index);
        writer.WriteUShort((ushort) index);

        // Sus números tal como los usan sus acciones ahora (velocidad y ángulo de una ráfaga, posiciones...): en la
        // marioneta son de cuando se pausó
        var variables = fsm.Variables;
        var floats = variables.FloatVariables;
        var floatCount = Math.Min(floats.Length, MaxEffectVars);
        writer.WriteByte((byte) floatCount);
        for (var i = 0; i < floatCount; i++) {
            writer.WriteFloat(floats[i].Value);
        }

        var ints = variables.IntVariables;
        var intCount = Math.Min(ints.Length, MaxEffectVars);
        writer.WriteByte((byte) intCount);
        for (var i = 0; i < intCount; i++) {
            writer.WriteInt(ints[i].Value);
        }

        var vectors = variables.Vector3Variables;
        var vectorCount = Math.Min(vectors.Length, MaxEffectVectors);
        writer.WriteByte((byte) vectorCount);
        for (var i = 0; i < vectorCount; i++) {
            var vector = vectors[i].Value;
            writer.WriteFloat(vector.x);
            writer.WriteFloat(vector.y);
            writer.WriteFloat(vector.z);
        }

        // Y a qué objetos apuntan (él mismo, el caballero...): una marioneta que se activó ya parada (las de las jaulas
        // del Coliseo) nunca preparó su lógica y los tiene vacíos, y sus sonidos fallarían
        var objects = variables.GameObjectVariables;
        var objectCount = Math.Min(objects.Length, MaxEffectObjects);
        writer.WriteByte((byte) objectCount);
        for (var i = 0; i < objectCount; i++) {
            var reference = Reference(sound.Enemy, objects[i].Value);
            // Nadie más lo tiene: buscarlo allí recorría la sala entera en cada ataque para no encontrar nada
            if (reference.Kind == ObjectKind.Scene && ScenePaths.IsLoose(objects[i].Value.transform)) {
                reference = default;
            }

            // También los de la sala (por su ruta): la marioneta solo los busca si los tiene vacíos, con una tabla de la
            // sala que se hace una vez. Sin ellos, la Radiancia Absoluta (su lógica nunca arrancó en las marionetas) no
            // tenía a quién avisar y sus plataformas solo aparecían y desaparecían en el PC que la movía
            writer.WriteByte((byte) reference.Kind);
            if (reference.Kind is ObjectKind.Own or ObjectKind.Scene) {
                writer.WriteUInt(reference.Path);
            }
        }

        // Si ya murió aquí: sus avisos a todos son entonces para la sala (en la marioneta no se sabe). Solo muerto de
        // verdad (o con su muerte en marcha por ZERO HP): el Hollow Knight pasa por vida negativa entre fases y sus avisos
        // de entonces son de su combate
        var health = sound.Enemy.Health;
        writer.WriteBool(sound.Enemy.ZeroHp || sound.Enemy.DeathState || health != null && health.isDead);

        // Hasta qué acción llegó el estado: una que cambia de estado corta las siguientes. "Roar?" del Defensor del
        // Estiércol mira si ya rugió y, si es así, sale sin hacer nada; la marioneta repetía todos sus efectos y en los
        // demás PCs rugía y salía su nombre cada vez que salía de la tierra.
        // El aviso que lanza una acción de la propia FSM no cambia de estado al momento: queda pendiente
        // (IsSwitchingState) y el cambio se hace al volver. Antes solo se miraba el estado activo y ese corte no se veía:
        // "Dream Return" del Campeón Fallido sale en Godhome por GG BOSS en su primera acción, y la marioneta seguía y
        // creaba el orbe de la vuelta del sueño, que sacaba a los compañeros del Panteón al Atrio (issue #28)
        writer.WriteUShort(ranTo ?? RanTo(fsm, state));
        // Cuándo pasó, en ticks de este PC: la marioneta enciende y apaga sus piezas que dañan a la vez que dibuja su
        // posición de ese momento (ver QueueDamagePart)
        writer.WriteUInt((uint) (Time.unscaledTimeAsDouble * NetConstants.TickRate));
        _session.End();
    }

    private void OnSound(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var fsmIndex = reader.ReadByte();
        var stateIndex = reader.ReadUShort();
        _byId.TryGetValue(id, out var enemy);
        var valid = sceneHash == _sceneHash && enemy != null && enemy.Puppet && enemy.Fsms != null &&
                    fsmIndex < enemy.Fsms.Length && enemy.Fsms[fsmIndex] != null &&
                    stateIndex < enemy.Fsms[fsmIndex].FsmStates.Length;
        var variables = valid ? enemy.Fsms[fsmIndex].FsmVariables : null;
        if (valid) {
            PrepareUnstarted(enemy);
        }

        // Los números con los que lo hizo el original, antes de hacer sus efectos aquí
        var floatCount = reader.ReadByte();
        for (var i = 0; i < floatCount; i++) {
            var value = reader.ReadFloat();
            if (variables != null && i < variables.FloatVariables.Length) {
                variables.FloatVariables[i].Value = value;
            }
        }

        var intCount = reader.ReadByte();
        for (var i = 0; i < intCount; i++) {
            var value = reader.ReadInt();
            if (variables != null && i < variables.IntVariables.Length) {
                variables.IntVariables[i].Value = value;
            }
        }

        var vectorCount = reader.ReadByte();
        for (var i = 0; i < vectorCount; i++) {
            var value = new Vector3(reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());
            if (variables != null && i < variables.Vector3Variables.Length) {
                variables.Vector3Variables[i].Value = value;
            }
        }

        var objectCount = reader.ReadByte();
        for (var i = 0; i < objectCount; i++) {
            var reference = new ObjectRef { Kind = (ObjectKind) reader.ReadByte() };
            if (reference.Kind is ObjectKind.Own or ObjectKind.Scene) {
                reference.Path = reader.ReadUInt();
            }

            if (variables != null && i < variables.GameObjectVariables.Length && reference.Kind != ObjectKind.None &&
                variables.GameObjectVariables[i].Value == null) {
                variables.GameObjectVariables[i].Value = Resolve(enemy, reference);
            }
        }

        var deadThere = reader.ReadBool();
        var ranTo = reader.ReadUShort();
        var sentTick = reader.ReadUInt();
        if (!valid) {
            if (sceneHash == _sceneHash && enemy != null) {
                ApplyCorpseState(enemy, fsmIndex, stateIndex);
            }

            return;
        }

        // Lo último que dice quien lo mueve: un ZERO HP de cambio de fase (el Falso Caballero en cada armadura) se quita
        // allí a los 0,5 s; si aquí se quedaba puesto, la marioneta lo daba por muerto el resto del combate
        enemy.DeadThere = deadThere;

        if (enemy.Detached != null && enemy.Detached.Contains(enemy.Fsms[fsmIndex])) {
            return;
        }

        var states = enemy.Fsms[fsmIndex].FsmStates;

        // Su FSM cambió de estado allí: los efectos continuos del anterior se acaban
        StopRunningEffects(enemy, fsmIndex);

        // Solo sus efectos (sonido y arena); la lógica de la marioneta sigue parada
        var state = states[stateIndex];
        if (state.Name == FinaleState && IsFinaleBoss(enemy.Root.name)) {
            StartFinale(enemy, enemy.Fsms[fsmIndex]);
            return;
        }

        NoteAttackListen(enemy, fsmIndex, state);
        ReleaseIntroCamera(enemy, enemy.Fsms[fsmIndex], state.Name);
        if (TestMode) {
            Log.Info($"[TEST] efecto de enemigo {enemy.Fsms[fsmIndex].gameObject.name}/{enemy.Fsms[fsmIndex].FsmName}/{state.Name}");
        }

        var actions = state.Actions;
        for (var actionIndex = 0; actionIndex < actions.Length && actionIndex <= ranTo; actionIndex++) {
            var action = actions[actionIndex];
            var detach = action as HutongGames.PlayMaker.Actions.SetParent;
            if (!action.Enabled || !IsEffectAction(action) && detach == null) {
                continue;
            }

            try {
                action.Init(state);
                if (detach != null) {
                    DetachPart(enemy, detach);
                    continue;
                }

                if (IsBroadcast(action, out var broadcastEvent)) {
                    if (deadThere) {
                        BroadcastFromDead(enemy, broadcastEvent);
                    } else {
                        BroadcastToRoom(enemy, broadcastEvent);
                    }

                    continue;
                }

                if (!ShouldRunEffect(enemy, action)) {
                    continue;
                }

                EffectsPlayed++;
                // Encender o apagar una pieza que hace daño (el tajo del Caballero Colmena en "Slash 1" y "Slash 2"): con el
                // tick del PC que la mueve, a la vez que su posición, como cuando llega por las piezas (ver QueueDamagePart)
                // (comparación de Unity: un objeto destruido no es null para C#)
                var toggled = action is HutongGames.PlayMaker.Actions.ActivateGameObject activation
                    ? action.Fsm.GetOwnerDefaultTarget(activation.gameObject)
                    : null;
                if (action is HutongGames.PlayMaker.Actions.ActivateGameObject toggle && toggled != null && enemy.Parts != null &&
                    Array.Find(enemy.Parts, p => p.Transform == toggled.transform && p.Damage != null) is { } damagePart &&
                    QueueDamagePart(damagePart, toggle.activate.Value,
                        damagePart.HasWanted ? damagePart.WantedCollider : damagePart.Collider == null || damagePart.Collider.enabled,
                        enemy, sentTick)) {
                    continue;
                }

                if (action is HutongGames.PlayMaker.Actions.ActivateAllChildren allChildren && enemy.Parts != null) {
                    ReplayActivateAllChildren(enemy, allChildren, sentTick);
                    continue;
                }

                // Con retraso, el juego lo deja en la cola de su FSM, que en la marioneta está parada y no la atiende nunca
                // (el cartel del Recipiente Puro, que sube a los 0,5 s del rugido): se envía desde aquí a su hora
                if (action is HutongGames.PlayMaker.Actions.SendEventByName { everyFrame: false } delayed &&
                    delayed.delay != null && delayed.delay.Value > 0f) {
                    _delayedSends.Add(new DelayedSend {
                        Enemy = enemy, State = state, Action = delayed, At = Time.time + delayed.delay.Value
                    });
                    continue;
                }

                if (action is HutongGames.PlayMaker.Actions.SetBoolValue flag) {
                    DropPendingFlag(flag);
                    if (!flag.boolValue.Value) {
                        _pendingFlags.Add(new PendingFlag {
                            Enemy = enemy, State = state, Action = flag, Tick = sentTick, Until = Time.unscaledTime + FlagMaxWait
                        });
                        continue;
                    }
                }

                _replaying = true;
                try {
                    action.OnEnter();
                } finally {
                    _replaying = false;
                }

                // Una pieza que su lógica suelta al encenderse: aquí también se suelta y funciona sola
                if (action is HutongGames.PlayMaker.Actions.ActivateGameObject activated && enemy.PendingLaunch != null) {
                    var launched = action.Fsm.GetOwnerDefaultTarget(activated.gameObject);
                    if (launched != null && launched.activeInHierarchy && enemy.PendingLaunch.Remove(launched)) {
                        ReleasePart(enemy, launched);
                    }
                }
            } catch (Exception e) {
                Log.Warn($"Efecto de {enemy.Root.name} ({state.Name}, {action.GetType().Name}) no reproducido: {e.Message}");
            }
        }

        // Allí ya salió de este estado al entrar: lo que dura lo que el estado se acaba también aquí (un sonido que se apaga
        // poco a poco queda ya en su volumen final)
        if (ranTo != ushort.MaxValue) {
            for (var i = 0; i < actions.Length && i <= ranTo; i++) {
                if (!actions[i].Enabled || !LastsWithState(actions[i])) {
                    continue;
                }

                try {
                    actions[i].OnExit();
                } catch (Exception e) {
                    Log.Warn($"Efecto de {enemy.Root.name} ({state.Name}, {actions[i].GetType().Name}) no parado: {e.Message}");
                }
            }
        }

        // Y los que siguen cada frame mientras su FSM esté en ese estado allí (hasta que llegue el siguiente). No si allí
        // salió del estado al entrar
        if (ranTo == ushort.MaxValue && _soundFsms.TryGetValue(enemy.Fsms[fsmIndex].Fsm, out var sound) &&
            CurrentContinuous(sound, state, stateIndex) is { } continuous) {
            foreach (var action in continuous) {
                action.Init(state);
                action.Active = true;
                action.Finished = false;
                // Las que van con tiempo empiezan al entrar (con los números del original al entrar, que ya llegaron)
                if (action is HutongGames.PlayMaker.Actions.EaseFsmAction) {
                    try {
                        WithoutFinishEvent(action, action.OnEnter);
                    } catch (Exception e) {
                        Log.Warn($"Efecto continuo de {enemy.Root.name} ({state.Name}) no empezado: {e.Message}");
                    }
                }
            }

            _runningEffects.Add(new RunningEffect {
                Enemy = enemy, Fsm = fsmIndex, State = state, Actions = continuous
            });
        }
    }

    /// <summary>
    /// Hace una acción de la marioneta sin el aviso que manda al acabar (<c>EaseFloat</c>): ese aviso es de su lógica, que
    /// está parada, y el PC que la mueve ya lo da. Así la marioneta también baja el vapor de la muerte del Falso Caballero
    /// a 0 (antes se saltaba y el vapor se quedaba echando partículas quietas).
    /// </summary>
    private static void WithoutFinishEvent(HutongGames.PlayMaker.FsmStateAction action, Action run) {
        if (action is not HutongGames.PlayMaker.Actions.EaseFsmAction ease || ease.finishEvent == null) {
            run();
            return;
        }

        var finish = ease.finishEvent;
        ease.finishEvent = null;
        try {
            run();
        } finally {
            ease.finishEvent = finish;
        }
    }

    /// <summary>La marca vuelve a ponerse (o a quitarse): lo que esperaba de antes ya no cuenta.</summary>
    private void DropPendingFlag(HutongGames.PlayMaker.Actions.SetBoolValue flag) {
        for (var i = _pendingFlags.Count - 1; i >= 0; i--) {
            if (_pendingFlags[i].Action.boolVariable == flag.boolVariable) {
                _pendingFlags.RemoveAt(i);
            }
        }
    }

    /// <summary>Quita las marcas de las marionetas que ya llegaron a ese momento (ver <see cref="PendingFlag"/>).</summary>
    private void UpdatePendingFlags() {
        for (var i = _pendingFlags.Count - 1; i >= 0; i--) {
            var pending = _pendingFlags[i];
            var here = pending.Enemy.Puppet && pending.Enemy.Root != null;
            if (here && pending.Enemy.Buffer.RenderTick < pending.Tick && Time.unscaledTime < pending.Until) {
                continue;
            }

            _pendingFlags.RemoveAt(i);
            // Si ya lo mueve este PC, su lógica (o el traspaso) puso la suya
            if (here) {
                pending.Action.Init(pending.State);
                pending.Action.OnEnter();
            }
        }
    }

    /// <summary>Los eventos con retraso de las marionetas que ya tocan, sin retraso (ver <see cref="DelayedSend"/>).</summary>
    private void UpdateDelayedSends() {
        if (_delayedSends.Count == 0) {
            return;
        }

        var now = Time.time;
        for (var i = _delayedSends.Count - 1; i >= 0; i--) {
            var pending = _delayedSends[i];
            if (now < pending.At) {
                continue;
            }

            _delayedSends.RemoveAt(i);
            if (!pending.Enemy.Puppet || pending.Enemy.Root == null) {
                continue;
            }

            var send = pending.Action;
            var delay = send.delay.Value;
            send.delay.Value = 0f;
            _replaying = true;
            try {
                send.Init(pending.State);
                send.OnEnter();
            } catch (Exception e) {
                Log.Warn($"Evento con retraso de {pending.Enemy.Root.name} ({pending.State.Name}) no enviado: {e.Message}");
            } finally {
                send.delay.Value = delay;
                _replaying = false;
            }
        }
    }

    private void StopRunningEffects(Enemy enemy, byte fsmIndex) {
        for (var i = _runningEffects.Count - 1; i >= 0; i--) {
            if (_runningEffects[i].Enemy == enemy && _runningEffects[i].Fsm == fsmIndex) {
                EndRunningEffect(i);
            }
        }
    }

    /// <summary>Deja de seguir un efecto continuo y para lo que duraba lo que su estado (<see cref="LastsWithState"/>).</summary>
    private void EndRunningEffect(int index) {
        var running = _runningEffects[index];
        _runningEffects.RemoveAt(index);
        var enemy = running.Enemy;
        if (enemy.Root == null || enemy.Fsms == null || running.Fsm >= enemy.Fsms.Length || enemy.Fsms[running.Fsm] == null) {
            return;
        }

        // Este PC lo tomó y sigue en ese mismo estado: el efecto ya es de su lógica, que lo parará al salir
        if (!enemy.Puppet && enemy.Fsms[running.Fsm].Fsm?.ActiveState == running.State) {
            return;
        }

        foreach (var action in running.Actions) {
            if (!LastsWithState(action)) {
                continue;
            }

            try {
                action.OnExit();
            } catch (Exception e) {
                Log.Warn($"Efecto de {enemy.Root.name} ({running.State?.Name}, {action.GetType().Name}) no parado: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Al pasar a marioneta a mitad de un estado, lo que duraba lo que ese estado se para cuando llegue el siguiente: su
    /// lógica, parada, ya no sale de él.
    /// </summary>
    private void FollowStateEffects(Enemy enemy) {
        for (var i = 0; enemy.Fsms != null && i < enemy.Fsms.Length; i++) {
            var fsm = enemy.Fsms[i] != null ? enemy.Fsms[i].Fsm : null;
            if (fsm?.ActiveState == null || !_soundFsms.TryGetValue(fsm, out var sound) || sound.Continuous == null) {
                continue;
            }

            var state = Array.IndexOf(fsm.States, fsm.ActiveState);
            if (state < 0 || CurrentContinuous(sound, fsm.ActiveState, state) is not { } continuous ||
                !Array.Exists(continuous, LastsWithState)) {
                continue;
            }

            _runningEffects.Add(new RunningEffect {
                Enemy = enemy, Fsm = (byte) i, State = fsm.ActiveState, Actions = Array.FindAll(continuous, LastsWithState)
            });
        }
    }

    /// <summary>
    /// Los efectos continuos de las marionetas, cada frame como en el PC que las mueve (su <c>OnUpdate</c>): el ritmo
    /// del humo, las salpicaduras continuas. Se acaban al llegar otro estado de esa FSM, al pasar a moverla este PC o al
    /// dejar de seguirla (o si su FSM queda suelta).
    /// </summary>
    private void UpdateRunningEffects() {
        if (_runningEffects.Count == 0) {
            return;
        }

        for (var i = _runningEffects.Count - 1; i >= 0; i--) {
            var running = _runningEffects[i];
            var enemy = running.Enemy;
            // Su FSM pudo quedar suelta (funciona sola en este PC: ya hace sus efectos). Muerto por la vía normal o
            // apagado ya no llegan más estados que lo acaben: el efecto se quedaba pegado (salvo una muerte que va por su
            // lógica, como el vapor del Falso Caballero, que sí sigue enviando sus estados)
            if (!enemy.Puppet || enemy.Root == null || !_byId.TryGetValue(enemy.Id, out var tracked) || tracked != enemy ||
                enemy.Detached != null && enemy.Detached.Contains(enemy.Fsms[running.Fsm]) ||
                !enemy.Root.activeInHierarchy || enemy.Health != null && enemy.Health.isDead && !enemy.Dying) {
                EndRunningEffect(i);
                continue;
            }

            _replaying = true;
            try {
                foreach (var action in running.Actions) {
                    if (action.Finished || SpawnsOverTime(action) && !ShouldRunEffect(enemy, action)) {
                        continue;
                    }

                    WithoutFinishEvent(action, action.OnUpdate);
                }
            } catch (Exception e) {
                Log.Warn($"Efecto continuo de {enemy.Root.name} no reproducido: {e.Message}");
                EndRunningEffect(i);
            } finally {
                _replaying = false;
            }
        }
    }

    // =====================================================================================================
    // Quién mueve cada enemigo: el jugador más cercano
    // =====================================================================================================

    /// <summary>Quién mueve el enemigo: su controlador si sigue en la sala; si no, el dueño de la sala.</summary>
    private ushort ControllerOf(Enemy enemy, ushort roomOwner) =>
        enemy.Controller != 0 && InScene(enemy.Controller) ? enemy.Controller : roomOwner;

    private bool InScene(ushort playerId) =>
        playerId != 0 && _session.TryGetPlayer(playerId, out var player) && player.Scene == _scene;

    private bool TryGetPlayerPosition(ushort playerId, out Vector3 position) {
        if (playerId == _session.LocalId) {
            var hero = Knight.Instance;
            position = hero != null ? hero.transform.position : default;
            return hero != null;
        }

        return _players.TryGetAvatarPosition(playerId, out position);
    }

    /// <summary>
    /// El dueño de la sala reparte los enemigos: cada uno lo mueve el PC del jugador más cercano (contando como más cerca a
    /// quien le pega, ver <see cref="ThreatBonus"/>), porque su lógica solo ataca al caballero de ese PC. Se cambia solo si
    /// el otro está claramente más cerca y hace un rato del último cambio.
    /// </summary>
    private void AssignControllers() {
        var now = Time.unscaledTime;
        var roomOwner = _session.LocalId;
        _controlOut.Clear();
        _childScratch.Clear();
        foreach (var enemy in _enemies) {
            if (enemy.Root == null || enemy.Health == null || enemy.Health.isDead) {
                continue;
            }

            // Quien lo movía se fue de la sala: ya lo mueve el dueño, y ahora también en el reparto. Si no, el reparto
            // seguía diciendo que era suyo y al volver lo recuperaba sin traspaso, con su sala recién cargada: un enemigo
            // de una oleada del Coliseo que allí no había salido se apagaba en todos y la oleada no acababa (issue #35)
            if (!enemy.Spawned && enemy.Controller != 0 && enemy.Controller != roomOwner && !InScene(enemy.Controller)) {
                enemy.Ownership.Advance();
                enemy.PreviousController = enemy.Controller;
                enemy.Controller = roomOwner;
                _controlOut.Add((enemy.Id, roomOwner, enemy.Ownership.Current));
            }

            // Lo creado en combate sigue con quien lo creó, salvo los bichos con vida (crías, los de los tarros) si ese
            // está caído o en pausa: antes se quedaban quietos o persiguiendo al caído y en los demás PCs no hacían nada
            if (enemy.Spawned && !Features.PartyState.IsInactive(ControllerOf(enemy, roomOwner))) {
                continue;
            }

            if (ParentOf(enemy) != null) {
                _childScratch.Add(enemy);
                continue;
            }

            // Un caído (o quien tiene el juego en pausa: sus enemigos se quedarían congelados para los demás) no se queda
            // con enemigos: pasan enseguida a quien sigue jugando. También los apagados: en una marioneta, apagado es lo
            // último que dijo quien la movía, y si ese ya no juega nadie lo cambiaría (cada PC creía que lo movía el otro)
            var current = ControllerOf(enemy, roomOwner);
            var currentDown = Features.PartyState.IsInactive(current);
            if (!enemy.Root.activeInHierarchy && !currentDown) {
                continue;
            }

            // Con su muerte en marcha se queda en el PC que la empezó mientras siga en la sala (aunque esté caído o en
            // pausa: allí sigue cuando vuelve). Si pasaba a otro, este seguía desde a mitad ("Cough" del Falso Caballero)
            // y la muerte no acababa: el cuerpo seguía dañando y las rejas no se abrían
            if (enemy.Dying && InScene(current)) {
                continue;
            }

            var next = PickController(enemy, current, null, now);
            if (next != 0) {
                // Primero se aplica: el número de asignación nuevo sale de ahí
                ApplyControl(enemy, next);
                _controlOut.Add((enemy.Id, next, enemy.Ownership.Current));
            }
        }

        // Los que cuelgan de otro enemigo van con él: su lógica (parada en la marioneta) los mueve y los enciende. La
        // cabeza del Falso Caballero, con vida propia, se repartía por distancia aparcada lejos del combate: el PC que
        // movía al jefe la ponía en su sitio al aturdirlo, pero en ese PC era marioneta y no se le podía golpear
        foreach (var child in _childScratch) {
            var leader = ControllerOf(child.Parent, roomOwner);
            if (leader != ControllerOf(child, roomOwner)) {
                ApplyControl(child, leader);
                _controlOut.Add((child.Id, leader, child.Ownership.Current));
            }
        }

        SendControlOut();
    }

    private readonly List<Enemy> _childScratch = new();

    /// <summary>
    /// Ese jugador acaba de pegarle al enemigo. Se apunta en todos los PCs de la sala (lo ven por el golpe o por sus
    /// efectos), así lo sabe el dueño, que es quien reparte.
    /// </summary>
    private static void NoteHit(Enemy enemy, ushort player) {
        if (player == 0) {
            return;
        }

        enemy.LastHitBy ??= new Dictionary<ushort, float>();
        // Como mucho el doble de una sala llena (8 jugadores, más quien vuelve con otro número): los que se fueron no se acumulan
        if (enemy.LastHitBy.Count >= 16 && !enemy.LastHitBy.ContainsKey(player)) {
            enemy.LastHitBy.Clear();
        }

        enemy.LastHitBy[player] = Time.unscaledTime;
    }

    /// <summary>Lo que se le resta a la distancia de ese jugador por haberle pegado hace poco.</summary>
    private static float ThreatOf(Enemy enemy, ushort player, float now) =>
        enemy.LastHitBy != null && enemy.LastHitBy.TryGetValue(player, out var at) && now - at < ThreatSeconds
            ? ThreatBonus
            : 0f;

    /// <summary>
    /// A qué PC pasa el enemigo (0: se queda con el de ahora): el del jugador más cercano, con preferencia por los que
    /// están en su zona de alerta, sin cambiar a cada momento y un jefe solo entre dos ataques. Con
    /// <paramref name="holders"/>, solo entre esos PCs (los que tienen un enemigo que el dueño de la sala no tiene).
    /// </summary>
    private ushort PickController(Enemy enemy, ushort current, HashSet<ushort> holders, float now) {
        var currentDown = Features.PartyState.IsInactive(current);

        // Una escena guionizada no se corta: sigue en el PC que la empezó, salvo si quien lo mueve ya no juega
        if (!currentDown && InScriptedScene(enemy, current)) {
            enemy.SwitchWantedSince = 0f;
            return 0;
        }

        var position = enemy.Transform.position;
        var moving = MovingFast(enemy, position, now);
        var boss = IsBossToAssign(enemy);
        var currentPosition = Vector3.zero;
        var hasCurrent = !currentDown && TryGetPlayerPosition(current, out currentPosition);

        // Un jefe ataca al caballero de quien lo mueve. Si ese caballero está al otro lado de una pared o de una reja (se
        // quedó fuera de la arena), lo ataca a través de ella: Hornet embestía contra la pared y se quedaba quieta allí.
        // Si lleva un rato tapado y otro jugador está a la vista, pasa a ese (issue #7)
        var currentHidden = boss && hasCurrent && HiddenFrom(position, currentPosition);
        if (!currentHidden) {
            enemy.HiddenSince = 0f;
        } else if (enemy.HiddenSince <= 0f) {
            enemy.HiddenSince = now;
        }

        var currentOutside = currentHidden && now - enemy.HiddenSince >= HiddenSwitchSeconds;
        // Un jefe en reposo no va embistiendo: la velocidad se mide desde el reparto anterior (hasta 0,5 s antes) y al
        // llegar a "Idle" tras una embestida aún contaba como rápida. El cambio se saltaba así su ventana de reposo
        // (Hornet, la breve tras su embestida aérea) y acababa haciéndose a la fuerza a mitad del ataque siguiente
        if (moving && boss && IsCalm(enemy, current)) {
            moving = false;
        }

        var interval = boss ? BossSwitchInterval : SwitchInterval;
        if ((now - enemy.LastSwitch < interval || moving) && !currentDown && !currentOutside) {
            return 0;
        }

        // Los que están dentro de su zona de alerta van primero: su lógica solo ataca si su caballero está dentro.
        // El Rey Vengamosca se iba a esperar a su sitio ("Lurk") siguiendo al más cercano, fuera de la zona, mientras
        // el otro peleaba dentro, y se quedaba mucho rato sin atacar
        var zone = AlertZone(enemy);
        var currentInZone = false;
        var currentDistance = float.MaxValue;
        if (hasCurrent) {
            currentDistance = Vector2.Distance(position, currentPosition) - ThreatOf(enemy, current, now);
            currentInZone = InZone(zone, currentPosition);
        }

        // Tapado del todo, quien lo mueve no cuenta frente a uno a la vista
        if (currentOutside) {
            currentDistance = float.MaxValue;
            currentInZone = false;
        }

        var nearest = current;
        var nearestDistance = currentDistance;
        var nearestInZone = currentInZone;
        foreach (var player in _session.Players) {
            if (player.Scene != _scene || player.Id == current || Features.PartyState.IsInactive(player.Id) ||
                holders != null && !holders.Contains(player.Id) ||
                !TryGetPlayerPosition(player.Id, out var playerPosition)) {
                continue;
            }

            // Uno al que el jefe no ve (otro lado de la pared) no se lo quita a quien sí ve, ni lo recibe de uno tapado
            if (boss && (hasCurrent && !currentHidden || currentOutside) && HiddenFrom(position, playerPosition)) {
                continue;
            }

            // Un enemigo normal tampoco pasa a quien no ve (fuera de la arena, al otro lado de una pared): su lógica lo
            // perseguía contra la pared y nadie de dentro podía pegarle. En el Coliseo de Oro, con el de dentro caído, los
            // Mosquitos pasaban al que esperaba en la entrada y se quedaban pegados a la pared de la arena (issue #8). Si
            // nadie a la vista puede llevarlo, sigue con quien lo llevaba aunque esté caído
            if (!boss && HiddenFrom(position, playerPosition)) {
                continue;
            }

            // Con la amenaza: quien le pega cuenta como más cerca
            var distance = Vector2.Distance(position, playerPosition) - ThreatOf(enemy, player.Id, now);
            var inZone = InZone(zone, playerPosition);
            if (inZone && !nearestInZone || inZone == nearestInZone && distance < nearestDistance) {
                nearest = player.Id;
                nearestDistance = distance;
                nearestInZone = inZone;
            }
        }

        // Dentro de su zona, el otro tiene que estar bastante más cerca para quitárselo: el Rey Vengamosca vuela a 13
        // de su caballero y quedaba más cerca del otro, pasaba a él, volaba hacia ese y volvía a quedar más cerca del
        // primero; cada cambio lo hacía esperar otra vez para atacar y se quedaba en el aire
        var margin = zone != null && currentInZone && nearestInZone ? ZoneSwitchMargin : SwitchMargin;
        if (nearest != current && (currentDown || currentOutside || nearestInZone && !currentInZone ||
                                   currentDistance - nearestDistance > margin)) {
            // Una vez por intento: mientras espera a que repose se repetía cada medio segundo
            if (currentOutside && enemy.SwitchWantedSince <= 0f) {
                Log.Info($"{enemy.Root.name}: quien lo mueve lleva {HiddenSwitchSeconds:0} s tapado por el terreno, pasa a {nearest}");
            }

            // Un jefe espera a acabar su ataque (salvo si quien lo mueve ya no juega)
            if (!currentDown && boss && !IsCalm(enemy, current)) {
                if (enemy.SwitchWantedSince <= 0f) {
                    enemy.SwitchWantedSince = now;
                }

                if (now - enemy.SwitchWantedSince < MaxCalmWaitOf(enemy)) {
                    return 0;
                }

                Log.Info($"{enemy.Root.name}: no reposó en {MaxCalmWaitOf(enemy):0} s, pasa a otro PC a mitad de su ataque");
            }

            if (boss) {
                Log.Info($"{enemy.Root.name}: pasa del jugador {current} al {nearest} (reposo={IsCalm(enemy, current)}, " +
                         $"amenaza={ThreatOf(enemy, nearest, now) > 0f})");
            }

            enemy.SwitchWantedSince = 0f;
            return nearest;
        }

        enemy.SwitchWantedSince = 0f;
        return 0;
    }

    /// <summary>
    /// Si un caballero en esa posición toca la zona: el juego mira si su caja la toca, no su centro, así que la zona se
    /// amplía con el tamaño de esa caja (sin zona, cuenta como dentro).
    /// </summary>
    private static bool InZone(Collider2D zone, Vector3 position) {
        if (zone == null) {
            return true;
        }

        if (!zone.isActiveAndEnabled) {
            return false;
        }

        var bounds = zone.bounds;
        bounds.Expand(new Vector3(2f, 4f, 0f));
        return bounds.Contains(new Vector3(position.x, position.y, bounds.center.z));
    }

    /// <summary>
    /// Zona de alerta del enemigo (el hijo "Alert Range..." con su caja: su lógica mira si el caballero está dentro). Se
    /// busca una vez; null si no tiene.
    /// </summary>
    private static Collider2D AlertZone(Enemy enemy) {
        if (enemy.AlertZoneSearched) {
            return enemy.AlertZone;
        }

        enemy.AlertZoneSearched = true;
        // La que apunta su lógica (la del Rey Vengamosca es un objeto de la sala, "Buzzer Range")
        foreach (var fsm in enemy.Fsms ?? Array.Empty<PlayMakerFSM>()) {
            var variable = fsm != null ? fsm.FsmVariables.FindFsmGameObject("Alert Range") : null;
            if (variable?.Value != null && variable.Value.GetComponent<Collider2D>() is { } zone) {
                enemy.AlertZone = zone;
                return zone;
            }
        }

        foreach (var child in enemy.Root.GetComponentsInChildren<Transform>(true)) {
            if (child != enemy.Transform && child.name.StartsWith("Alert Range", StringComparison.Ordinal) &&
                child.GetComponent<Collider2D>() is { } box) {
                enemy.AlertZone = box;
                break;
            }
        }

        return enemy.AlertZone;
    }

    /// <summary>
    /// La FSM del enemigo (en su propio objeto) con más estados entre las que tienen alguno de reposo, o -1. Las de los
    /// hijos no cuentan: el cadáver de un jefe tiene un "Idle" en el que está siempre.
    /// </summary>
    private static int CalmFsmOf(Enemy enemy) {
        if (enemy.CalmFsm != -2) {
            return enemy.CalmFsm;
        }

        enemy.CalmFsm = -1;
        var most = 0;
        for (var i = 0; enemy.Fsms != null && i < enemy.Fsms.Length; i++) {
            var fsm = enemy.Fsms[i];
            if (fsm == null || fsm.gameObject != enemy.Root || fsm.FsmStates.Length <= most ||
                !Array.Exists(fsm.FsmStates, s => CalmStateName.IsMatch(s.Name))) {
                continue;
            }

            most = fsm.FsmStates.Length;
            enemy.CalmFsm = i;
        }

        return enemy.CalmFsm;
    }

    /// <summary>
    /// Si el enemigo, movido por este PC, está entre dos ataques: en un estado de reposo o recién salido de uno. Uno sin
    /// estados de reposo nunca lo está (el dueño lo cambia pasado <see cref="MaxCalmWait"/>).
    /// </summary>
    private static bool IsCalmHere(Enemy enemy) {
        var index = CalmFsmOf(enemy);
        if (index < 0 || enemy.Puppet) {
            return false;
        }

        // Mientras su lógica lo desplaza (la entrada del Oblobble desde arriba) no: el que lo tomara tendría que seguir el
        // desplazamiento a medias (ver ResumeOwnTween)
        if (enemy.Root != null && RunningMoveBy(enemy.Root) != null) {
            return false;
        }

        // Sin despertar aún no ataca: cambiarlo de PC no corta nada
        var state = enemy.Fsms[index] != null ? enemy.Fsms[index].Fsm.ActiveState : null;
        return !enemy.Awake || state != null && CalmStateName.IsMatch(state.Name) ||
               enemy.CalmLeftAt >= 0f && Time.unscaledTime - enemy.CalmLeftAt < CalmGrace;
    }

    /// <summary>Si el enemigo está entre dos ataques en el PC que lo mueve (este u otro: lo que envió).</summary>
    private bool IsCalm(Enemy enemy, ushort controller) =>
        controller == _session.LocalId ? IsCalmHere(enemy) : enemy.RemoteCalm;

    /// <summary>Si el enemigo, movido por este PC, está en una de sus <see cref="ScriptedScenes"/>.</summary>
    private static bool InScriptedSceneHere(Enemy enemy) {
        if (enemy.Puppet || enemy.Fsms == null || enemy.Root == null) {
            return false;
        }

        foreach (var (name, fsmName, stateName) in ScriptedScenes) {
            if (enemy.Root.name != name) {
                continue;
            }

            foreach (var fsm in enemy.Fsms) {
                if (fsm != null && fsm.gameObject == enemy.Root && fsm.FsmName == fsmName && fsm.ActiveStateName == stateName) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Si el enemigo está en una escena guionizada en el PC que lo mueve (este u otro: lo que envió).</summary>
    private bool InScriptedScene(Enemy enemy, ushort controller) =>
        controller == _session.LocalId ? InScriptedSceneHere(enemy) : enemy.RemoteScripted;

    /// <summary>
    /// Si se reparte como jefe (cambia de PC solo entre dos ataques y con más tiempo entre cambios): por la vida más alta
    /// que tuvo, no por la de ahora. El Hollow Knight baja a 250 en su última fase y, con unos golpes, por debajo de
    /// <see cref="BossHp"/> se repartía como un enemigo cualquiera, a mitad de sus ataques y de su escena con Hornet.
    /// </summary>
    private static bool IsBossToAssign(Enemy enemy) =>
        enemy.Health.hp >= BossHp || enemy.MaxHp >= BossHp || Features.Difficulty.IsBoss(enemy.Health);

    /// <summary>Tiempo quieto en un estado que espera llegar a un sitio para darlo por atascado.</summary>
    private const string MageFsm = "Mage";
    private const string MageManualSleep = "Manual Sleep";
    private const string MageWakeEvent = "WAKE";

    /// <summary>
    /// Los Retorcedores de Almas de las oleadas del Coliseo duermen con aparición manual (`Manual Sleep`) y despiertan
    /// con el WAKE que la batalla manda a los hijos de su oleada en cada frame mientras dura. Al despertar se sueltan de
    /// ella. Si luego pierden al caballero (sale de su zona: en el coop, el del PC que lo mueve), se teletransportan a su
    /// sitio de salida, por encima de la arena, y vuelven a `Manual Sleep`, ya fuera de la oleada: el WAKE no les
    /// llegaba y la oleada esperaba para siempre (la 22, la 23 y la 29 de Oro: «a veces no salen enemigos», issue #8). En
    /// el PC que lo mueve, desde que la batalla llega a su oleada y mientras dure la prueba, se le vuelve a mandar el WAKE,
    /// como hace la batalla con los que siguen colgando de ella.
    /// </summary>
    private void RewakeColosseumMage(Enemy enemy) {
        if (enemy.MageWave == null || enemy.Transform.parent != null || enemy.Health == null || enemy.Health.isDead) {
            return;
        }

        var fsm = FindMageFsm(enemy);
        if (fsm == null || !fsm.enabled || fsm.ActiveStateName != MageManualSleep) {
            return;
        }

        // Su oleada ya empezó y la prueba sigue: una oleada acaba con uno de sus magos aún vivo (la 22 de Oro, con uno de
        // dos) y ese cuenta para la siguiente, así que también se le despierta en las oleadas de después
        var battle = ColosseumBattle();
        if (battle == null) {
            return;
        }

        enemy.MageWaveReached |= battle.ActiveStateName == enemy.MageWave;
        if (!enemy.MageWaveReached || _colosseumManager == null || _colosseumManager.ActiveStateName != ColosseumFighting) {
            return;
        }

        Log.Info($"{enemy.Root.name}: dormido fuera de su oleada ({enemy.MageWave}) con la prueba en curso; se le vuelve a despertar");
        fsm.SendEvent(MageWakeEvent);
    }

    /// <summary>Estado de la FSM `Manager` del Coliseo mientras dura la prueba.</summary>
    private const string ColosseumFighting = "Waves Start";

    private PlayMakerFSM _colosseumManager;

    /// <summary>Apunta la oleada del mago mientras aún cuelga de ella (en todos los PCs: también en las marionetas).</summary>
    private static void NoteMageWave(Enemy enemy) {
        enemy.MageWaveChecked = true;
        var parent = enemy.Transform.parent;
        if (parent != null && parent.name.StartsWith("Wave", StringComparison.Ordinal) && FindMageFsm(enemy) != null) {
            enemy.MageWave = parent.name;
        }
    }

    private static PlayMakerFSM FindMageFsm(Enemy enemy) {
        if (enemy.Fsms == null) {
            return null;
        }

        foreach (var fsm in enemy.Fsms) {
            if (fsm != null && fsm.FsmName == MageFsm && fsm.gameObject == enemy.Root) {
                return fsm;
            }
        }

        return null;
    }

    private PlayMakerFSM _colosseumBattle;
    private string _colosseumBattleScene;
    private float _colosseumLookupAt;

    /// <summary>La FSM `Battle Control` del Coliseo de esta sala (null si no hay).</summary>
    private PlayMakerFSM ColosseumBattle() {
        // También si el guardado ya no existe: al salir de la arena y volver a entrar la sala se llama igual, pero sus
        // objetos son otros. Con el de la visita anterior (destruido) ya no se despertaba a ningún mago y la oleada 22 de
        // Oro no acababa en el segundo intento (issue #13: «la primera vez salió, después nunca más»)
        if (_colosseumBattleScene != _scene || _colosseumBattle == null && Time.unscaledTime >= _colosseumLookupAt) {
            _colosseumBattleScene = _scene;
            _colosseumLookupAt = Time.unscaledTime + 1f;
            var manager = GameObject.Find("Colosseum Manager");
            _colosseumBattle = manager != null ? FSMUtility.LocateFSM(manager, "Battle Control") : null;
            _colosseumManager = manager != null ? FSMUtility.LocateFSM(manager, "Manager") : null;
        }

        return _colosseumBattle;
    }

    private const float StuckSeconds = 5f;

    private float _nextUnstickCheck;

    private static readonly Dictionary<HutongGames.PlayMaker.FsmState, bool> PositionWaitCache = new();

    /// <summary>
    /// Un jefe que mueve este PC atascado: su lógica principal lleva <see cref="StuckSeconds"/> en un estado que solo sale
    /// al llegar a un sitio (compara su posición en cada frame y no espera tiempo ni animación) y no se ha movido. Así no
    /// sale nunca: la embestida aérea de Hornet (`A Dash`) no da velocidad, solo sale al pasar unas líneas de la arena, y
    /// lanzada contra un caballero al otro lado de la pared se quedaba quieta contra ella para siempre. Sale por una de las
    /// salidas del estado (la de aterrizar si la hay), como si hubiera llegado: saltar a un estado de reposo la dejaba sin
    /// la gravedad que quita la embestida, y salía volando.
    /// </summary>
    private void UnstickBoss(Enemy enemy) {
        if (!enemy.Awake || enemy.Health == null || enemy.Health.hp < BossHp || enemy.Health.isDead || enemy.Fsms == null) {
            return;
        }

        var index = CalmFsmOf(enemy);
        var fsm = index >= 0 && index < enemy.Fsms.Length ? enemy.Fsms[index] : null;
        var state = fsm != null && fsm.enabled ? fsm.Fsm.ActiveState : null;
        var now = Time.unscaledTime;
        var position = (Vector2) enemy.Transform.position;
        if (state == null || state != enemy.WatchState || Vector2.Distance(position, enemy.WatchPosition) > 0.2f) {
            enemy.WatchState = state;
            enemy.WatchSince = now;
            enemy.WatchPosition = position;
            return;
        }

        if (now - enemy.WatchSince < StuckSeconds || !WaitsForPosition(state)) {
            return;
        }

        // Sale por su propio camino, mejor por el de aterrizar: es el que le devuelve la gravedad que el ataque quitó
        var exit = Array.Find(state.Transitions, transition => transition.ToState != null &&
                                                               transition.ToState.IndexOf("land", StringComparison.OrdinalIgnoreCase) >= 0) ??
                   (state.Transitions.Length > 0 ? state.Transitions[0] : null);
        enemy.WatchState = null;
        if (exit == null || string.IsNullOrEmpty(exit.EventName)) {
            return;
        }

        Log.Warn($"{enemy.Root.name}/{fsm.FsmName}: atascado {StuckSeconds:0} s en {state.Name} sin moverse en " +
                 $"({position.x:0.0}, {position.y:0.0}); sale con {exit.EventName} hacia {exit.ToState}");
        fsm.SendEvent(exit.EventName);
    }

    /// <summary>Carrera que acaba al llegar cerca de un objetivo: el evento con el que sale y la variable del objetivo.</summary>
    private sealed class ChaseExit {
        public HutongGames.PlayMaker.FsmGameObject Target;
        public HutongGames.PlayMaker.Actions.SetVelocity2d Velocity;
        public string ExitEvent;
    }

    private static readonly Dictionary<HutongGames.PlayMaker.FsmState, ChaseExit> ChaseCache = new();

    /// <summary>
    /// Un enemigo que mueve este PC corre hacia donde mira hasta quedar cerca de su caballero (la carrera del Falso Caballero:
    /// `Run` pone su velocidad en cada frame y solo sale cuando la distancia al caballero baja de 14), pero no se le acerca:
    /// <list type="bullet">
    /// <item>el caballero le queda detrás: al cambiar de PC a mitad de la carrera, la dirección la eligió el caballero del
    /// otro PC y el de aquí puede estar al otro lado;</item>
    /// <item>o una pared lo frena: el caballero de este PC está al otro lado de la reja (se quedó fuera de la arena).</item>
    /// </list>
    /// Así corría contra la reja de la arena, deslizándose en su animación, hasta que lo aturdían (reporte de Discord con 3
    /// jugadores, 0.55.0). Si sigue así medio segundo, sale como si hubiera llegado, con el mismo evento.
    /// </summary>
    private static void EndRunawayChase(Enemy enemy) {
        // No se mira si está «despierto»: el Falso Caballero no pasa por la espera de los jefes dormidos y no se marca
        if (enemy.Fsms == null || enemy.Health == null || enemy.Health.isDead) {
            enemy.RunawaySince = 0f;
            return;
        }

        var hero = Knight.Instance;
        if (hero == null) {
            return;
        }

        foreach (var fsm in enemy.Fsms) {
            var state = fsm != null && fsm.enabled ? fsm.Fsm.ActiveState : null;
            var chase = state != null ? ChaseOf(state) : null;
            if (chase == null || chase.Target.Value != hero.gameObject) {
                continue;
            }

            Vector2 position = enemy.Transform.position;
            var dx = hero.transform.position.x - position.x;
            // La que pide su lógica: contra una pared, la física deja la del cuerpo en 0
            var vx = chase.Velocity.x != null && !chase.Velocity.x.IsNone ? chase.Velocity.x.Value : chase.Velocity.vector?.Value.x ?? 0f;
            // Frenado: la velocidad la pone su lógica en cada frame, pero no avanza (contra una pared)
            var blocked = enemy.RunawaySince > 0f && Mathf.Abs(position.x - enemy.RunawayPosition.x) < 0.1f;
            var away = Mathf.Sign(vx) != Mathf.Sign(dx);
            enemy.RunawayPosition = position;
            if (Mathf.Abs(vx) < 1f) {
                enemy.RunawaySince = 0f;
                return;
            }

            var now = Time.unscaledTime;
            if (enemy.RunawaySince <= 0f) {
                // La primera mirada de la carrera: desde aquí se cuenta (y se compara la posición en la siguiente)
                enemy.RunawaySince = now;
                return;
            }

            if (!away && !blocked) {
                enemy.RunawaySince = now;
                return;
            }

            if (now - enemy.RunawaySince < 0.45f) {
                return;
            }

            enemy.RunawaySince = 0f;
            Log.Info($"{enemy.Root.name}/{fsm.FsmName}: en {state.Name} {(away ? "corre alejándose del" : "está frenado sin llegar al")} " +
                     $"caballero de este PC (velocidad {vx:0.0}, caballero a {dx:0.0}); sale con {chase.ExitEvent} como si hubiera llegado");
            fsm.SendEvent(chase.ExitEvent);
            return;
        }

        enemy.RunawaySince = 0f;
    }

    /// <summary>
    /// Si el estado es una carrera hacia un objetivo: pone la velocidad en cada frame, mide en cada frame la distancia a una
    /// variable de objeto y sale cuando baja de un valor. Null si no lo es.
    /// </summary>
    private static ChaseExit ChaseOf(HutongGames.PlayMaker.FsmState state) {
        if (ChaseCache.TryGetValue(state, out var cached)) {
            return cached;
        }

        HutongGames.PlayMaker.Actions.GetDistance distance = null;
        HutongGames.PlayMaker.Actions.SetVelocity2d velocity = null;
        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.GetDistance { everyFrame: true } get && action.Enabled) {
                distance = get;
            } else if (action is HutongGames.PlayMaker.Actions.SetVelocity2d { everyFrame: true } set && action.Enabled) {
                velocity = set;
            }
        }

        ChaseExit result = null;
        if (distance != null && velocity != null && distance.target != null && distance.storeResult != null) {
            foreach (var action in state.Actions) {
                if (action is HutongGames.PlayMaker.Actions.FloatCompare { everyFrame: true } compare && action.Enabled &&
                    SameFloat(compare.float1, distance.storeResult) && compare.lessThan != null &&
                    !string.IsNullOrEmpty(compare.lessThan.Name)) {
                    result = new ChaseExit { Target = distance.target, Velocity = velocity, ExitEvent = compare.lessThan.Name };
                    break;
                }
            }
        }

        ChaseCache[state] = result;
        return result;
    }

    /// <summary>Si dos campos de acciones son la misma variable de la FSM (la misma instancia o el mismo nombre).</summary>
    private static bool SameFloat(HutongGames.PlayMaker.FsmFloat a, HutongGames.PlayMaker.FsmFloat b) =>
        a != null && b != null && (ReferenceEquals(a, b) || a.UseVariable && b.UseVariable && !string.IsNullOrEmpty(a.Name) && a.Name == b.Name);

    /// <summary>Si el estado solo sale al llegar a un sitio: mira su posición y la compara en cada frame, sin esperas.</summary>
    private static bool WaitsForPosition(HutongGames.PlayMaker.FsmState state) {
        if (PositionWaitCache.TryGetValue(state, out var cached)) {
            return cached;
        }

        bool readsPosition = false, compares = false, waits = false;
        foreach (var action in state.Actions) {
            if (action == null || !action.Enabled) {
                continue;
            }

            switch (action) {
                case HutongGames.PlayMaker.Actions.GetPosition { everyFrame: true }:
                    readsPosition = true;
                    break;
                case HutongGames.PlayMaker.Actions.FloatCompare { everyFrame: true }:
                    compares = true;
                    break;
                default:
                    var name = action.GetType().Name;
                    waits |= name.StartsWith("Wait", StringComparison.Ordinal) ||
                             name.IndexOf("WithEvents", StringComparison.Ordinal) >= 0;
                    break;
            }
        }

        var result = readsPosition && compares && !waits;
        PositionWaitCache[state] = result;
        return result;
    }

    /// <summary>
    /// Si hay terreno entre el jefe y ese punto (un caballero al otro lado de una pared o de una reja). Las plataformas que
    /// mueve un objeto compartido (las del Coliseo, ascensores) no tapan: en el Coliseo de Oro el Guerrero de Almas quedaba
    /// "tapado" por ellas para uno y luego para el otro, y pasaba de un PC a otro cada pocos segundos (issue #8). Las rejas
    /// sí tapan.
    /// </summary>
    private static bool HiddenFrom(Vector3 boss, Vector3 player) {
        // Metido en el terreno (los que excavan, los que salen del suelo): la línea choca al empezar y no dice nada
        if (Physics2D.OverlapPoint(boss, TerrainLayerMask) != null) {
            return false;
        }

        var count = Physics2D.LinecastNonAlloc(boss, player + Vector3.up * 0.5f, HiddenHits, TerrainLayerMask);
        for (var i = 0; i < count; i++) {
            var collider = HiddenHits[i].collider;
            if (collider != null && !collider.isTrigger && !FsmStateSync.IsMovingPlatform(collider)) {
                return true;
            }
        }

        return false;
    }

    private static readonly RaycastHit2D[] HiddenHits = new RaycastHit2D[16];

    /// <summary>
    /// Su lógica principal cambia de estado (moviéndolo este PC): apunta cuándo deja el reposo y, si el dueño (este PC)
    /// esperaba a que reposara para pasarlo a otro, el reparto se hace ya.
    /// </summary>
    private void OnCalmFsmState(Enemy enemy, byte index, HutongGames.PlayMaker.FsmState from,
        HutongGames.PlayMaker.FsmState to) {
        if (enemy.Puppet || CalmFsmOf(enemy) != index) {
            return;
        }

        if (from != null && from != to && CalmStateName.IsMatch(from.Name)) {
            enemy.CalmLeftAt = Time.unscaledTime;
        }

        if (enemy.SwitchWantedSince > 0f && to != null && CalmStateName.IsMatch(to.Name)) {
            _nextAssign = 0f;
        }
    }

    /// <summary>Si desde el reparto anterior se movió más rápido que <see cref="FastSpeed"/> (y apunta dónde está ahora).</summary>
    private static bool MovingFast(Enemy enemy, Vector2 position, float now) {
        var elapsed = now - enemy.AssignAt;
        var fast = enemy.AssignAt > 0f && elapsed > 0.05f && elapsed < 2f &&
                   Vector2.Distance(position, enemy.AssignPosition) / elapsed > FastSpeed;
        enemy.AssignPosition = position;
        enemy.AssignAt = now;
        return fast;
    }

    private const int MaxParentChecks = 20;

    /// <summary>
    /// Enemigos de la sala que saca otro con su lógica sin colgar de él (nombre sin el " (n)" → nombre del que los saca).
    /// Los mueve el mismo PC que a él: el Príncipe Gris Zote escupe un Zoteling poniéndolo en su boca, dándole velocidad y
    /// mandándole SPAWN. Si el Zoteling lo movía el otro PC, allí solo llegaba el SPAWN y salía desde donde espera, bajo
    /// el suelo y fuera de la arena: a veces no salía ninguno y la cabeza escupida aparecía en otro sitio (issue #15).
    /// Los hermanos Oro y Mato se coordinan por su lógica (combos juntos, esperar al otro, el aviso de que uno cayó): si
    /// los movían PCs distintos, el aviso de uno llegaba a la marioneta del otro y se perdía, y el que quedaba se paraba
    /// para siempre esperando a su hermano (Panteón del Maestro).
    /// </summary>
    private static readonly Dictionary<string, string> Summoners = new() {
        ["Zoteling"] = "Grey Prince",
        ["Zote Balloon"] = "Grey Prince",
        ["Mato"] = "Oro"
    };

    /// <summary>Nombre sin el " (n)" que Unity pone a las copias de un objeto en la sala ("Zoteling (2)" → "Zoteling").</summary>
    private static string BaseName(string name) {
        var cut = name.LastIndexOf(" (", StringComparison.Ordinal);
        return cut > 0 && name.EndsWith(")", StringComparison.Ordinal) ? name.Substring(0, cut) : name;
    }

    /// <summary>
    /// Enemigo vivo del que cuelga este en la jerarquía, o el que lo saca (ver <see cref="Summoners"/>). Se busca hasta
    /// encontrarlo, unas pocas veces.
    /// </summary>
    private Enemy ParentOf(Enemy enemy) {
        if (enemy.Parent == null && enemy.ParentChecks < MaxParentChecks) {
            enemy.ParentChecks++;
            for (var t = enemy.Root.transform.parent; t != null; t = t.parent) {
                var health = t.GetComponent<HealthManager>();
                if (health != null && _byHealth.TryGetValue(health, out var parent) && parent != enemy) {
                    enemy.Parent = parent;
                    break;
                }
            }

            if (enemy.Parent == null && Summoners.TryGetValue(BaseName(enemy.Root.name), out var summoner)) {
                foreach (var other in _enemies) {
                    if (other != enemy && other.Root != null && other.Root.name == summoner) {
                        enemy.Parent = other;
                        enemy.ParentByName = true;
                        break;
                    }
                }
            }
        }

        // El que lo saca o su hermano sigue mandando aunque caiga (Oro cae y vuelve en el cambio de fase, y vencido sigue en la
        // arena mientras Mato pelea); del que cuelga, solo mientras vive
        var p = enemy.Parent;
        return p != null && p.Root != null && p.Health != null && (enemy.ParentByName || !p.Health.isDead) ? p : null;
    }

    /// <summary>
    /// El reparto entero del dueño de la sala, a todos (cada 2 s si hay alguien más). Quien lo tiene igual no hace nada;
    /// quien no, pasa a moverlo o lo suelta como con un cambio normal.
    /// </summary>
    private void ResendControllers() {
        if (!OthersInScene()) {
            return;
        }

        var roomOwner = _session.LocalId;
        _controlOut.Clear();
        foreach (var enemy in _enemies) {
            if (enemy.Spawned || enemy.Root == null || enemy.Health == null || enemy.Health.isDead) {
                continue;
            }

            // Sin número no hay ningún cambio que repetir: nadie lo movió aparte del dueño
            if (!enemy.Ownership.Known) {
                continue;
            }

            _controlOut.Add((enemy.Id, ControllerOf(enemy, roomOwner), enemy.Ownership.Current));
        }

        SendControlOut();
    }

    private void SendControlOut() {
        for (var start = 0; start < _controlOut.Count; start += MaxEntriesPerMessage) {
            var count = Math.Min(MaxEntriesPerMessage, _controlOut.Count - start);
            var writer = _session.Begin(EnemyControl);
            writer.WriteUShort(_sceneHash);
            writer.WriteByte((byte) count);
            for (var i = start; i < start + count; i++) {
                writer.WriteUInt(_controlOut[i].Id);
                writer.WriteUShort(_controlOut[i].Controller);
                writer.WriteUInt(_controlOut[i].Epoch);
            }

            _session.End();
        }
    }

    private readonly Action<SessionPlayer> _onLeft;

    /// <summary>
    /// Un jugador se fue: los enemigos que movía vuelven al dueño de la sala (hasta el siguiente reparto) y su traspaso
    /// guardado no vale. El servidor reutiliza los números: uno nuevo con el número del que se fue los heredaba.
    /// </summary>
    private void OnPlayerLeft(SessionPlayer player) {
        foreach (var enemy in _enemies) {
            if (enemy.Controller == player.Id) {
                enemy.Controller = 0;
            }

            if (enemy.PreviousController == player.Id) {
                enemy.PreviousController = 0;
            }

            if (enemy.HandoverFrom == player.Id) {
                enemy.Handover = null;
                enemy.HandoverReady = false;
                enemy.HandoverFrom = 0;
            }
        }
    }

    /// <summary>Avisa de que este PC tiene el enemigo que el dueño de la sala no tiene.</summary>
    private void AnnounceOrphan(Enemy enemy) {
        if (enemy.OrphanHolders == null) {
            Log.Info($"{enemy.Root.name}: el dueño de la sala no lo tiene; lo mueve uno de los que sí");
        }

        enemy.OrphanHolders ??= new HashSet<ushort>();
        enemy.OrphanHolders.Add(_session.LocalId);
        SendOrphan(enemy, 0, 0);
        StartOrphan(enemy);
    }

    /// <summary>El número de asignación solo importa con controlador (el aviso de que lo tiene va con 0).</summary>
    private void SendOrphan(Enemy enemy, ushort controller, uint epoch) {
        var writer = _session.Begin(EnemyOrphan);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(enemy.Id);
        writer.WriteUShort(controller);
        writer.WriteUInt(epoch);
        _session.End();
    }

    private void OnOrphan(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var controller = reader.ReadUShort();
        var epoch = reader.ReadUInt();
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var enemy)) {
            return;
        }

        if (controller != 0) {
            // Solo lo decide el que lo reparte. El número sigue la cuenta del dueño de la sala: quien reparte lo continúa
            // desde el más alto que conoce, no empieza de cero
            if (enemy.OrphanHolders != null && from.Id == OrphanAssigner(enemy)) {
                ApplyControl(enemy, controller, epoch, false);
            }

            return;
        }

        var announced = enemy.OrphanHolders != null && enemy.OrphanHolders.Contains(_session.LocalId);
        enemy.OrphanHolders ??= new HashSet<ushort>();
        enemy.OrphanHolders.Add(from.Id);
        // Este PC también lo tiene: lo dice, para que quien lo reparte cuente con él
        if (!announced && _session.CanSend && _session.OwnerOf(_scene) != _session.LocalId) {
            AnnounceOrphan(enemy);
        } else {
            StartOrphan(enemy);
        }
    }

    /// <summary>De los que lo tienen y están en la sala, el de número más bajo.</summary>
    private ushort OrphanAssigner(Enemy enemy) {
        ushort assigner = 0;
        foreach (var holder in enemy.OrphanHolders) {
            if ((holder == _session.LocalId || InScene(holder)) && (assigner == 0 || holder < assigner)) {
                assigner = holder;
            }
        }

        return assigner;
    }

    /// <summary>Mientras lo sigue moviendo el dueño (que no lo tiene), lo toma el que lo reparte, sin traspaso que esperar.</summary>
    private void StartOrphan(Enemy enemy) {
        var owner = _session.OwnerOf(_scene);
        var assigner = OrphanAssigner(enemy);
        if (assigner == 0 || enemy.OrphanHolders.Contains(ControllerOf(enemy, owner))) {
            return;
        }

        ApplyControl(enemy, assigner);
        if (assigner == _session.LocalId) {
            enemy.PreviousController = 0;
        }
    }

    private void OnControl(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var count = reader.ReadByte();
        // Cada entrada: id (4), controlador (2) y número de asignación (4)
        if (reader.Remaining < count * 10) {
            return;
        }

        for (var i = 0; i < count; i++) {
            var id = reader.ReadUInt();
            var controller = reader.ReadUShort();
            var epoch = reader.ReadUInt();
            // Solo lo decide el dueño de la sala
            if (sceneHash != _sceneHash || from.Id != _session.OwnerOf(_scene)) {
                continue;
            }

            if (!_byId.TryGetValue(id, out var enemy)) {
                // Aún no creado aquí: se aplica al crearse (si ya había uno pendiente, vale el más nuevo)
                var hasPending = _pendingControl.TryGetValue(id, out var pending);
                if ((hasPending && OwnershipEpoch.Compare(epoch, pending.Epoch) >= 0) ||
                    (!hasPending && _pendingControl.Count < 256)) {
                    _pendingControl[id] = (controller, epoch);
                }
            } else if (!enemy.Spawned || enemy.Health != null) {
                // Los creados en combate con vida también: el dueño los pasa a otro si quien los creó cae o pausa. Antes
                // se ignoraba aquí y el dueño ya los daba por movidos por este PC: quedaban como marionetas en los dos
                ApplyControl(enemy, controller, epoch, false);
            }
        }
    }

    /// <summary>
    /// Cambia quién mueve el enemigo. Si lo movía este PC, envía al nuevo cómo iba (estado y números de cada FSM) y pasa
    /// a ser marioneta; el nuevo lo sigue desde ahí en cuanto lo recibe.
    /// </summary>
    private void ApplyControl(Enemy enemy, ushort controller) => ApplyControl(enemy, controller, 0, true);

    /// <summary>
    /// Con <paramref name="decide"/>, este PC es quien reparte y estrena el número de asignación; si no, llega con
    /// <paramref name="epoch"/> de quien reparte y uno más viejo que el conocido se ignora.
    /// </summary>
    private void ApplyControl(Enemy enemy, ushort controller, uint epoch, bool decide) {
        var verdict = EpochVerdict.Newer;
        if (!decide) {
            verdict = enemy.Ownership.Observe(epoch);
            if (verdict == EpochVerdict.Stale) {
                Log.Info($"{enemy.Root?.name}: reparto con número {epoch}, pero ya se conocía el {enemy.Ownership.Current}: " +
                         "se ignora");
                return;
            }
        }

        // Un traspaso guardado que no es para este PC se tira también si el control no cambia según este PC (el que lo
        // envió ya se fue y aquí ya se daba por movido por el dueño): con 3 o más jugadores, uno viejo se usaba minutos
        // después en otro cambio
        if (controller != _session.LocalId) {
            enemy.Handover = null;
            enemy.HandoverReady = false;
        }

        var previous = ControllerOf(enemy, _session.OwnerOf(_scene));
        if (previous == controller) {
            // Número nuevo sin cambio de controlador según este PC: no se sabe cuál fue la asignación anterior
            if (verdict == EpochVerdict.Newer) {
                enemy.Ownership.ForgetPrevious();
            }

            return;
        }

        if (decide) {
            enemy.Ownership.Advance();
        }

        enemy.Controller = controller;
        enemy.PreviousController = previous;
        enemy.LastSwitch = Time.unscaledTime;
        // Cómo iba puede haber llegado ya (del anterior, antes que el aviso del dueño): se guarda si es para este PC
        if (controller != _session.LocalId) {
            enemy.Handover = null;
            enemy.HandoverReady = false;
        }
        if (previous == _session.LocalId && !enemy.Puppet && enemy.Health != null && !enemy.Health.isDead) {
            // El traspaso lleva el número de la asignación en la que este PC lo movía: la anterior a la que acaba de empezar
            SendHandover(enemy, enemy.Ownership.PreviousKnown, enemy.Ownership.Previous);
            SetPuppet(enemy, true);
            _released.Add(enemy);
        }
    }

    /// <summary>
    /// Este PC deja de mover un enemigo: lo que su lógica creó aquí y sigue enganchado a algo (sin vida propia y con padre)
    /// se quita, aquí y en los demás. Su lógica lo quitaba al acabar el ataque y ya no lo hará aquí, y la del PC que lo toma
    /// no lo tiene enganchado: los orbes que el Maestro de Almas hace girar (`Orb Spinner`, que los suelta con `DISSIPATE` a
    /// sus hijos) se quedaban girando para siempre si el anfitrión moría a mitad del giro, y en el siguiente eran 8 (issue
    /// #34). Lo que va suelto (un disparo en el aire) sigue con quien lo creó, como siempre.
    /// <para>Se hace después de recorrer los enemigos, no al soltarlo: quitar a mitad del recorrido movía la lista.</para>
    /// </summary>
    private void DissolveAttachedSpawns() {
        if (_released.Count == 0) {
            return;
        }

        for (var i = _enemies.Count - 1; i >= 0; i--) {
            if (i >= _enemies.Count) {
                continue;
            }

            var spawned = _enemies[i];
            if (!spawned.Spawned || spawned.Puppet || spawned.Creator == null || !_released.Contains(spawned.Creator) ||
                spawned.Health != null || spawned.Root == null || !spawned.Root.activeInHierarchy ||
                spawned.Transform == null || spawned.Transform.parent == null) {
                continue;
            }

            var creatorName = spawned.Creator.Root != null ? spawned.Creator.Root.name : "-";
            Log.Info($"{creatorName}: pasa a otro PC; se quita {spawned.Root.name}, que su lógica tenía enganchado");
            SendDespawn(spawned.Id);
            RemoveSpawned(spawned);
        }

        _released.Clear();
    }

    /// <summary>Enemigos que este PC acaba de soltar (ver <see cref="DissolveAttachedSpawns"/>).</summary>
    private readonly HashSet<Enemy> _released = new();

    /// <summary>
    /// Este jugador sale de la sala (cambia de sala, muere y reaparece en otra): aún dentro, deja dicho cómo iba cada
    /// enemigo que movía. Quien lo pase a mover lo sigue desde ahí en vez de empezar su lógica de nuevo (un jefe no
    /// repite su presentación).
    /// </summary>
    private void ReleaseAll() {
        if (_session == null || !_session.CanSend || _scene.Length == 0 || !OthersInScene()) {
            return;
        }

        foreach (var enemy in _enemies) {
            if (!enemy.Puppet && !enemy.Spawned && enemy.Root != null && enemy.Health != null && !enemy.Health.isDead) {
                SendHandover(enemy, enemy.Ownership.Known, enemy.Ownership.Current);
            }
        }
    }

    /// <summary>Cómo va el enemigo (estado y números de cada FSM) para el PC que pasa a moverlo; un mensaje por FSM.</summary>
    private void SendHandover(Enemy enemy, bool epochKnown, uint epoch) {
        if (!_session.CanSend || enemy.Fsms == null) {
            return;
        }

        ReleaseRoarLock(enemy);

        var fsmCount = Math.Min(enemy.Fsms.Length, byte.MaxValue);
        for (var i = 0; i < fsmCount; i++) {
            var fsm = enemy.Fsms[i];
            var writer = _session.Begin(EnemyHandover);
            writer.WriteUShort(_sceneHash);
            writer.WriteUInt(enemy.Id);
            writer.WriteByte((byte) i);
            writer.WriteByte((byte) fsmCount);
            writer.WriteBool(epochKnown);
            writer.WriteUInt(epoch);
            var stateIndex = fsm != null && fsm.Fsm.ActiveState != null ? Array.IndexOf(fsm.Fsm.States, fsm.Fsm.ActiveState) : -1;
            writer.WriteUShort(stateIndex < 0 ? ushort.MaxValue : (ushort) stateIndex);
            writer.WriteFloat(fsm != null ? WaitedInState(fsm.Fsm.ActiveState) : 0f);
            var variables = fsm != null ? fsm.FsmVariables : null;
            var ints = variables?.IntVariables;
            var intCount = ints == null ? 0 : Math.Min(ints.Length, MaxHandoverVars);
            writer.WriteByte((byte) intCount);
            for (var v = 0; v < intCount; v++) {
                writer.WriteInt(ints[v].Value);
            }

            var floats = variables?.FloatVariables;
            var floatCount = floats == null ? 0 : Math.Min(floats.Length, MaxHandoverVars);
            writer.WriteByte((byte) floatCount);
            for (var v = 0; v < floatCount; v++) {
                writer.WriteFloat(floats[v].Value);
            }

            var bools = variables?.BoolVariables;
            var boolCount = bools == null ? 0 : Math.Min(bools.Length, MaxHandoverVars);
            writer.WriteByte((byte) boolCount);
            for (var v = 0; v < boolCount; v++) {
                writer.WriteBool(bools[v].Value);
            }

            // Sus textos: el Señor Mantis de la segunda fase elige pared y guarda hacia dónde lanzar (`Shot Event`) antes
            // de llegar a ella; retomado entre medias, lanzaba con el texto de su lanzamiento anterior, a veces hacia
            // fuera de la arena desde la otra pared
            var strings = variables?.StringVariables;
            var stringCount = strings == null ? 0 : Math.Min(strings.Length, MaxHandoverVars);
            var objectTotal = variables?.GameObjectVariables == null ? 0
                : Math.Min(variables.GameObjectVariables.Length, MaxHandoverVars);
            // Lo que va detrás de los textos: objetos (hasta 5 bytes cada uno), física, aspecto, si estaba despierto y su
            // Walker. Un jefe con muchos textos pasaba del tamaño del mensaje y el envío fallaba dentro del cambio de sala
            var reserve = 1 + objectTotal * 5 + 1 + 13 + 7 + 14 + 8 + 2;
            writer.WriteByte((byte) stringCount);
            for (var v = 0; v < stringCount; v++) {
                // Uno demasiado largo no va (el otro PC deja el suyo): no son los que eligen lados ni ataques
                var value = strings[v].Value ?? string.Empty;
                var size = System.Text.Encoding.UTF8.GetByteCount(value);
                var fits = size <= MaxHandoverString && writer.Remaining - (size + 3) > reserve;
                writer.WriteBool(fits);
                if (fits) {
                    writer.WriteString(value);
                }
            }

            // Sus variables de objeto (el caballero al que sigue, él mismo...): las que guarda al despertar no las tiene
            // la marioneta, que no pasó por ahí
            var objects = variables?.GameObjectVariables;
            var objectCount = objects == null ? 0 : Math.Min(objects.Length, MaxHandoverVars);
            writer.WriteByte((byte) objectCount);
            for (var v = 0; v < objectCount; v++) {
                var reference = Reference(enemy, objects[v].Value);
                writer.WriteByte((byte) reference.Kind);
                if (reference.Kind is ObjectKind.Own or ObjectKind.Scene) {
                    writer.WriteUInt(reference.Path);
                }
            }

            // La física con la que iba (a mitad de un salto, su gravedad la pone el estado que ya pasó)
            var body = enemy.Body;
            writer.WriteBool(body != null);
            if (body != null) {
                writer.WriteFloat(body.velocity.x);
                writer.WriteFloat(body.velocity.y);
                writer.WriteFloat(body.gravityScale);
                // Tipo de cuerpo con el que iba (dormido, un jefe suele ser cinemático; despierto, no)
                writer.WriteByte((byte) (body.bodyType == RigidbodyType2D.Kinematic && enemy.Puppet
                    ? enemy.BodyType
                    : body.bodyType));
                writer.WriteBool(enemy.Puppet ? enemy.Simulated : body.simulated);
            }

            // Si está encendido, si se dibuja, si choca, si es invencible y cuánto daña (la marioneta del que lo recibe
            // los copia con retraso), y si su lógica ya lo soltó de su padre (ver MatchPrevious)
            writer.WriteBool(enemy.Root != null && enemy.Root.activeSelf);
            var now = enemy.Root != null ? Capture(enemy, 0) : default;
            var look = now.Extra;
            if (enemy.WaitingWake) {
                // La invulnerabilidad de la espera para despertar es de este PC: si iba, el que lo toma lo dejaba
                // invulnerable para siempre (allí no espera y nunca la quita)
                look = (byte) (enemy.WasInvincible ? look | InvincibleFlag : look & ~InvincibleFlag);
            }

            writer.WriteByte(look);
            writer.WriteBool(now.FacingRight);
            // El daño de verdad, no el 0 de la espera (ver Capture): el que lo toma lo dejaba sin dañar para siempre
            writer.WriteByte(enemy.WaitingWake && enemy.Damage != null
                ? (byte) Mathf.Clamp(enemy.Damage.damageDealt, 0, 255)
                : now.Damage);
            writer.WriteBool(enemy.Root != null && enemy.Transform.parent == null);
            // Si ya despertó: el que lo toma a mitad del combate no apunta su estado de ahora como el de dormido (si no, su
            // siguiente cambio de estado esperaba a todos y el jefe se paraba invulnerable)
            writer.WriteBool(enemy.Awake);
            // Si este PC retenía su despertar (esperando a que llegaran todos): a qué estado iba (+1; 0 si no). El que lo
            // toma sigue esperando con él; si no, el jefe se quedaba dormido hasta que alguien volviera a entrar en su zona
            var heldWake = (ushort) 0;
            if (enemy.WaitingWake && i == enemy.WakeFsm && enemy.HeldWake != null && fsm != null) {
                var held = Array.IndexOf(fsm.Fsm.States, enemy.HeldWake);
                if (held >= 0) {
                    heldWake = (ushort) (held + 1);
                }
            }

            writer.WriteUShort(heldWake);
            WriteWalker(writer, enemy);
            // Su etiqueta: la cambia su lógica solo en el PC que lo mueve, y otro enemigo puede buscarlo por ella (ver
            // HandoverFsm.Tag)
            writer.WriteString(enemy.Root != null ? enemy.Root.tag : string.Empty);
            writer.WriteBool(enemy.Collider != null && enemy.Collider.isTrigger);
            // Sus vectores, al final y solo los que caben: la aguja de Hornet guarda en `Return Vector` adónde vuelve al
            // lanzarse. Sin él, el que la tomaba a mitad del vuelo la mandaba al sitio de un lanzamiento anterior
            var vectors = variables?.Vector3Variables;
            var vectorCount = vectors == null ? 0
                : Math.Min(Math.Min(vectors.Length, MaxHandoverVars), Math.Max(0, (writer.Remaining - 1) / 12));
            writer.WriteByte((byte) vectorCount);
            for (var v = 0; v < vectorCount; v++) {
                var value = vectors[v].Value;
                writer.WriteFloat(value.x);
                writer.WriteFloat(value.y);
                writer.WriteFloat(value.z);
            }

            _session.End();
        }
    }

    private void OnHandover(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var index = reader.ReadByte();
        var count = reader.ReadByte();
        var epochKnown = reader.ReadBool();
        var epoch = reader.ReadUInt();
        var state = reader.ReadUShort();
        var waited = reader.ReadFloat();
        var ints = new int[reader.ReadByte()];
        for (var v = 0; v < ints.Length; v++) {
            ints[v] = reader.ReadInt();
        }

        var floats = new float[reader.ReadByte()];
        for (var v = 0; v < floats.Length; v++) {
            floats[v] = reader.ReadFloat();
        }

        var bools = new bool[reader.ReadByte()];
        for (var v = 0; v < bools.Length; v++) {
            bools[v] = reader.ReadBool();
        }

        var strings = new string[reader.ReadByte()];
        for (var v = 0; v < strings.Length; v++) {
            strings[v] = reader.ReadBool() ? reader.ReadString(MaxHandoverString) : null;
        }

        var objects = new ObjectRef[reader.ReadByte()];
        for (var v = 0; v < objects.Length; v++) {
            objects[v].Kind = (ObjectKind) reader.ReadByte();
            if (objects[v].Kind is ObjectKind.Own or ObjectKind.Scene) {
                objects[v].Path = reader.ReadUInt();
            }
        }

        var hasBody = reader.ReadBool();
        var velocity = Vector2.zero;
        var gravity = 0f;
        var bodyType = RigidbodyType2D.Dynamic;
        var simulated = true;
        if (hasBody) {
            velocity = new Vector2(reader.ReadFloat(), reader.ReadFloat());
            gravity = reader.ReadFloat();
            bodyType = (RigidbodyType2D) reader.ReadByte();
            simulated = reader.ReadBool();
        }

        var active = reader.ReadBool();
        var look = reader.ReadByte();
        var facingRight = reader.ReadBool();
        var damage = reader.ReadByte();
        var detached = reader.ReadBool();
        var awake = reader.ReadBool();
        var heldWake = reader.ReadUShort();
        var walker = ReadWalker(reader);
        var tag = reader.ReadString(MaxHandoverString);
        var trigger = reader.ReadBool();
        var vectors = new Vector3[Math.Min((int) reader.ReadByte(), MaxHandoverVars)];
        for (var v = 0; v < vectors.Length; v++) {
            vectors[v] = new Vector3(reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());
        }

        // También uno que aún no es marioneta porque este PC acaba de entrar en la sala (se toma igual, ver Update)
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var enemy) || index >= count ||
            !enemy.Puppet && Time.unscaledTime - enemy.ScannedAt > PuppetDelay + 1f) {
            return;
        }

        // Uno nuevo (su primer mensaje u otro remitente) empieza de cero: si no, se mezclaba con lo que quedaba del
        // anterior y valía como completo antes de llegar entero
        if (enemy.Handover == null || enemy.Handover.Length != count || index == 0 || from.Id != enemy.HandoverFrom ||
            epochKnown != enemy.HandoverEpochKnown || epoch != enemy.HandoverEpoch) {
            enemy.Handover = new HandoverFsm[count];
            enemy.HandoverReady = false;
            enemy.HandoverFrom = from.Id;
            enemy.HandoverLeft = false;
            enemy.HandoverEpochKnown = epochKnown;
            enemy.HandoverEpoch = epoch;
            enemy.HandoverAt = Time.unscaledTime;
        }

        enemy.Handover[index] = new HandoverFsm {
            State = state, Ints = ints, Floats = floats, Bools = bools, Strings = strings, Objects = objects, HasBody = hasBody, Velocity = velocity, Gravity = gravity,
            BodyType = bodyType, Simulated = simulated, Active = active, Look = look, FacingRight = facingRight, Damage = damage, Detached = detached, Waited = waited,
            Awake = awake, HeldWake = heldWake, Walker = walker, Tag = tag, Trigger = trigger, Vectors = vectors
        };
        if (index == count - 1) {
            enemy.HandoverReady = true;
        }
    }

    /// <summary>
    /// Este PC pasa a mover el enemigo: su lógica vuelve a funcionar (empieza de nuevo, con este caballero como objetivo)
    /// y se pone donde la dejó el anterior: el mismo estado y los mismos números en cada FSM.
    /// </summary>
    private void TakeOver(Enemy enemy) {
        _takingOver = true;
        try {
            TakeOverUnguarded(enemy);
        } finally {
            _takingOver = false;
        }

        ApplyPendingEvents(enemy);
        ApplyPendingHits(enemy);
        RefireWakeRegions(enemy, Time.unscaledTime, true);
        RefireEnterZones(enemy);
    }

    /// <summary>Los avisos reenviados que llegaron mientras este PC esperaba a tomarlo: ahora los atiende su lógica.</summary>
    private void ApplyPendingEvents(Enemy enemy) {
        if (enemy.PendingEvents == null || enemy.Puppet) {
            return;
        }

        var pending = enemy.PendingEvents;
        enemy.PendingEvents = null;
        var now = Time.unscaledTime;
        foreach (var (fsmIndex, eventName, at, fromId) in pending) {
            if (now - at > PendingEventSeconds || enemy.Fsms == null || fsmIndex >= enemy.Fsms.Length ||
                enemy.Fsms[fsmIndex] == null) {
                continue;
            }

            Log.Info($"{enemy.Root.name}/{enemy.Fsms[fsmIndex].FsmName}: {eventName} llegó mientras se tomaba, se atiende ahora");
            if (eventName == RemoteDamageEvent) {
                // Un golpe a distancia no es un evento de verdad del FSM: se aplica como al llegar (antes se mandaba el
                // nombre interno tal cual y el golpe al cristal clavado se perdía si llegaba durante un traspaso)
                if (_session.TryGetPlayer(fromId, out var hitter)) {
                    ApplyRemoteDamage(enemy, enemy.Fsms[fsmIndex], hitter);
                }

                continue;
            }

            enemy.Fsms[fsmIndex].SendEvent(eventName);
        }
    }

    private void TakeOverUnguarded(Enemy enemy) {
        var handover = enemy.Handover;
        enemy.Handover = null;
        enemy.HandoverReady = false;
        if (handover != null && Array.Exists(handover, h => h is { Awake: true })) {
            enemy.Awake = true;
        }

        if (handover is { Length: > 0 } && handover[0]?.Walker is { } walkerData) {
            ApplyWalker(enemy, walkerData);
        }


        MatchPrevious(enemy, handover);
        SetPuppet(enemy, false);
        ResetBeams(enemy);
        ResumeHeldWake(enemy, handover);
        enemy.SendFull = true;
        if (enemy.Body != null) {
            enemy.Body.velocity = Vector2.zero;
        }

        if (handover == null || enemy.Fsms == null) {
            // El `Climber` solo pone su velocidad al echar a andar y al girar: con la velocidad a 0 se quedaba quieto
            RestartWalkers(enemy);
            return;
        }

        PrepareUnstarted(enemy);
        LaunchPendingOnTakeOver(enemy);
        // El cuerpo como lo tenía el PC que lo movía, antes de seguir su lógica: si al seguir encadena otro estado en este
        // mismo frame, lo que ese estado pone al entrar manda. El Vaso Puro retomado en `Idle` pasaba al momento a
        // `Tele Out`, que lo deja cinemático y sin cajas, y después se le ponía el cuerpo dinámico del traspaso: caía a
        // través del suelo y reaparecía debajo (issue #36)
        var last = handover[handover.Length - 1];
        var restoreBody = enemy.Body != null && last != null && last.HasBody;
        if (restoreBody) {
            enemy.Body.bodyType = last.BodyType;
            enemy.Body.simulated = last.Simulated;
            enemy.Body.gravityScale = last.Gravity;
            enemy.Body.velocity = last.Velocity;
        }

        var moved = false;
        // Lo que siguió moviéndose allí desde que mandó el traspaso (sale de la sala y lo sigue moviendo hasta cargar la
        // otra): un desplazamiento propio sigue desde ahí, no desde cuando lo mandó
        var since = Mathf.Max(0f, Time.unscaledTime - enemy.HandoverAt);
        for (var i = 0; i < handover.Length && i < enemy.Fsms.Length; i++) {
            var data = handover[i];
            var fsm = enemy.Fsms[i];
            if (data == null || fsm == null) {
                continue;
            }

            var variables = fsm.FsmVariables;
            for (var v = 0; v < data.Ints.Length && v < variables.IntVariables.Length; v++) {
                variables.IntVariables[v].Value = data.Ints[v];
            }

            for (var v = 0; v < data.Floats.Length && v < variables.FloatVariables.Length; v++) {
                variables.FloatVariables[v].Value = data.Floats[v];
            }

            for (var v = 0; v < data.Bools.Length && v < variables.BoolVariables.Length; v++) {
                variables.BoolVariables[v].Value = data.Bools[v];
            }

            for (var v = 0; v < data.Strings.Length && v < variables.StringVariables.Length; v++) {
                var variable = variables.StringVariables[v];
                if (data.Strings[v] == null) {
                    continue;
                }

                if (TestMode && variable.Value != data.Strings[v]) {
                    Log.Info($"[TEST] {enemy.Root.name}/{fsm.FsmName}: al retomarlo {variable.Name} pasa de " +
                             $"'{variable.Value}' a '{data.Strings[v]}'");
                }

                variable.Value = data.Strings[v];
            }

            for (var v = 0; data.Vectors != null && v < data.Vectors.Length && v < variables.Vector3Variables.Length; v++) {
                variables.Vector3Variables[v].Value = data.Vectors[v];
            }

            // Solo las vacías aquí: las que ya apuntan a algo las preparó su propia lógica en este PC
            for (var v = 0; v < data.Objects.Length && v < variables.GameObjectVariables.Length; v++) {
                var variable = variables.GameObjectVariables[v];
                if (variable.Value == null && data.Objects[v].Kind != ObjectKind.None) {
                    variable.Value = Resolve(enemy, data.Objects[v]);
                    // Lo que su lógica creó allí (no está en esta sala): se crea aquí como lo crea ella
                    if (variable.Value == null && data.Objects[v].Kind == ObjectKind.Scene) {
                        variable.Value = RecreateStored(fsm, variable.Name);
                    }
                }
            }

            var states = fsm.Fsm.States;
            // Una ráfaga de rayos se retoma siempre entera, también si su lógica se quedó parada aquí en ese mismo estado
            var burst = data.State < states.Length ? BurstTarget(enemy, states[data.State]) : null;
            if (data.State < states.Length && (burst != null || fsm.Fsm.ActiveState != states[data.State])) {
                // Lo que crea ese estado al entrar ya lo creó el PC que lo movía (sus disparos siguen en el aire): si se
                // repetía, el enemigo atacaba dos veces cada vez que cambiaba de PC a mitad de un ataque
                MuteSpawns(states[data.State]);
                MuteSiblingWrites(enemy, handover, states[data.State]);
                if (burst != null) {
                    ShiftBurst(states[data.State], data.Waited);
                }

                var before = enemy.Transform.position;
                try {
                    FillStartLookups(enemy, fsm);
                    MarkStarted(fsm);
                    fsm.Fsm.SetState(states[data.State].Name);
                    if (burst != null) {
                        ResumeBurst(fsm, states[data.State], burst, data.Waited);
                    }

                    ResumeOwnTween(enemy, fsm.Fsm.ActiveState, data.Waited + since, before);
                } catch (Exception e) {
                    // A medias en ese estado podría quedarse parado: vuelve al principio de su lógica
                    Log.Warn($"No se pudo seguir {enemy.Root.name}/{fsm.FsmName} desde {states[data.State].Name} " +
                             $"({e.GetType().Name} en {FirstFrame(e)}): empieza de nuevo");
                    try {
                        fsm.Fsm.SetState(fsm.Fsm.StartState);
                    } catch (Exception again) {
                        Log.Warn($"{enemy.Root.name}/{fsm.FsmName} tampoco pudo empezar de nuevo ({again.GetType().Name} en " +
                                 $"{FirstFrame(again)})");
                    }
                } finally {
                    UnmuteSpawns();
                }

                // La espera de ese estado sigue por donde iba allí (si no, cada cambio de PC la empezaba de cero)
                KeepWaited(fsm.Fsm.ActiveState, data.Waited);
                moved |= fsm.Fsm.ActiveState != states[data.State];
            } else if (data.State < states.Length) {
                // Ya estaba en ese estado (parado desde que pasó a marioneta): su espera también sigue como allí y no
                // desde que se paró, aunque los dos PCs lo tengan en el mismo estado (la espera del Rey Vengamosca)
                KeepWaited(fsm.Fsm.ActiveState, data.Waited);
                RestartAnimationWaits(enemy, fsm.Fsm.ActiveState);
                RestartOwnTween(enemy, fsm, data.Waited + since);
            }

            RestoreAnimationCallback(enemy, fsm);
        }

        if (restoreBody) {
            // Sigue en el estado del traspaso: otra vez como allí, porque volver a entrar en él repite lo que hace al entrar
            // (el impulso de un salto), y a media acción el cuerpo ya no iba así
            if (!moved) {
                enemy.Body.bodyType = last.BodyType;
                enemy.Body.simulated = last.Simulated;
                enemy.Body.gravityScale = last.Gravity;
                enemy.Body.velocity = last.Velocity;
            }

            // Despierto: un cuerpo dormido no da choques que siguen ("OnCollisionStay2D"), y hay estados que solo salen
            // con ellos (el salto del Saltarín gigante acaba al tocar el suelo): si se retomaba ya apoyado, no salía nunca
            enemy.Body.WakeUp();
        }

        if (last != null && enemy.Collider != null && enemy.Collider.isTrigger != last.Trigger) {
            Log.Info($"{enemy.Root.name}: al retomarlo su caja {(last.Trigger ? "atraviesa" : "deja de atravesar")} el suelo como en el otro PC");
            enemy.Collider.isTrigger = last.Trigger;
        }

        if (last != null && !string.IsNullOrEmpty(last.Tag) && enemy.Root != null) {
            try {
                if (!enemy.Root.CompareTag(last.Tag)) {
                    enemy.Root.tag = last.Tag;
                }
            } catch (UnityException e) {
                Log.Warn($"{enemy.Root.name}: no se pudo poner su etiqueta '{last.Tag}' al retomarlo ({e.Message})");
            }
        }

        RestartWalkers(enemy);

        RefreshZoneFlags(enemy);
        var first = handover.Length > 0 && enemy.Fsms.Length > 0 && enemy.Fsms[0] != null ? enemy.Fsms[0].ActiveStateName : "-";
        Log.Info($"{enemy.Root.name}: lo mueve este PC, sigue desde {first}");
    }

    /// <summary>
    /// Al retomarlo, como lo tenía el PC que lo movía: encendido o apagado, si se dibuja, si choca, si es invencible,
    /// cuánto daña y si cuelga de su padre (abajo). La marioneta copia todo eso (salvo el padre) de lo que llega, con el
    /// retraso de dibujo, y la lógica del enemigo solo lo cambia al pasar por ciertos estados. El enemigo de una jaula
    /// del Coliseo lo enciende en cada PC su jaula al abrirse y justo después la marioneta lo volvía a apagar con un
    /// estado de antes de salir; si este PC lo retomaba en ese momento (el caballero de aquí estaba junto a la jaula), se
    /// quedaba apagado como enemigo real: nadie lo volvía a encender, el otro PC copiaba "apagado" y la oleada esperaba
    /// para siempre a un enemigo vivo e invisible. Igual con su caja: el Electric Mage solo la enciende al despertar, y
    /// retomado justo entonces se quedaba sin ella (imposible de golpear).
    /// Se hace antes de devolverle su lógica (al encenderlo con ella parada sigue donde estaba, no empieza de nuevo).
    /// </summary>
    private static void MatchPrevious(Enemy enemy, HandoverFsm[] handover) {
        if (enemy.Root == null) {
            return;
        }

        bool active, facingRight;
        byte look, damage;
        var data = handover != null ? Array.Find(handover, entry => entry != null) : null;
        if (data != null) {
            active = data.Active;
            look = data.Look;
            damage = data.Damage;
            facingRight = data.FacingRight;
        } else if (enemy.Buffer.TryGetNewest(out var newest)) {
            // Sin cómo iba (el anterior ya no está o tardó): lo último que se supo de él
            active = newest.Visible;
            look = newest.Extra;
            damage = newest.Damage;
            facingRight = newest.FacingRight;
        } else {
            return;
        }

        // Mirando y volteado como allí, no como lo dibujaba con retraso la marioneta (ver HandoverFsm.FacingRight)
        var scale = enemy.Transform.localScale;
        var flippedY = (look & FlippedYFlag) != 0;
        if ((scale.x < 0f) != facingRight || (scale.y < 0f) != flippedY) {
            Log.Info($"{enemy.Root.name}: al retomarlo mira {(facingRight ? "a la derecha" : "a la izquierda")} como en el otro PC");
            scale.x = facingRight ? -Mathf.Abs(scale.x) : Mathf.Abs(scale.x);
            scale.y = flippedY ? -Mathf.Abs(scale.y) : Mathf.Abs(scale.y);
            enemy.Transform.localScale = scale;
        }

        if (enemy.Root.activeSelf != active) {
            Log.Info($"{enemy.Root.name}: al retomarlo se {(active ? "enciende" : "apaga")} como lo tenía el otro PC");
            enemy.Root.SetActive(active);
        }

        var shown = (look & ShownFlag) != 0;
        if (enemy.Renderer != null && enemy.Renderer.enabled != shown) {
            enemy.Renderer.enabled = shown;
        }

        var solid = (look & SolidFlag) != 0;
        if (enemy.Collider != null && enemy.Collider.enabled != solid) {
            Log.Info($"{enemy.Root.name}: al retomarlo {(solid ? "recupera" : "pierde")} su caja como la tenía el otro PC");
            enemy.Collider.enabled = solid;
        }

        if (enemy.Health != null) {
            enemy.Health.IsInvincible = (look & InvincibleFlag) != 0;
            enemy.Health.InvincibleFromDirection = look >> 4;
        }

        if (enemy.Damage != null) {
            enemy.Damage.damageDealt = FriendlyDamage(enemy, damage);
        }

        // Los Mage del Coliseo cuelgan de su oleada hasta despertar, que los suelta; luego se teletransportan con
        // posiciones locales. Retomado tras despertar en otro PC, aquí seguía colgado y se teletransportaba lejos de la
        // arena (detrás de la pared, donde nadie lo alcanzaba: la oleada 46 de Oro esperaba para siempre)
        if (data != null && data.Detached && enemy.Transform.parent != null) {
            Log.Info($"{enemy.Root.name}: al retomarlo se suelta de {enemy.Transform.parent.name} como en el otro PC");
            enemy.Transform.SetParent(null, true);
        }
    }

    /// <summary>
    /// Un jefe que aún duerme despierta cuando el caballero entra en su zona de alerta, y solo al entrar. Si el caballero
    /// de este PC entró mientras el jefe era aquí una marioneta (su lógica parada no oyó nada) y luego pasa a moverlo este
    /// PC, ya está dentro y no vuelve a entrar: el Mawlek se quedaba dormido para siempre con los dos debajo, invisible y
    /// golpeando (issue #34). Mientras siga dormido aquí con el caballero dentro, se le vuelve a avisar de la entrada
    /// (como mucho cada <see cref="AlertRefireSeconds"/>).
    /// </summary>
    private static void RefireAlertZone(Enemy enemy, float now) {
        if (enemy.Awake || enemy.WaitingWake || enemy.Puppet || enemy.DormantState == null || enemy.Root == null ||
            enemy.Fsms == null || enemy.WakeFsm >= enemy.Fsms.Length || enemy.Fsms[enemy.WakeFsm] == null ||
            enemy.Fsms[enemy.WakeFsm].ActiveStateName != enemy.DormantState || now - enemy.AlertRefiredAt < AlertRefireSeconds) {
            return;
        }

        var hero = Knight.Instance;
        var heroCollider = hero != null ? hero.GetComponent<Collider2D>() : null;
        var zone = AlertZone(enemy);
        if (heroCollider == null || zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy ||
            !zone.IsTouching(heroCollider)) {
            return;
        }

        // Apagar y encender la caja: en el siguiente paso de la física el juego vuelve a avisar de que el caballero entró
        enemy.AlertRefiredAt = now;
        zone.enabled = false;
        zone.enabled = true;
        Log.Info($"{enemy.Root.name}: sigue dormido con el caballero de aquí dentro de su zona de alerta; se le vuelve a avisar");
    }

    /// <summary>
    /// Un enemigo de este PC esperando a tocar algo (en el aire de un salto: el Saltarín gigante solo sale de "In Air" con
    /// el choque contra el suelo o una pared) con su cuerpo dormido: los cuerpos dormidos no dan los choques que siguen y
    /// se quedaba quieto para siempre. Se despierta; con el siguiente paso de la física llega el choque.
    /// </summary>
    private static void WakeLandingBody(Enemy enemy) {
        var body = enemy.Body;
        if (enemy.Puppet || body == null || enemy.Health == null || enemy.Health.isDead || enemy.Root == null ||
            !enemy.Root.activeInHierarchy || body.bodyType != RigidbodyType2D.Dynamic || !body.simulated ||
            !body.IsSleeping() || enemy.Fsms == null) {
            return;
        }

        foreach (var fsm in enemy.Fsms) {
            var state = fsm != null && fsm.enabled ? fsm.Fsm.ActiveState : null;
            if (state == null || !Array.Exists(state.Actions, a => a is HutongGames.PlayMaker.Actions.CheckCollisionSide ||
                                                                 a is HutongGames.PlayMaker.Actions.CheckCollisionSideEnter)) {
                continue;
            }

            body.WakeUp();
            if (!enemy.BodyWakeLogged) {
                enemy.BodyWakeLogged = true;
                Log.Info($"{enemy.Root.name}: quieto esperando un choque ({fsm.FsmName}: {state.Name}) con el cuerpo dormido; " +
                         "se despierta");
            }

            return;
        }
    }

    /// <summary>
    /// Los enemigos comunes que el juego despierta con una zona (<c>EnemyWakeRegion</c>, que manda <c>WAKE</c> al entrar el
    /// caballero y <c>SLEEP</c> al salir; los Saltarines del Borde del Reino) tienen el mismo problema que
    /// <see cref="RefireAlertZone"/>: si el caballero de este PC entró mientras aquí era marioneta, su lógica no lo oyó, y al
    /// pasar a moverlo este PC (en cuanto le pega o se acerca) sigue dormido para siempre aunque lo golpeen (issue #35). Si
    /// su lógica espera ese aviso en el estado en que está y el caballero ya está dentro, se le vuelve a dar entrando de
    /// nuevo en la zona. Con <paramref name="now"/> recién tomado (<paramref name="force"/>) no se espera al intervalo.
    /// </summary>
    private void RefireWakeRegions(Enemy enemy, float now, bool force) {
        if (enemy.Puppet || enemy.Root == null || enemy.Health == null || enemy.Health.isDead ||
            !force && now - enemy.WakeRefiredAt < AlertRefireSeconds) {
            return;
        }

        enemy.WakeRefiredAt = now;
        enemy.WakeRegions ??= FindWakeRegions(enemy);
        if (enemy.WakeRegions.Count == 0) {
            return;
        }

        var hero = Knight.Instance;
        var heroCollider = hero != null ? hero.GetComponent<Collider2D>() : null;
        if (heroCollider == null) {
            return;
        }

        foreach (var region in enemy.WakeRegions) {
            if (region == null || region.fsm == null || !region.fsm.enabled || string.IsNullOrEmpty(region.enterEvent)) {
                continue;
            }

            // Solo si el estado de ahora atiende el aviso (dormido): despierto, otro WAKE no le hace nada
            var state = region.fsm.Fsm.ActiveState;
            if (state == null || !Array.Exists(state.Transitions, t => t.EventName == region.enterEvent)) {
                continue;
            }

            var zone = region.GetComponent<Collider2D>();
            if (zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy || !zone.IsTouching(heroCollider)) {
                continue;
            }

            // Apagar y encender la caja: en el siguiente paso de la física el juego vuelve a avisar de que el caballero entró
            zone.enabled = false;
            zone.enabled = true;
            if (!enemy.WakeRefireLogged) {
                enemy.WakeRefireLogged = true;
                Log.Info($"{enemy.Root.name}: dormido ({region.fsm.FsmName}: {state.Name}) con el caballero de aquí dentro de " +
                         "su zona de despertar; se le vuelve a avisar");
            }
        }
    }

    /// <summary>
    /// Al pasar a moverlo este PC, sus zonas con FSM (hijos con caja que atraviesa) que esperan a que entre el caballero
    /// y ya lo tienen dentro: entró mientras aquí era marioneta y no lo oyeron. El Husk Glotón de las casas de la Ciudad
    /// mira con su «Attack Range» si ve al caballero solo desde que entra en ella: retomado con el caballero ya dentro, se
    /// quedaba quieto mientras le pegaban (issue #35). Se le vuelve a dar la entrada, como en
    /// <see cref="RefireWakeRegions"/>.
    /// </summary>
    private static void RefireEnterZones(Enemy enemy) {
        if (enemy.Puppet || enemy.Fsms == null || enemy.Root == null) {
            return;
        }

        var hero = Knight.Instance;
        var heroCollider = hero != null ? hero.GetComponent<Collider2D>() : null;
        if (heroCollider == null) {
            return;
        }

        foreach (var fsm in enemy.Fsms) {
            // Solo zonas hijas: la caja del propio enemigo es su cuerpo
            if (fsm == null || fsm.gameObject == enemy.Root || !fsm.enabled || fsm.Fsm.ActiveState == null) {
                continue;
            }

            var zone = fsm.GetComponent<Collider2D>();
            if (zone == null || !zone.isTrigger || !zone.enabled || !zone.gameObject.activeInHierarchy) {
                continue;
            }

            var waitsEnter = Array.Exists(fsm.Fsm.ActiveState.Actions, action =>
                action is HutongGames.PlayMaker.Actions.Trigger2dEvent { Enabled: true } trigger &&
                trigger.trigger == PlayMakerUnity2d.Trigger2DType.OnTriggerEnter2D ||
                action is HutongGames.PlayMaker.Actions.SendTrigger2DEventByName { Enabled: true } send &&
                send.trigger == PlayMakerUnity2d.Trigger2DType.OnTriggerEnter2D);
            if (!waitsEnter || !zone.IsTouching(heroCollider)) {
                continue;
            }

            zone.enabled = false;
            zone.enabled = true;
            Log.Info($"{enemy.Root.name}/{fsm.FsmName}: al retomarlo el caballero ya estaba dentro ({fsm.ActiveStateName}); " +
                     "se le vuelve a avisar");
        }
    }

    /// <summary>Veces que se buscan (una por segundo) las zonas de un enemigo cuya lógica aún no ha arrancado.</summary>
    private const int MaxPartnerZoneTries = 10;

    /// <summary>Una zona que avisa a una lógica del enemigo con un evento cuando entra un caballero.</summary>
    private sealed class PartnerZone {
        public Collider2D Collider;
        public PlayMakerFSM Target;
        public string EnterEvent;
    }

    /// <summary>
    /// El PC que mueve un enemigo solo oye a su propio caballero en las zonas que lo despiertan: a los demás no los tiene,
    /// solo dibuja sus avatares. La Madre Gruz solo deja de ser invencible (`Invincible` → HERO ENTER → `Sleep`) cuando entra
    /// un caballero en su «Battle Range»: si la movía un jugador que no estaba dentro, o que ya estaba dentro al pasarle el
    /// enemigo (Unity no repite la entrada de un contacto que ya había), los golpes y pogos de los que sí estaban dentro no le
    /// hacían nada, y dormida tapaba el paso (reporte de Discord con 3 jugadores, 0.55.0). Aquí, si la lógica espera ese
    /// evento y hay un caballero dentro de la zona (el de este PC o el avatar de un compañero de pie), se le da.
    /// </summary>
    private void WakeForPartners(Enemy enemy, float now) {
        if (enemy.Puppet || enemy.Root == null || enemy.Health == null || enemy.Health.isDead || enemy.Fsms == null ||
            now < enemy.PartnerZoneCheckAt) {
            return;
        }

        enemy.PartnerZoneCheckAt = now + 1f;
        // Con el enemigo aún apagado (el de una oleada que no ha llegado), sus zonas no saben a quién avisan: buscadas
        // entonces quedaban vacías para siempre, y los Mage Blob de la oleada 23 de Oro no salían nunca
        if (!enemy.Root.activeInHierarchy) {
            return;
        }

        if (enemy.PartnerZones == null || enemy.PartnerZonesPending && enemy.PartnerZoneTries < MaxPartnerZoneTries) {
            enemy.PartnerZoneTries++;
            enemy.PartnerZones = FindPartnerZones(enemy, out enemy.PartnerZonesPending);
        }

        foreach (var zone in enemy.PartnerZones) {
            if (zone.Collider == null || !zone.Collider.enabled || !zone.Collider.gameObject.activeInHierarchy ||
                zone.Target == null || !zone.Target.enabled || zone.Target.Fsm.ActiveState is not { } state ||
                !Array.Exists(state.Transitions, transition => transition.EventName == zone.EnterEvent)) {
                continue;
            }

            var who = KnightInside(zone.Collider);
            if (who == null) {
                continue;
            }

            if (!enemy.PartnerZoneLogged) {
                enemy.PartnerZoneLogged = true;
                Log.Info($"{enemy.Root.name}/{zone.Target.FsmName}: en {state.Name} con {who} dentro de " +
                         $"{zone.Collider.name}; se le da {zone.EnterEvent}");
            }

            zone.Target.SendEvent(zone.EnterEvent);
        }
    }

    /// <summary>Quién está dentro de la zona: el caballero de este PC o un compañero de pie de la sala (null: nadie).</summary>
    private string KnightInside(Collider2D zone) {
        var hero = Knight.Instance;
        if (hero != null && TouchesKnight(zone, hero.transform.position)) {
            return "el caballero de este PC";
        }

        if (_session == null || _players == null) {
            return null;
        }

        foreach (var player in _session.Players) {
            if (player.IsLocal || player.Scene != _scene || Features.PartyState.IsDown(player.Id) ||
                !_players.TryGetAvatarPosition(player.Id, out var position)) {
                continue;
            }

            if (TouchesKnight(zone, position)) {
                return player.Name;
            }
        }

        return null;
    }

    /// <summary>Si la zona toca a un caballero en esa posición: su centro o sus pies (la caja del caballero cuelga del centro).</summary>
    private static bool TouchesKnight(Collider2D zone, Vector3 position) =>
        zone.OverlapPoint(position) || zone.OverlapPoint(position + Vector3.down * 0.6f);

    /// <summary>
    /// Zonas que avisan a la lógica del enemigo al entrar alguien: las <c>EnemyWakeRegion</c> del juego y las FSM hijas
    /// con caja que, al entrar algo, envían un evento a otro objeto del enemigo (el «Battle Range» de la Madre Gruz,
    /// <c>SendTrigger2DEventByName</c>).
    /// </summary>
    /// <param name="pending">Alguna zona aún no sabe a quién avisa (su lógica no ha arrancado): hay que volver a buscar.</param>
    private List<PartnerZone> FindPartnerZones(Enemy enemy, out bool pending) {
        pending = false;
        var zones = new List<PartnerZone>();
        enemy.WakeRegions ??= FindWakeRegions(enemy);
        foreach (var region in enemy.WakeRegions) {
            var collider = region != null ? region.GetComponent<Collider2D>() : null;
            if (collider != null && region.fsm != null && !string.IsNullOrEmpty(region.enterEvent)) {
                zones.Add(new PartnerZone { Collider = collider, Target = region.fsm, EnterEvent = region.enterEvent });
            }
        }

        foreach (var fsm in enemy.Fsms) {
            if (fsm == null || fsm.gameObject == enemy.Root) {
                continue;
            }

            var collider = fsm.GetComponent<Collider2D>();
            if (collider == null || !collider.isTrigger) {
                continue;
            }

            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is not HutongGames.PlayMaker.Actions.SendTrigger2DEventByName send ||
                        send.trigger != PlayMakerUnity2d.Trigger2DType.OnTriggerEnter2D || send.sendEvent == null ||
                        string.IsNullOrEmpty(send.sendEvent.Value) ||
                        send.eventTarget?.target != HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject) {
                        continue;
                    }

                    var target = send.eventTarget.gameObject.OwnerOption == HutongGames.PlayMaker.OwnerDefaultOption.UseOwner
                        ? fsm.gameObject
                        : send.eventTarget.gameObject.GameObject.Value;
                    if (target == null) {
                        pending = true;
                        continue;
                    }

                    foreach (var other in enemy.Fsms) {
                        if (other != null && other.gameObject == target &&
                            !zones.Exists(zone => zone.Target == other && zone.Collider == collider)) {
                            zones.Add(new PartnerZone { Collider = collider, Target = other, EnterEvent = send.sendEvent.Value });
                        }
                    }
                }
            }
        }

        return zones;
    }

    private EnemyWakeRegion[] _wakeRegionCache;

    /// <summary>Las zonas de despertar de la sala que avisan a la lógica de ese enemigo (la suya o la de un hijo).</summary>
    private List<EnemyWakeRegion> FindWakeRegions(Enemy enemy) {
        _wakeRegionCache ??= UnityEngine.Object.FindObjectsByType<EnemyWakeRegion>(FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        var found = new List<EnemyWakeRegion>();
        foreach (var region in _wakeRegionCache) {
            if (region != null && region.fsm != null && region.fsm.transform.IsChildOf(enemy.Transform)) {
                found.Add(region);
            }
        }

        return found;
    }

    /// <summary>
    /// Zonas del enemigo que apuntan si algo está dentro (una FSM hija que al entrar y salir pone una variable de otra):
    /// el "Hero Saver" de los Mage Blob del Coliseo (no salen mientras el caballero esté donde aparecerían), o el
    /// "Wall Range" y el "Enemy Range" del Durandoo (se da la vuelta al llegar a una pared o a otro enemigo). Lo que llega
    /// del anterior es lo que tocaba allí; aquí se pone según lo que toca la zona en este PC, con el mismo filtro que su
    /// aviso de entrada. Unity no repite la entrada de un contacto que ya estaba: el Mage Blob heredaba "dentro" del
    /// otro PC y no salía nunca (la oleada esperaba), y el Durandoo tomado junto a una pared se quedaba sin ella, seguía
    /// andando contra la roca y se quedaba ahí andando en el sitio.
    /// </summary>
    private static void RefreshZoneFlags(Enemy enemy) {
        if (enemy.Fsms == null) {
            return;
        }

        foreach (var zone in enemy.Fsms) {
            var collider = zone != null ? zone.GetComponent<Collider2D>() : null;
            if (collider == null) {
                continue;
            }

            string enterEvent = null, exitEvent = null;
            HutongGames.PlayMaker.FsmString enterTag = null;
            foreach (var state in zone.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is not HutongGames.PlayMaker.Actions.Trigger2dEvent trigger) {
                        continue;
                    }

                    var name = trigger.sendEvent?.Name;
                    if (trigger.trigger == PlayMakerUnity2d.Trigger2DType.OnTriggerExit2D) {
                        exitEvent ??= name;
                    } else if (enterEvent == null) {
                        enterEvent = name;
                        enterTag = trigger.collideTag;
                    }
                }
            }

            if (enterEvent == null || exitEvent == null) {
                continue;
            }

            var inside = collider.enabled && collider.gameObject.activeInHierarchy && ZoneOccupied(collider, enterTag);
            var wanted = inside ? enterEvent : exitEvent;
            foreach (var state in zone.FsmStates) {
                foreach (var transition in state.Transitions) {
                    if (transition.EventName != wanted) {
                        continue;
                    }

                    var target = Array.Find(zone.FsmStates, s => s.Name == transition.ToState);
                    if (target == null) {
                        continue;
                    }

                    foreach (var action in target.Actions) {
                        if (action is HutongGames.PlayMaker.Actions.SetFsmBool set) {
                            var owner = zone.Fsm.GetOwnerDefaultTarget(set.gameObject);
                            var fsm = owner != null ? FSMUtility.LocateFSM(owner, set.fsmName.Value) : null;
                            var variable = fsm != null ? fsm.FsmVariables.FindFsmBool(set.variableName.Value) : null;
                            if (variable != null) {
                                variable.Value = set.setValue.Value;
                            }
                        }
                    }
                }
            }
        }
    }

    private static readonly Collider2D[] ZoneHits = new Collider2D[16];

    /// <summary>
    /// Si la zona toca ahora algo que le daría su aviso de entrada: lo que choca con su capa (también otras zonas, como en
    /// el juego), con la etiqueta que pide (`Trigger2dEvent` no mira la capa ni nada más). No cuenta lo que va en el mismo
    /// cuerpo que ella (el propio enemigo), que tampoco le da avisos.
    /// </summary>
    private static bool ZoneOccupied(Collider2D zone, HutongGames.PlayMaker.FsmString tag) {
        var filter = new ContactFilter2D { useTriggers = true, useLayerMask = true,
            layerMask = Physics2D.GetLayerCollisionMask(zone.gameObject.layer) };
        var count = zone.OverlapCollider(filter, ZoneHits);
        var wanted = tag == null || tag.IsNone || string.IsNullOrEmpty(tag.Value) || tag.Value == "Untagged" ? null : tag.Value;
        var own = zone.attachedRigidbody;
        var found = false;
        for (var i = 0; i < count; i++) {
            var hit = ZoneHits[i];
            if (!found && hit != null && hit != zone && (own == null || hit.attachedRigidbody != own) &&
                (wanted == null || hit.gameObject.tag == wanted)) {
                found = true;
            }

            ZoneHits[i] = null;
        }

        return found;
    }

    // =====================================================================================================
    // Jefes que despiertan al ver al caballero: esperan a que estén todos cerca
    // =====================================================================================================

    /// <summary>
    /// Si el enemigo pertenece a una batalla de arena (el Coliseo, las arenas con Battle Scene): lo despierta la arena,
    /// que ya espera a que entren todos, no verlo. Oblobble entra volando desde muy arriba y nadie llegaba a estar cerca.
    /// </summary>
    private static bool InBattleScene(Enemy enemy) {
        if (enemy.ArenaWaits == 0) {
            var arena = enemy.Health != null ? BattleSceneField?.GetValue(enemy.Health) as GameObject : null;
            enemy.ArenaWaits = (sbyte) (arena != null && ArenaWaits(arena) ? 1 : -1);
        }

        return enemy.ArenaWaits > 0;
    }

    /// <summary>
    /// Si la arena del enemigo es la que empieza el combate esperando a todos: es una zona que pisa el caballero (su
    /// espera es la de <see cref="FsmStateSync"/>) o la lleva un controlador compartido (el Coliseo). La de Mawlek no:
    /// no tiene zona propia (solo las de la cámara, que no empiezan nada), la empieza el propio Mawlek al ver al
    /// caballero, y con ella Mawlek despertaba sin esperar al otro.
    /// </summary>
    private static bool ArenaWaits(GameObject arena) {
        var zone = arena.GetComponent<Collider2D>();
        if (zone != null && zone.isTrigger && arena.GetComponent<PlayMakerFSM>() != null) {
            return true;
        }

        foreach (var fsm in arena.GetComponentsInParent<PlayMakerFSM>(true)) {
            if (FsmStateSync.IsSharedController(fsm.Fsm)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Apunta en qué estado duerme cada jefe (el de su lógica principal, ya preparada): su primer cambio desde ahí es
    /// despertar.
    /// </summary>
    private void NoteDormant(Enemy enemy) {
        // Los que crea una jaula de la arena (jefes del Coliseo) los saca la propia arena, con todos ya dentro: no esperan
        if (enemy.Created || enemy.Awake || enemy.DormantState != null || enemy.Spawned || enemy.Puppet || enemy.Fsms == null ||
            enemy.Health == null || enemy.Health.isDead || enemy.Health.hp < BossHp ||
            Time.unscaledTime - enemy.ScannedAt < PreparationSeconds) {
            return;
        }

        var best = -1;
        var last = enemy.FirstSatellite > 0 ? enemy.FirstSatellite : enemy.Fsms.Length;
        for (var i = 0; i < last; i++) {
            var fsm = enemy.Fsms[i];
            if (fsm != null && fsm.enabled && (best < 0 || fsm.FsmStates.Length > enemy.Fsms[best].FsmStates.Length)) {
                best = i;
            }
        }

        if (best >= 0 && enemy.Fsms[best].Fsm.ActiveState != null) {
            enemy.WakeFsm = best;
            enemy.DormantState = enemy.Fsms[best].Fsm.ActiveState.Name;
        }
    }

    /// <summary>
    /// La lógica de un jefe quiere dejar su estado dormido. Si algún jugador de la sala no está cerca, no despierta: se
    /// retiene (y es invulnerable, para que nadie le pegue mientras) hasta que lleguen todos.
    /// </summary>
    private bool HoldWake(HutongGames.PlayMaker.Fsm fsm, HutongGames.PlayMaker.FsmState to) {
        if (_takingOver || _session == null || !_enemyFsms.TryGetValue(fsm, out var owner)) {
            return false;
        }

        var enemy = owner.Enemy;
        if (enemy.Awake || enemy.Puppet || enemy.DormantState == null || owner.Index != enemy.WakeFsm) {
            return false;
        }

        if (fsm.ActiveState == null || fsm.ActiveState.Name != enemy.DormantState || !OthersInScene() && !Regrouping() ||
            EveryoneNear(enemy) || InBattleScene(enemy) || !LocalNear(enemy) || FightStarted(enemy)) {
            WakeUp(enemy);
            return false;
        }

        enemy.HeldWake = to;
        if (!enemy.WaitingWake) {
            enemy.WaitingWake = true;
            enemy.WaitingSince = Time.unscaledTime;
            enemy.WasInvincible = enemy.Health.IsInvincible;
            enemy.Health.IsInvincible = true;
            Log.Info($"{enemy.Root.name}: espera a que estén todos cerca para despertar");
        }

        return true;
    }

    /// <summary>
    /// El combate de la sala ya empezó: otro jefe de la sala ya despertó o murió en esta visita. La segunda fase de un jefe
    /// que es otro objeto (el Señor de las Almas de sueño reaparece lejos de donde cayó la primera) «despierta» con el
    /// aviso de la primera; con 4 jugadores, alguno quedaba a más de <see cref="WakeRange"/> de donde reaparece y la fase 2
    /// se retenía para siempre, invulnerable.
    /// </summary>
    private bool FightStarted(Enemy enemy) {
        foreach (var other in _enemies) {
            if (other != enemy && other.MaxHp >= BossHp &&
                (other.Awake || other.ReportedDead || other.Health != null && other.Health.isDead)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// El PC que soltó al jefe retenía su despertar: este sigue esperando a que estén todos cerca (o el minuto) con el
    /// mismo estado al que iba. Se mira después de MatchPrevious, que deja su lógica en el estado dormido.
    /// </summary>
    private void ResumeHeldWake(Enemy enemy, HandoverFsm[] handover) {
        if (handover == null || enemy.Awake || enemy.Fsms == null || enemy.Health == null) {
            return;
        }

        for (var i = 0; i < handover.Length && i < enemy.Fsms.Length; i++) {
            var fsm = enemy.Fsms[i];
            if (handover[i] is not { HeldWake: > 0 } data || fsm == null || data.HeldWake > fsm.Fsm.States.Length ||
                data.State >= fsm.Fsm.States.Length) {
                continue;
            }

            enemy.WakeFsm = i;
            enemy.DormantState = fsm.Fsm.States[data.State].Name;
            enemy.HeldWake = fsm.Fsm.States[data.HeldWake - 1];
            if (!enemy.WaitingWake) {
                enemy.WaitingWake = true;
                enemy.WaitingSince = Time.unscaledTime;
                enemy.WasInvincible = enemy.Health.IsInvincible;
                enemy.Health.IsInvincible = true;
            }

            Log.Info($"{enemy.Root.name}: sigue esperando a que estén todos cerca para despertar (lo esperaba el otro PC)");
            return;
        }
    }

    private void WakeUp(Enemy enemy) {
        enemy.Awake = true;
        // Despierto el jefe de la sala donde cayeron, ya no se espera a nadie más al volver a ella
        if (enemy.MaxHp >= BossHp && Regrouping()) {
            _regroupScene = null;
        }

        if (enemy.WaitingWake) {
            enemy.WaitingWake = false;
            if (enemy.Health != null) {
                enemy.Health.IsInvincible = enemy.WasInvincible;
            }
        }
    }

    /// <summary>
    /// Si lo que golpea al caballero es (o cuelga de) un jefe que este PC retiene dormido. Duerme al fondo, fuera del plano
    /// del juego, pero su caja choca igual: sin despertar, el Mawlek golpeaba sin verse al que se ponía debajo mientras
    /// se esperaba a los demás (issue #34).
    /// </summary>
    private bool HeldDormant(GameObject source) {
        if (source == null || _session == null) {
            return false;
        }

        var health = source.GetComponentInParent<HealthManager>();
        return health != null && _byHealth.TryGetValue(health, out var enemy) && enemy.WaitingWake && !enemy.Puppet;
    }

    /// <summary>Jefes retenidos: despiertan cuando están todos cerca (o si ya no los mueve este PC, lo decide el otro).</summary>
    private void UpdateWakeGates() {
        var now = Time.unscaledTime;
        foreach (var enemy in _enemies) {
            NoteDormant(enemy);
            RefireAlertZone(enemy, now);
            RefireWakeRegions(enemy, now, false);
            WakeForPartners(enemy, now);
            WakeLandingBody(enemy);
            if (!enemy.WaitingWake) {
                continue;
            }

            if (enemy.Puppet || enemy.Root == null || enemy.Health == null || enemy.Health.isDead) {
                enemy.WaitingWake = false;
                if (enemy.Health != null) {
                    enemy.Health.IsInvincible = enemy.WasInvincible;
                }

                continue;
            }

            // Sin límite de tiempo: no empieza hasta que estén todos (también quien está en pausa). No se espera a quien
            // está caído, en otra sala o sin avatar en este PC (ver EveryoneNear): nadie podría llegar nunca. Salvo tras
            // caer todos aquí: a los que vuelven del banco se les espera hasta RegroupHoldSeconds
            if ((OthersInScene() || Regrouping()) && !EveryoneNear(enemy) && !InBattleScene(enemy) && !FightStarted(enemy)) {
                if (now >= enemy.NextWaitNotice) {
                    enemy.NextWaitNotice = now + 4f;
                    HKMultiplayer.UI.Notice.Show(Lang.F("Esperando a {0} para empezar el combate", "Waiting for {0} to start the fight", MissingNear(enemy)), 3.5f);
                }

                continue;
            }

            var fsm = enemy.Fsms[enemy.WakeFsm].Fsm;
            var to = enemy.HeldWake;
            WakeUp(enemy);
            if (to != null && fsm.ActiveState != null && fsm.ActiveState.Name == enemy.DormantState) {
                HutongGames.PlayMaker.FsmExecutionStack.PushFsm(fsm);
                try {
                    fsm.SetState(to.Name);
                    fsm.UpdateStateChanges();
                } finally {
                    HutongGames.PlayMaker.FsmExecutionStack.PopFsm();
                }
            }
        }
    }

    /// <summary>
    /// Si el caballero de este PC está cerca del jefe. Si no lo está, el jefe no despierta por verlo (lo despierta otra
    /// cosa: la presentación de la Radiancia la empieza su cartel y ella espera muy arriba de la arena): no se retiene,
    /// porque nadie llegaría nunca a estar cerca.
    /// </summary>
    private static bool LocalNear(Enemy enemy) {
        var hero = Knight.Instance;
        return hero != null && ((Vector2) (hero.transform.position - enemy.Transform.position)).sqrMagnitude <= WakeRange * WakeRange;
    }

    private bool EveryoneNear(Enemy enemy) {
        var position = enemy.Transform.position;
        var hero = Knight.Instance;
        if (hero == null || ((Vector2) (hero.transform.position - position)).sqrMagnitude > WakeRange * WakeRange) {
            return false;
        }

        var awaitAway = AwaitsAway(enemy);
        foreach (var player in _session.Players) {
            // Un caído no bloquea la espera
            if (player.IsLocal || Features.PartyState.IsDown(player.Id)) {
                continue;
            }

            // El que aún no volvió a la sala donde cayeron todos, sí
            if (player.Scene != _scene) {
                if (awaitAway) {
                    return false;
                }

                continue;
            }

            // Sin avatar aquí (no llegó su estado) no se le espera: si no, el jefe esperaba invulnerable para siempre
            if (_players == null || !_players.TryGetAvatarObject(player.Id, out var avatar)) {
                continue;
            }

            if (((Vector2) (avatar.transform.position - position)).sqrMagnitude > WakeRange * WakeRange) {
                return false;
            }
        }

        return true;
    }

    /// <summary>Si el jefe espera también a los que no están en la sala (tras caer todos en ella, hasta el límite).</summary>
    private bool AwaitsAway(Enemy enemy) =>
        Regrouping() && (!enemy.WaitingWake || Time.unscaledTime - enemy.WaitingSince < RegroupHoldSeconds);

    private string MissingNear(Enemy enemy) {
        var position = enemy.Transform.position;
        var names = new List<string>();
        var awaitAway = AwaitsAway(enemy);
        foreach (var player in _session.Players) {
            if (awaitAway && !player.IsLocal && player.Scene != _scene && !Features.PartyState.IsDown(player.Id)) {
                names.Add(player.Name);
                continue;
            }

            if (!player.IsLocal && player.Scene == _scene && !Features.PartyState.IsDown(player.Id) && _players != null &&
                _players.TryGetAvatarObject(player.Id, out var avatar) &&
                ((Vector2) (avatar.transform.position - position)).sqrMagnitude > WakeRange * WakeRange) {
                names.Add(player.Name);
            }
        }

        var hero = Knight.Instance;
        if (hero != null && ((Vector2) (hero.transform.position - position)).sqrMagnitude > WakeRange * WakeRange) {
            names.Add(Lang.T("ti", "you"));
        }

        return names.Count > 0 ? string.Join(", ", names) : Lang.T("los demás", "the others");
    }

    /// <summary>Si la FSM es de un enemigo que mueve este PC (su lógica funciona aquí, no es una marioneta).</summary>
    public static bool IsRealEnemyFsm(HutongGames.PlayMaker.Fsm fsm) =>
        _active != null && fsm != null && _active._enemyFsms.TryGetValue(fsm, out var owner) && !owner.Enemy.Puppet;

    /// <summary>Si en la sala hay un jefe vivo (con mucha vida): sus combates esperan a que entren todos.</summary>
    public static bool BossInRoom {
        get {
            var sync = _active;
            if (sync == null) {
                return false;
            }

            foreach (var enemy in sync._enemies) {
                if (!enemy.Spawned && enemy.Health != null && !enemy.Health.isDead && enemy.Health.hp >= BossHp) {
                    return true;
                }
            }

            return false;
        }
    }

    private static ObjectRef Reference(Enemy enemy, GameObject target) {
        if (target == null) {
            return default;
        }

        var hero = Knight.Instance;
        if (hero != null && target == hero.gameObject) {
            return new ObjectRef { Kind = ObjectKind.Hero };
        }

        if (enemy.Root != null && target.transform.IsChildOf(enemy.Transform)) {
            return new ObjectRef { Kind = ObjectKind.Own, Path = OwnPath(enemy.Transform, target.transform) };
        }

        return target.scene.buildIndex >= 0
            ? new ObjectRef { Kind = ObjectKind.Scene, Path = ScenePaths.StableHash(target.transform) }
            : default;
    }

    /// <summary>
    /// Al tomar un enemigo, un objeto solo visual que su lógica creó en el PC que lo movía y guardó en una variable (el
    /// vapor de la muerte del Falso Caballero, <c>Death Smoke</c>, con <c>CreateObject</c>): en este PC no existe, y su
    /// lógica, que sigue desde más adelante, ya no lo crea. Se crea con la misma acción. Antes la variable quedaba vacía:
    /// el vapor no salía en este PC y en el otro se quedaba a medias, congelado.
    /// </summary>
    private static GameObject RecreateStored(PlayMakerFSM fsm, string variableName) {
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                HutongGames.PlayMaker.FsmGameObject store;
                GameObject prefab;
                switch (action) {
                    case HutongGames.PlayMaker.Actions.CreateObject create:
                        store = create.storeObject;
                        prefab = create.gameObject.Value;
                        break;
                    case HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPool spawn:
                        store = spawn.storeObject;
                        prefab = spawn.gameObject.Value;
                        break;
                    default:
                        continue;
                }

                if (store == null || store.IsNone || store.Name != variableName || prefab == null || IsGameplay(prefab)) {
                    continue;
                }

                _spawningCopy = true;
                try {
                    action.Init(state);
                    action.OnEnter();
                } catch (Exception e) {
                    Log.Warn($"{fsm.gameObject.name}/{fsm.FsmName}: no se pudo crear {variableName}: {e.Message}");
                } finally {
                    _spawningCopy = false;
                }

                if (store.Value != null) {
                    Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: {variableName} lo creó su lógica en el otro PC; " +
                             "se crea aquí al tomarlo");
                }

                return store.Value;
            }
        }

        return null;
    }

    /// <summary>Acciones del estado inicial que solo buscan y guardan objetos (sus piezas, su dueño...).</summary>
    private static readonly HashSet<string> LookupActions = new() {
        "FindChild", "FindGameObject", "GetOwner", "GetParent", "GetChild", "GetChildNum", "GetRoot"
    };

    /// <summary>
    /// Guardar en una variable suya, aún vacía, un objeto global del juego (la cámara, el caballero): es una búsqueda más.
    /// Sin la cámara, el jefe que pasaba a mover este PC no hacía temblar la pantalla. Otras copias entre variables son
    /// elecciones de su lógica y llegan con el traspaso.
    /// </summary>
    private static bool StoresGlobalObject(HutongGames.PlayMaker.FsmStateAction action) =>
        action is HutongGames.PlayMaker.Actions.SetGameObject { everyFrame: false } set && set.variable != null &&
        set.variable.Value == null && !string.IsNullOrEmpty(set.gameObject?.Name) &&
        HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject(set.gameObject.Name) != null;

    /// <summary>
    /// Una FSM que no llegó a arrancar en este PC (el enemigo ya era marioneta al entrar en la sala) no pasó por su estado
    /// inicial, que es donde suele buscar sus piezas. Al tomarlo se pone en el estado del PC anterior y ese estado inicial
    /// no se ejecuta nunca; el traspaso trae algunas, pero no todas (hay jefes con más de las que caben). El Hollow Knight
    /// se quedaba quieto para siempre en la escena de Hornet: su hilo era una variable vacía y la animación que se espera
    /// no empezaba. Aquí se hacen solo las búsquedas de ese estado inicial, una vez, sin sus demás acciones.
    /// </summary>
    private static void PrepareUnstarted(Enemy enemy) {
        if (enemy.StartPrepared || enemy.Fsms == null) {
            return;
        }

        enemy.StartPrepared = true;
        foreach (var fsm in enemy.Fsms) {
            if (fsm == null || fsm.Fsm.Started) {
                continue;
            }

            var chain = StartChain(fsm.Fsm);
            if (chain.Count == 0) {
                continue;
            }

            var found = 0;
            // Lo que va detrás de una pregunta que ya cambia de estado no lo hace su lógica
            HutongGames.PlayMaker.FsmState leftState = null;
            var leftChain = false;
            foreach (var start in chain)
            foreach (var action in start.Actions) {
                if (action == null || !action.Enabled) {
                    continue;
                }

                if (LeavingEvent(start, action) is { } leaving) {
                    leftState = start;
                    leftChain |= leaving != "FINISHED";
                }

                // Las piezas que su lógica suelta al empezar (la hoja y el fondo de las Gulkas, `Cover` y `Under`): sin
                // soltarlas aquí seguían colgando de la marioneta y se apagaban con su cuerpo al morir, mientras en el PC
                // que la movía seguían en la sala (la sala no quedaba igual en los dos, issue #8)
                if (action is HutongGames.PlayMaker.Actions.SetParent { parent.Value: null } setParent) {
                    // Las zonas de los enemigos llevan un «Deparent?» que casi siempre está en no. Soltadas igual, se
                    // quedaban donde estaba el enemigo y sin saber a quién avisar: si les pasaba a los dos PCs, los Mage
                    // Blob de la oleada 23 de Oro no salían nunca
                    if (leftChain || leftState == start) {
                        continue;
                    }

                    var piece = fsm.Fsm.GetOwnerDefaultTarget(setParent.gameObject);
                    if (piece != null && piece != enemy.Root && piece.transform.IsChildOf(enemy.Transform)) {
                        // Lo que lleva dentro algo suyo que sigue apagado (la espada del cadáver del Guerrero del Alma) lo
                        // suelta su propia lógica cuando se encienda. Soltado ya, la espada salía en la sala con él vivo
                        if (IsInsideHiddenPart(enemy, piece.transform)) {
                            continue;
                        }

                        // Solo las que ya están encendidas: una apagada se suelta cuando se encienda, desde donde esté el
                        // enemigo entonces. Soltada ya, se quedaba donde estaba el enemigo al pasar a otro PC: Hornet herida
                        // salía al final del combate desde ese sitio viejo y no se veía caer (issue #25). Cuenta la pieza,
                        // no el enemigo: con el enemigo aún apagado (Markoth antes de aparecer en el Panteón), `Target`,
                        // que siempre está encendido, esperaba un efecto que no llega nunca y seguía colgando de él
                        if (piece.activeSelf) {
                            piece.transform.SetParent(null, true);
                        } else if (!(enemy.PendingLaunch ??= new List<GameObject>()).Contains(piece)) {
                            enemy.PendingLaunch.Add(piece);
                        }

                        found++;
                    }

                    continue;
                }

                if (!LookupActions.Contains(action.GetType().Name) && !StoresGlobalObject(action)) {
                    continue;
                }

                try {
                    action.Init(start);
                    action.OnEnter();
                    found++;
                } catch (Exception e) {
                    Log.Warn($"{fsm.gameObject.name}/{fsm.FsmName}: no se pudo preparar {action.GetType().Name} de " +
                             $"{start.Name} ({e.GetType().Name})");
                }
            }

            if (found > 0) {
                Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: sin arrancar en este PC, se buscan sus {found} piezas de " +
                         string.Join(" → ", chain.ConvertAll(state => state.Name)));
            }
        }
    }

    /// <summary>
    /// El evento con el que una pregunta sí/no cambia de estado nada más entrar, con el valor que tiene ahora (null: sigue
    /// con la siguiente acción del mismo estado).
    /// </summary>
    private static string LeavingEvent(HutongGames.PlayMaker.FsmState state, HutongGames.PlayMaker.FsmStateAction action) {
        if (action is not HutongGames.PlayMaker.Actions.BoolTest { boolVariable: not null } test) {
            return null;
        }

        var name = (test.boolVariable.Value ? test.isTrue : test.isFalse)?.Name;
        return !string.IsNullOrEmpty(name) && Array.Exists(state.Transitions, transition => transition.EventName == name)
            ? name
            : null;
    }

    /// <summary>Si cuelga de una pieza apagada del enemigo (no cuenta que el enemigo entero esté apagado).</summary>
    private static bool IsInsideHiddenPart(Enemy enemy, Transform piece) {
        for (var node = piece.parent; node != null && node != enemy.Transform; node = node.parent) {
            if (!node.gameObject.activeSelf) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Al tomarlo, lo que su lógica suelta al empezar y quedó esperando (ver <see cref="PrepareUnstarted"/>) se suelta ya si
    /// se encendió sin que este PC viera el efecto que lo enciende. Red de seguridad: si una pieza así seguía colgando,
    /// el jefe la arrastraba consigo (`Target` de Markoth: lo perseguía, salía volando de la arena hasta y −11 y
    /// desaparecía, reporte del 18/12). Lo que sigue apagado (Hornet herida, issue #25) espera a su efecto, como antes.
    /// </summary>
    private static void LaunchPendingOnTakeOver(Enemy enemy) {
        var pending = enemy.PendingLaunch;
        if (pending == null || enemy.Transform == null) {
            return;
        }

        for (var i = pending.Count - 1; i >= 0; i--) {
            var piece = pending[i];
            if (piece == null || !piece.transform.IsChildOf(enemy.Transform)) {
                pending.RemoveAt(i);
                continue;
            }

            if (!piece.activeInHierarchy) {
                continue;
            }

            piece.transform.SetParent(null, true);
            pending.RemoveAt(i);
            Log.Info($"{enemy.Root.name}: al tomarlo se suelta {piece.name}, que su lógica suelta al empezar");
        }
    }

    /// <summary>Estados de preparación que se siguen desde el inicial como mucho (ver <see cref="StartChain"/>).</summary>
    private const int MaxStartChain = 4;

    /// <summary>
    /// El estado inicial y los que le siguen con FINISHED sin esperar nada (preparación de un solo paso). La FSM de
    /// movimiento de Markoth empieza en `Start` (solo mira una variable) y suelta en `Init`, el siguiente, el punto al que
    /// vuela (`Target`): mirando solo el estado inicial, en el PC donde era marioneta desde el principio `Target` seguía
    /// colgando de él. Al tomarlo, Markoth perseguía un punto que se movía con él y salía volando de la arena (issue #31).
    /// Se para en el primer estado que espera (un Wait, una animación) y no se cuenta: ese ya es el comportamiento.
    /// </summary>
    private static List<HutongGames.PlayMaker.FsmState> StartChain(HutongGames.PlayMaker.Fsm fsm) {
        var chain = new List<HutongGames.PlayMaker.FsmState>();
        var state = fsm.GetState(fsm.StartState);
        while (state != null && chain.Count < MaxStartChain && !chain.Contains(state)) {
            // El inicial siempre (como antes); los siguientes, solo si no esperan
            if (chain.Count > 0 && Waits(state)) {
                break;
            }

            chain.Add(state);
            string next = null;
            foreach (var transition in state.Transitions) {
                if (transition.EventName == "FINISHED") {
                    next = transition.ToState;
                    break;
                }
            }

            state = next != null ? fsm.GetState(next) : null;
        }

        return chain;
    }

    /// <summary>Si el estado espera algo (tiempo, una animación, un movimiento) antes de seguir: ya no es preparación.</summary>
    private static bool Waits(HutongGames.PlayMaker.FsmState state) {
        foreach (var action in state.Actions) {
            if (action == null || !action.Enabled) {
                continue;
            }

            // Poner una animación sin esperar su final no es una espera: con ella, el cuerpo del Mawlek se quedaba sin buscar
            // sus piezas, y al pasar a otro PC saltaba sin su humo ni su polvo
            var name = action.GetType().Name;
            if (name == "Tk2dPlayAnimation") {
                continue;
            }

            if (name.StartsWith("Wait", StringComparison.Ordinal) || name.Contains("Animation") || name.Contains("Tween") ||
                name.Contains("Watch") || name.Contains("Chase")) {
                return true;
            }
        }

        return false;
    }

    private static GameObject Resolve(Enemy enemy, ObjectRef reference) {
        switch (reference.Kind) {
            case ObjectKind.Hero:
                return Knight.Instance != null ? Knight.Instance.gameObject : null;
            case ObjectKind.Own:
                foreach (var child in enemy.Root.GetComponentsInChildren<Transform>(true)) {
                    if (OwnPath(enemy.Transform, child) == reference.Path) {
                        return child.gameObject;
                    }
                }

                return null;
            case ObjectKind.Scene:
                return FindScenePath(reference.Path);
            default:
                return null;
        }
    }

    /// <summary>Objetos de la sala por la huella de su ruta (ver <see cref="FindScenePath"/>), de la sala de <see cref="_scenePathsOf"/>.</summary>
    private static readonly Dictionary<uint, GameObject> ScenePathTable = new();

    private static string _scenePathsOf;

    private static float _scenePathsAt;

    /// <summary>
    /// El objeto de la sala con esa ruta. Recorrer la sala es caro: se hace una tabla la primera vez y se rehace si no
    /// está (lo que se carga después, como la parte del jefe) como mucho una vez por segundo.
    /// </summary>
    private static GameObject FindScenePath(uint path) {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (_scenePathsOf == scene && ScenePathTable.TryGetValue(path, out var known) && known != null) {
            return known;
        }

        var now = Time.unscaledTime;
        if (_scenePathsOf == scene && now - _scenePathsAt < 1f) {
            return null;
        }

        _scenePathsOf = scene;
        _scenePathsAt = now;
        ScenePathTable.Clear();
        var step = FrameCost.Now;
        ScenePaths.Fill(ScenePathTable);
        FrameCost.Step("tabla de objetos de la sala", step);

        return ScenePathTable.TryGetValue(path, out var found) ? found : null;
    }

    /// <summary>Huella de la ruta de una pieza dentro del enemigo (0: el propio enemigo).</summary>
    private static uint OwnPath(Transform root, Transform target) {
        var hash = 2166136261u;
        for (var t = target; t != null && t != root; t = t.parent) {
            foreach (var c in t.name) {
                hash = (hash ^ c) * 16777619u;
            }

            hash = (hash ^ (uint) t.GetSiblingIndex()) * 16777619u;
            hash = (hash ^ '/') * 16777619u;
        }

        return target == root ? 0u : hash;
    }

    // =====================================================================================================
    // Lo que crean los enemigos en combate
    // =====================================================================================================

    /// <summary>
    /// La lógica de un enemigo real de este PC creó algo. Los demás de la sala crean lo mismo con la misma acción de su
    /// marioneta. Si es de juego (hace daño o tiene vida: proyectiles, crías, invocaciones) se sigue como un enemigo más
    /// hasta que desaparece; si es solo visual (polvo, destellos), cada PC lo deja correr solo.
    /// </summary>
    /// <summary>
    /// Identificador de algo creado en combate en este PC: lleva el jugador que lo creó, porque cada PC cuenta por su
    /// cuenta y dos podrían dar el mismo número (se pisaban: quedaba una copia huérfana y quieta).
    /// </summary>
    private uint NextSpawnedId() =>
        SpawnedIdFlag | (uint) (_session.LocalId & 0x7F) << 24 | (++_spawnCounter & 0xFFFFFF);

    private static readonly System.Reflection.FieldInfo WaitTimerField =
        typeof(HutongGames.PlayMaker.Actions.Wait).GetField("timer", AnyInstance);

    private static readonly System.Reflection.FieldInfo WaitRandomTimerField =
        typeof(HutongGames.PlayMaker.Actions.WaitRandom).GetField("timer", AnyInstance);

    /// <summary>Lo que lleva esperando la espera del estado (la primera Wait o WaitRandom), o 0.</summary>
    private static float WaitedInState(HutongGames.PlayMaker.FsmState state) {
        if (state == null) {
            return 0f;
        }

        foreach (var action in state.Actions) {
            switch (action) {
                case HutongGames.PlayMaker.Actions.Wait { Enabled: true, realTime: false } wait:
                    return WaitTimerField?.GetValue(wait) is float t ? t : 0f;
                case HutongGames.PlayMaker.Actions.WaitRandom { Enabled: true, realTime: false } random:
                    return WaitRandomTimerField?.GetValue(random) is float r ? r : 0f;
            }
        }

        // Sin espera: lo que lleva su desplazamiento (ver ResumeOwnTween)
        var owner = state.Fsm?.GameObject;
        return owner != null && OwnMoveBy(state, owner) != null && RunningMoveBy(owner) is { } tween &&
               TweenRunningTimeField?.GetValue(tween) is float running ? running : 0f;
    }

    private static readonly System.Reflection.FieldInfo TweenRunningTimeField =
        typeof(iTween).GetField("runningTime", AnyInstance);

    private static readonly System.Reflection.FieldInfo TweenArgumentsField =
        typeof(iTween).GetField("tweenArguments", AnyInstance);

    /// <summary>
    /// El desplazamiento (<c>iTweenMoveBy</c> con tiempo y aviso al acabar) con el que el estado mueve al propio enemigo, o
    /// null. La entrada del Oblobble en el Coliseo es así: sube 15, baja 15 en 2 s y al acabar se enciende su caja.
    /// </summary>
    private static HutongGames.PlayMaker.Actions.iTweenMoveBy OwnMoveBy(HutongGames.PlayMaker.FsmState state, GameObject owner) {
        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.iTweenMoveBy { Enabled: true } move && move.finishEvent != null &&
                move.speed.IsNone && !move.time.IsNone && move.time.Value > 0f && move.loopType == iTween.LoopType.none &&
                (move.delay.IsNone || move.delay.Value <= 0f) && state.Fsm.GetOwnerDefaultTarget(move.gameObject) == owner) {
                return move;
            }
        }

        return null;
    }

    /// <summary>El iTween que desplaza ahora al objeto (MoveBy), o null.</summary>
    private static iTween RunningMoveBy(GameObject owner) {
        foreach (var tween in owner.GetComponents<iTween>()) {
            if (tween != null && tween.type == "move" && tween.method == "by") {
                return tween;
            }
        }

        return null;
    }

    /// <summary>
    /// Al retomarlo en un estado que lo desplaza con <see cref="OwnMoveBy"/>: entrar otra vez repetía el desplazamiento
    /// entero desde donde iba (el Oblobble volvía a subir 15 y solo bajaba 15), y tomado al principio de la bajada se
    /// quedaba por encima del techo de la arena, sin bajar nunca y sin poder pegarle (Coliseo de Plata). Aquí sigue desde
    /// donde lo dejó el otro PC (su posición antes de entrar, <paramref name="before"/>) y recorre solo lo que le faltaba,
    /// en el tiempo que le faltaba; al acabar llega el aviso de siempre.
    /// </summary>
    private static void ResumeOwnTween(Enemy enemy, HutongGames.PlayMaker.FsmState state, float waited, Vector3 before) {
        if (state == null || enemy.Root == null) {
            return;
        }

        var move = OwnMoveBy(state, enemy.Root);
        var tween = move != null ? RunningMoveBy(enemy.Root) : null;
        if (tween == null || TweenArgumentsField?.GetValue(tween) is not System.Collections.Hashtable args ||
            args["amount"] is not Vector3 amount) {
            return;
        }

        var total = move.time.Value;
        var done = Mathf.Clamp01(waited / total);
        enemy.Transform.position = before;
        args["amount"] = amount * (1f - Eased(move.easeType, done));
        tween.time = Mathf.Max(0.05f, total - waited);
        args["time"] = tween.time;
        Log.Info($"{enemy.Root.name}: retomado a mitad de su desplazamiento ({state.Name}, {done:P0}): sigue lo que le faltaba");
    }

    /// <summary>
    /// Retomado en el mismo estado en que su lógica se quedó parada aquí, a mitad de un desplazamiento propio. Si ya había
    /// acabado, su aviso llegó con la lógica parada y se perdió: se quedaba en ese estado para siempre (el Oblobble, en
    /// `Swoop In`: arriba, sin caja e invencible). Si sigue, va por su cuenta desde donde lo dejó la marioneta y acaba en
    /// otro sitio (a ras de suelo o por encima del techo). Se vuelve a entrar en el estado y sigue lo que le faltaba al del
    /// otro PC (ver <see cref="ResumeOwnTween"/>).
    /// </summary>
    private static void RestartOwnTween(Enemy enemy, PlayMakerFSM fsm, float waited) {
        var state = fsm.Fsm.ActiveState;
        if (state == null || enemy.Root == null || OwnMoveBy(state, enemy.Root) == null) {
            return;
        }

        var before = enemy.Transform.position;
        MuteSpawns(state);
        try {
            MarkStarted(fsm);
            fsm.Fsm.SetState(state.Name);
            ResumeOwnTween(enemy, fsm.Fsm.ActiveState, waited, before);
        } catch (Exception e) {
            Log.Warn($"{enemy.Root.name}/{fsm.FsmName}: no se pudo volver a entrar en {state.Name} ({e.GetType().Name})");
        } finally {
            UnmuteSpawns();
        }
    }

    private static readonly System.Reflection.MethodInfo FsmStartedSetter =
        typeof(HutongGames.PlayMaker.Fsm).GetProperty("Started")?.GetSetMethod(true);

    /// <summary>
    /// Antes de ponerle a mano el estado del otro PC a una FSM que nunca arrancó aquí (el enemigo era marioneta desde que
    /// apareció, con la lógica apagada): al encenderla, su primer `Start` de Unity volvía a entrar en el estado activo y
    /// repetía todo lo de entrar, ya sin silenciar lo que crea y con la espera desde cero. El Oblobble del Coliseo de
    /// Plata, retomado a mitad de su entrada, volvía a subir 15 y bajaba entero otra vez desde ahí.
    /// </summary>
    private static void MarkStarted(PlayMakerFSM fsm) {
        if (!fsm.Fsm.Started && FsmStartedSetter != null) {
            FsmStartedSetter.Invoke(fsm.Fsm, new object[] { true });
        }
    }

    /// <summary>La curva de las animaciones de iTween más usadas (las demás, como lineal).</summary>
    private static float Eased(iTween.EaseType type, float t) {
        switch (type) {
            case iTween.EaseType.easeInQuad: return t * t;
            case iTween.EaseType.easeOutQuad: return 1f - (1f - t) * (1f - t);
            case iTween.EaseType.easeInOutQuad: return t < 0.5f ? 2f * t * t : 1f - 2f * (1f - t) * (1f - t);
            case iTween.EaseType.easeInCubic: return t * t * t;
            case iTween.EaseType.easeOutCubic: return 1f - (1f - t) * (1f - t) * (1f - t);
            case iTween.EaseType.easeInOutCubic: return t < 0.5f ? 4f * t * t * t : 1f - 4f * (1f - t) * (1f - t) * (1f - t);
            case iTween.EaseType.easeInSine: return 1f - Mathf.Cos(t * Mathf.PI / 2f);
            case iTween.EaseType.easeOutSine: return Mathf.Sin(t * Mathf.PI / 2f);
            case iTween.EaseType.easeInOutSine: return (1f - Mathf.Cos(t * Mathf.PI)) / 2f;
            default: return t;
        }
    }

    /// <summary>
    /// Al retomarlo en el mismo estado en que su lógica se quedó parada aquí: lo que espera el final de una animación ya no
    /// lo va a recibir (esa animación acabó hace rato, o la marioneta puso otras encima). Se vuelve a poner como al
    /// entrar en el estado. La Radiancia Absoluta se quedaba para siempre en el aire: su FSM de teletransporte esperaba el
    /// final de "Tele Out" de un teletransporte anterior y el PC que la tomó en la subida no la volvía a lanzar.
    /// </summary>
    private static void RestartAnimationWaits(Enemy enemy, HutongGames.PlayMaker.FsmState state) {
        if (state == null) {
            return;
        }

        foreach (var action in state.Actions) {
            var waits = action switch {
                HutongGames.PlayMaker.Actions.Tk2dPlayAnimationWithEvents play =>
                    play.animationCompleteEvent != null || play.animationTriggerEvent != null,
                HutongGames.PlayMaker.Actions.Tk2dWatchAnimationEvents => true,
                _ => false
            };
            if (!action.Enabled || !waits) {
                continue;
            }

            try {
                action.Finished = false;
                action.OnEnter();
                Log.Info($"{enemy.Root.name}/{state.Fsm.Name}: al retomarlo en {state.Name} vuelve a esperar su animación");
            } catch (Exception e) {
                Log.Warn($"{enemy.Root.name}/{state.Name}: no se pudo volver a lanzar su animación ({e.Message})");
            }
        }
    }

    private static readonly System.Reflection.MethodInfo AnimationCompleteMethod =
        typeof(HutongGames.PlayMaker.Actions.Tk2dPlayAnimationWithEvents).GetMethod("AnimationCompleteDelegate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>
    /// Al retomarlo, el aviso de «animación terminada» que su lógica deja puesto en el animador. Una animación con eventos
    /// lo pone y no lo quita al salir de su estado, y hay estados que cuentan con él: el Soul Twister apunta con una
    /// animación sin eventos (`Attack Antic`) y sale de ahí cuando termina, por el aviso que dejó su disparo anterior. En el
    /// PC que lo retomaba siempre había sido marioneta, nunca había disparado, y se quedaba quieto para siempre sin atacar
    /// (issue #34). Se pone el de su lógica solo si el animador no tiene ninguno y todas sus animaciones con eventos avisan
    /// con el mismo, para no mandarle uno que no esperaba.
    /// </summary>
    private static void RestoreAnimationCallback(Enemy enemy, PlayMakerFSM fsm) {
        if (AnimationCompleteMethod == null || fsm == null) {
            return;
        }

        var animator = fsm.GetComponent<tk2dSpriteAnimator>();
        if (animator == null || animator.AnimationCompleted != null) {
            return;
        }

        HutongGames.PlayMaker.Actions.Tk2dPlayAnimationWithEvents chosen = null;
        foreach (var state in fsm.Fsm.States) {
            foreach (var action in state.Actions) {
                if (action is not HutongGames.PlayMaker.Actions.Tk2dPlayAnimationWithEvents { Enabled: true } play ||
                    fsm.Fsm.GetOwnerDefaultTarget(play.gameObject) != fsm.gameObject) {
                    continue;
                }

                var name = play.animationCompleteEvent?.Name;
                if (string.IsNullOrEmpty(name) || chosen != null && chosen.animationCompleteEvent.Name != name) {
                    return;
                }

                chosen ??= play;
            }
        }

        if (chosen == null) {
            return;
        }

        try {
            animator.AnimationCompleted = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>) Delegate.CreateDelegate(
                typeof(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>), chosen, AnimationCompleteMethod);
        } catch (Exception e) {
            Log.Warn($"{enemy.Root.name}/{fsm.FsmName}: no se pudo poner el aviso de fin de animación ({e.Message})");
        }
    }

    private static void KeepWaited(HutongGames.PlayMaker.FsmState state, float waited) {
        if (state == null || waited <= 0f) {
            return;
        }

        foreach (var action in state.Actions) {
            switch (action) {
                case HutongGames.PlayMaker.Actions.Wait { Enabled: true, realTime: false } wait:
                    WaitTimerField?.SetValue(wait, waited);
                    return;
                case HutongGames.PlayMaker.Actions.WaitRandom { Enabled: true, realTime: false } random:
                    WaitRandomTimerField?.SetValue(random, waited);
                    return;
            }
        }
    }

    /// <summary>Acciones apagadas un momento al retomar un enemigo (ver <see cref="UnmuteSpawns"/>).</summary>
    private static readonly List<HutongGames.PlayMaker.FsmStateAction> MutedSpawns = new();

    /// <summary>Apaga un momento las acciones del estado que crean o lanzan objetos.</summary>
    private static void MuteSpawns(HutongGames.PlayMaker.FsmState state) {
        foreach (var action in state.Actions) {
            // También la variante Vel (lanza en OnEnter: el vómito de los Ogros Hongo, el escupitajo de los zombis, Nosk):
            // retomado a mitad, se lanzaba otra vez y la segunda ráfaga salía como copias en los demás
            if (action.Enabled && action is HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPool or
                    HutongGames.PlayMaker.Actions.CreateObject or HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPool or
                    HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolVel) {
                action.Enabled = false;
                MutedSpawns.Add(action);
            }
        }
    }

    /// <summary>
    /// Apaga un momento las acciones del estado que ponen una variable de otra FSM del mismo enemigo: su valor de ahora ya
    /// viene en el traspaso, y ponerla otra vez deshacía lo que esa FSM hizo después. La Radiancia retomada mientras se
    /// preparaba para un hechizo lo pedía dos veces (`Please Cast`): al acabarlo volvía a `Casting` sin ninguno que lanzar,
    /// y se quedaba quieta para siempre.
    /// </summary>
    private static void MuteSiblingWrites(Enemy enemy, HandoverFsm[] handover, HutongGames.PlayMaker.FsmState state) {
        foreach (var action in state.Actions) {
            if (!action.Enabled) {
                continue;
            }

            // Las que la ponen en cada fotograma no: siguen poniéndola de todos modos
            var (owner, fsmName, variable) = action switch {
                HutongGames.PlayMaker.Actions.SetFsmBool { everyFrame: false } set => (set.gameObject, set.fsmName, set.variableName),
                HutongGames.PlayMaker.Actions.SetFsmInt { everyFrame: false } set => (set.gameObject, set.fsmName, set.variableName),
                HutongGames.PlayMaker.Actions.SetFsmFloat { everyFrame: false } set => (set.gameObject, set.fsmName, set.variableName),
                HutongGames.PlayMaker.Actions.SetFsmString { everyFrame: false } set => (set.gameObject, set.fsmName, set.variableName),
                HutongGames.PlayMaker.Actions.SetFsmVector3 { everyFrame: false } set => (set.gameObject, set.fsmName, set.variableName),
                _ => default
            };
            if (owner == null || string.IsNullOrEmpty(variable?.Value)) {
                continue;
            }

            var target = state.Fsm.GetOwnerDefaultTarget(owner);
            for (var i = 0; target != null && i < handover.Length && i < enemy.Fsms.Length; i++) {
                var fsm = enemy.Fsms[i];
                if (handover[i] == null || fsm == null || fsm.gameObject != target || fsm.Fsm == state.Fsm ||
                    !string.IsNullOrEmpty(fsmName?.Value) && fsm.FsmName != fsmName.Value) {
                    continue;
                }

                if (CameInHandover(handover[i], fsm.FsmVariables, variable.Value)) {
                    action.Enabled = false;
                    MutedSpawns.Add(action);
                }

                break;
            }
        }
    }

    /// <summary>Si el valor de esa variable llegó en el traspaso (solo caben las primeras de cada tipo).</summary>
    private static bool CameInHandover(HandoverFsm data, HutongGames.PlayMaker.FsmVariables variables, string name) {
        bool Within(HutongGames.PlayMaker.NamedVariable[] list, int count) {
            var index = Array.FindIndex(list, v => v.Name == name);
            return index >= 0 && index < count;
        }

        return Within(variables.BoolVariables, data.Bools.Length) || Within(variables.IntVariables, data.Ints.Length) ||
               Within(variables.FloatVariables, data.Floats.Length) ||
               Within(variables.StringVariables, data.Strings.Length) ||
               data.Vectors != null && Within(variables.Vector3Variables, data.Vectors.Length);
    }

    private static void UnmuteSpawns() {
        foreach (var action in MutedSpawns) {
            action.Enabled = true;
        }

        MutedSpawns.Clear();
        foreach (var (send, delay) in ShiftedDelays) {
            send.delay = delay;
        }

        ShiftedDelays.Clear();
    }

    // ---- Rayos de la Radiancia ----

    /// <summary>Avisos con retraso acortados un momento al retomar una ráfaga (ver <see cref="UnmuteSpawns"/>).</summary>
    private static readonly List<(HutongGames.PlayMaker.Actions.SendEventByName Send, HutongGames.PlayMaker.FsmFloat Delay)>
        ShiftedDelays = new();

    private static readonly System.Reflection.FieldInfo OneShotTimerField =
        typeof(HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle).GetField("timer", AnyInstance);

    /// <summary>La FSM de un rayo de la Radiancia: apagado, aviso, encendido y apagándose, según lo que le manda ella.</summary>
    private static bool IsBeam(PlayMakerFSM fsm) =>
        fsm != null && fsm.FsmName == "Control" && fsm.Fsm.GetState("Inert") != null && fsm.Fsm.GetState("Antic") != null &&
        fsm.Fsm.GetState("Fire") != null && fsm.Fsm.GetState("End") != null;

    /// <summary>
    /// Al retomar a la Radiancia, todos sus rayos apagados; la ráfaga que iba en marcha la pone después
    /// <see cref="ResumeBurst"/>. La lógica de cada rayo está parada en la marioneta, que solo copia cómo se ve: al
    /// retomarla seguía en «apagado» con el rayo encendido en pantalla, no hacía caso del aviso de apagarse y la ráfaga se
    /// quedaba encendida, haciendo daño, junto a las siguientes.
    /// </summary>
    private static void ResetBeams(Enemy enemy) {
        if (enemy.Root == null || !IsFinaleBoss(enemy.Root.name)) {
            return;
        }

        foreach (var fsm in enemy.Root.GetComponents<PlayMakerFSM>()) {
            // Los avisos a los rayos que se quedaron a medias cuando pasó a marioneta ya no valen
            if (Array.Exists(fsm.Fsm.States, state => BurstTarget(enemy, state) != null)) {
                fsm.Fsm.KillDelayedEvents();
            }
        }

        foreach (var beam in enemy.Root.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (IsBeam(beam)) {
                SetBeam(beam, "Inert");
            }
        }
    }

    /// <summary>
    /// El grupo de una ráfaga de rayos de la Radiancia (`Burst 1` a `3`). No se dibuja ni hace daño, pero su giro, al azar
    /// en cada ataque, es el que dice hacia dónde apuntan sus ocho rayos: sin copiarlo, cada jugador los veía (y los
    /// esquivaba) en direcciones distintas.
    /// </summary>
    private static bool IsBurstGroup(Enemy enemy, Transform child) =>
        IsFinaleBoss(enemy.Root.name) && child.parent != null && child.parent.name == "Eye Beam Glow" &&
        child.name.StartsWith("Burst ", StringComparison.Ordinal);

    private static void SetBeam(PlayMakerFSM beam, string state) {
        try {
            MarkStarted(beam);
            beam.Fsm.SetState(state);
        } catch (Exception e) {
            Log.Warn($"No se pudo poner el rayo {beam.name} en {state} ({e.GetType().Name} en {FirstFrame(e)})");
        }
    }

    /// <summary>El grupo de rayos al que manda ese estado de la Radiancia (null si no manda a ninguno).</summary>
    private static GameObject BurstTarget(Enemy enemy, HutongGames.PlayMaker.FsmState state) {
        if (enemy.Root == null || !IsFinaleBoss(enemy.Root.name)) {
            return null;
        }

        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.SendEventByName { sendEvent: { Value: "FIRE" } } send &&
                send.eventTarget?.gameObject?.GameObject?.Value is { } target && target != null &&
                target.transform.IsChildOf(enemy.Root.transform)) {
                return target;
            }
        }

        return null;
    }

    /// <summary>
    /// Antes de volver a entrar en una ráfaga que ya llevaba <paramref name="waited"/> segundos: lo que hizo al entrar
    /// (elegir hacia dónde apunta, avisar) no se repite, y lo que le queda (encender, apagar, el temblor, el sonido) sale a
    /// su hora. Repetida entera, su final caía encima de la ráfaga siguiente.
    /// </summary>
    private static void ShiftBurst(HutongGames.PlayMaker.FsmState state, float waited) {
        foreach (var action in state.Actions) {
            if (!action.Enabled || action is HutongGames.PlayMaker.Actions.Wait) {
                continue;
            }

            if (action is HutongGames.PlayMaker.Actions.SendEventByName send && send.delay.Value > waited) {
                ShiftedDelays.Add((send, send.delay));
                send.delay = send.delay.Value - waited;
                continue;
            }

            if (action is HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle sound && sound.delay.Value > waited) {
                continue;
            }

            action.Enabled = false;
            MutedSpawns.Add(action);
        }
    }

    /// <summary>La ráfaga retomada, por donde iba: apuntando igual y con sus rayos como los dejó su último aviso.</summary>
    private static void ResumeBurst(PlayMakerFSM fsm, HutongGames.PlayMaker.FsmState state, GameObject target, float waited) {
        var last = "";
        var lastDelay = -1f;
        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle { Enabled: true } sound) {
                OneShotTimerField?.SetValue(sound, waited);
            }

            // (los que quedaban por salir tienen ahora el retraso acortado: se mira si está silenciado, no el retraso)
            if (action is HutongGames.PlayMaker.Actions.SendEventByName { Enabled: false } send &&
                send.eventTarget?.gameObject?.GameObject?.Value == target && send.delay.Value > lastDelay) {
                last = send.sendEvent.Value;
                lastDelay = send.delay.Value;
            }
        }

        var beamState = last switch { "ANTIC" => "Antic", "FIRE" => "Fire", "END" => "End", _ => null };
        if (beamState == null) {
            return;
        }

        if (fsm.FsmVariables.FindFsmFloat("Rotation") is { } rotation) {
            target.transform.rotation = Quaternion.Euler(0f, 0f, rotation.Value);
        }

        foreach (var beam in target.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (IsBeam(beam)) {
                SetBeam(beam, beamState);
            }
        }

        Log.Info($"{fsm.name}: la ráfaga de {target.name} sigue en {beamState} (llevaba {waited:0.00} s)");
    }

    /// <summary>El prefab que usa una acción de crear (o null).</summary>
    /// <summary>
    /// El CreateObject de la misma FSM que crea el mismo prefab que guardó <c>PreSpawnGameObjects</c> en el array que
    /// usa esta acción; null si no hay.
    /// </summary>
    private static HutongGames.PlayMaker.Actions.CreateObject PreSpawnedCreator(GetNextPreSpawnedGameObject action) {
        var fsm = action.Fsm;
        var arrayName = action.storedArray?.Name;
        if (fsm == null || string.IsNullOrEmpty(arrayName)) {
            return null;
        }

        GameObject prefab = null;
        foreach (var state in fsm.States) {
            foreach (var other in state.Actions) {
                if (other is PreSpawnGameObjects pre && pre.storeArray?.Name == arrayName) {
                    prefab = pre.prefab?.Value;
                }
            }
        }

        if (prefab == null) {
            return null;
        }

        foreach (var state in fsm.States) {
            foreach (var other in state.Actions) {
                if (other is HutongGames.PlayMaker.Actions.CreateObject create && create.gameObject?.Value == prefab) {
                    return create;
                }
            }
        }

        return null;
    }

    private static GameObject SpawnPrefab(HutongGames.PlayMaker.FsmStateAction action) => action switch {
        HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPool spawn => spawn.gameObject?.Value,
        HutongGames.PlayMaker.Actions.CreateObject create => create.gameObject?.Value,
        _ => null
    };

    /// <summary>
    /// Un objeto que conoce la lógica del enemigo, por su nombre: en sus variables o en lo que ponen sus acciones
    /// `SetGameObject` (los prefabs que elige antes de crear).
    /// </summary>
    private static GameObject FindKnownObject(Enemy enemy, string name) {
        if (enemy.Fsms == null) {
            return null;
        }

        foreach (var fsm in enemy.Fsms) {
            if (fsm == null) {
                continue;
            }

            foreach (var variable in fsm.FsmVariables.GameObjectVariables) {
                if (variable.Value != null && variable.Value.name == name) {
                    return variable.Value;
                }
            }

            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is HutongGames.PlayMaker.Actions.SetGameObject set && set.gameObject?.Value != null &&
                        set.gameObject.Value.name == name) {
                        return set.gameObject.Value;
                    }

                    // El enemigo que saca un invocador que crea (las mosquitas del Rey Vengamosca)
                    if (action is HutongGames.PlayMaker.Actions.CreateObject create && create.gameObject?.Value != null &&
                        create.gameObject.Value.GetComponent<EnemySpawner>() is { enemyPrefab: { } released } &&
                        released.name == name) {
                        return released;
                    }
                }
            }
        }

        return null;
    }

    private void OnSpawned(HutongGames.PlayMaker.FsmStateAction action, GameObject spawned, bool pooled,
        string prefabName = null) {
        if (_spawningCopy || _takingOver || spawned == null || _session == null || !_session.CanSend ||
            !_enemyFsms.TryGetValue(action.Fsm, out var creator) || creator.Enemy.Puppet || creator.Enemy.DiedElsewhere) {
            return;
        }

        // Lo que crea al prepararse (cadáveres, piezas propias) ya lo crea cada PC por su cuenta; y lo solo visual hecho
        // con CreateObject suele quedarse como pieza escondida del enemigo, no es un efecto que se acabe solo
        var gameplay = IsGameplay(spawned);
        if (!creator.Enemy.Spawned && Time.unscaledTime - creator.Enemy.ScannedAt < PreparationSeconds || !pooled && !gameplay) {
            return;
        }

        var fsm = action.Fsm;
        var stateIndex = Array.IndexOf(fsm.States, action.State);
        var actionIndex = action.State != null ? Array.IndexOf(action.State.Actions, action) : -1;
        if (stateIndex < 0 || actionIndex < 0 || actionIndex > byte.MaxValue) {
            return;
        }

        var prefab = prefabName ?? SpawnPrefab(action)?.name ?? string.Empty;
        if (gameplay && spawned.GetComponent<HealthManager>() != null) {
            PruneCreatures();
            _creatures.Add(new CreatedCreature {
                Object = spawned, CreatorId = creator.Enemy.Id, FsmIndex = creator.Index, StateIndex = (ushort) stateIndex,
                ActionIndex = (byte) actionIndex, Prefab = prefab, Pooled = pooled
            });
        }

        // Un invocador: lo que saque (si su tirada sale) se envía como creado por la misma acción, con el prefab del
        // enemigo para que el otro PC cree ese y no otro invocador
        if (gameplay && spawned.GetComponent<EnemySpawner>() is { } spawner && spawner.enemyPrefab != null) {
            var enemyName = spawner.enemyPrefab.name;
            spawner.OnEnemySpawned += released => _active?.OnSpawned(action, released, pooled: false, enemyName);
        }

        if (!OthersInScene()) {
            return;
        }

        uint id = 0;
        if (gameplay) {
            // El pool lo recicló y lo volvió a sacar en el mismo frame, antes de que UpdateReal viera que se fue: la entrada
            // vieja se acaba (si no, dos entradas con el mismo objeto y dos copias en el otro PC)
            for (var i = _enemies.Count - 1; i >= 0; i--) {
                if (_enemies[i].Spawned && _enemies[i].Root == spawned) {
                    SendDespawn(_enemies[i].Id);
                    Forget(_enemies[i]);
                }
            }

            id = NextSpawnedId();
            var tracked = Track(spawned, id, pooled, puppet: false, _session.LocalId);
            tracked.Creator = creator.Enemy;
            NoteEnteredStates(tracked);
        }

        // Se envía al acabar el estado (o el frame): las acciones siguientes de su estado le ponen tamaño, giro o
        // dirección (la onda del Falso Caballero sale a 2,5; su golpe grande, a 2)
        if (_pendingSpawnCount == MaxPendingSpawns) {
            FlushSpawns();
        }

        _pendingSpawns[_pendingSpawnCount++] = new PendingSpawn {
            Object = spawned, CreatorId = creator.Enemy.Id, FsmIndex = creator.Index, StateIndex = (ushort) stateIndex,
            ActionIndex = (byte) actionIndex, Id = id, Prefab = prefab
        };
    }

    /// <summary>Apunta en qué estados con efectos está ya algo recién creado (ver <see cref="_enteredStates"/>).</summary>
    private void NoteEnteredStates(Enemy enemy) {
        foreach (var component in enemy.Fsms) {
            var fsm = component != null ? component.Fsm : null;
            // Lo nuevo aún no empezó: sus estados se avisan al entrar, como siempre
            if (fsm is { Started: true, ActiveState: { } state } && _soundFsms.ContainsKey(fsm)) {
                _enteredStates.Add((enemy.Id, fsm, state, RanTo(fsm, state)));
            }
        }
    }

    /// <summary>Quita de la lista los estados de eso creado y, si llegó a enviarse, los avisa.</summary>
    private void TakeEnteredStates(uint id, bool send) {
        for (var i = 0; id != 0 && i < _enteredStates.Count;) {
            var entered = _enteredStates[i];
            if (entered.Id != id) {
                i++;
                continue;
            }

            _enteredStates.RemoveAt(i);
            if (send) {
                OnFsmState(entered.Fsm, entered.State, entered.RanTo);
            }
        }
    }

    /// <summary>
    /// Envía lo creado que espera, como está ahora: posición, giro entero (el polvo y los chorros del juego son partículas
    /// giradas en X para salir hacia arriba; con solo el giro en Z salían hacia la cámara, quietos y estirados) y tamaño.
    /// </summary>
    private void FlushSpawns() {
        var count = _pendingSpawnCount;
        _pendingSpawnCount = 0;
        for (var i = 0; i < count; i++) {
            ref var pending = ref _pendingSpawns[i];
            var spawned = pending.Object;
            pending.Object = null;
            if (_session == null || !_session.CanSend) {
                TakeEnteredStates(pending.Id, send: false);
                continue;
            }

            // Ya se acabó (un efecto de un frame) y no es de juego: no hace falta copiarlo
            if (spawned == null || pending.Id == 0 && !spawned.activeInHierarchy) {
                TakeEnteredStates(pending.Id, send: false);
                continue;
            }

            var writer = _session.Begin(EnemySpawn);
            WriteSpawn(writer, pending.CreatorId, pending.FsmIndex, pending.StateIndex, pending.ActionIndex, pending.Prefab,
                pending.Id, spawned);
            _session.End();
            TakeEnteredStates(pending.Id, send: true);
            if (TestMode) {
                var position = spawned.transform.position;
                var angles = spawned.transform.eulerAngles;
                var scale = spawned.transform.localScale;
                Log.Info($"[TEST] creado {spawned.name} en ({position.x:0.0},{position.y:0.0}) giro={angles} " +
                         $"escala=({scale.x:0.00},{scale.y:0.00}) {DescribeSpawnFsms(spawned)}");
            }
        }
    }

    /// <summary>
    /// Al tomar un enemigo, las variables de objeto que una FSM aún tiene vacías y que rellena su estado inicial con
    /// búsquedas (su dueño, su padre, un hijo) se rellenan aquí, como si ese estado hubiera corrido. Las espadas de Xero
    /// (`xero_nail`) buscan en `Init` su punto de vuelta (`GetChild` del padre, «S1 Home») y luego se sueltan de Xero; en el
    /// PC que lo tomaba ese `Init` no había corrido, `Home` estaba vacío y poner `Home` fallaba en `DistanceFlySmooth`: las
    /// espadas se quedaban paradas. Si la pieza ya está suelta, su padre es el enemigo, de quien colgaba.
    /// </summary>
    private static void FillStartLookups(Enemy enemy, PlayMakerFSM fsm) {
        var start = fsm.Fsm.GetState(fsm.Fsm.StartState);
        if (start == null) {
            return;
        }

        foreach (var action in start.Actions) {
            if (action == null || !action.Enabled) {
                continue;
            }

            try {
                switch (action) {
                    case HutongGames.PlayMaker.Actions.GetOwner owner when owner.storeGameObject != null &&
                                                                           owner.storeGameObject.Value == null:
                        owner.storeGameObject.Value = fsm.gameObject;
                        break;
                    case HutongGames.PlayMaker.Actions.GetParent parent when parent.storeResult != null &&
                                                                             parent.storeResult.Value == null:
                        var child = fsm.Fsm.GetOwnerDefaultTarget(parent.gameObject);
                        parent.storeResult.Value = child == null ? null
                            : child.transform.parent != null ? child.transform.parent.gameObject : enemy.Root;
                        break;
                    case HutongGames.PlayMaker.Actions.GetChild getChild when getChild.storeResult != null &&
                                                                              getChild.storeResult.Value == null:
                    case HutongGames.PlayMaker.Actions.FindChild findChild when findChild.storeResult != null &&
                                                                                findChild.storeResult.Value == null:
                        action.Init(start);
                        action.OnEnter();
                        break;
                }
            } catch (Exception e) {
                Log.Warn($"{enemy.Root.name}/{fsm.FsmName}: no se pudo preparar {action.GetType().Name} de {start.Name} " +
                         $"({e.GetType().Name})");
            }
        }
    }

    /// <summary>Dónde falló: el primer método de la pila del error (para el registro), o su mensaje si no tiene pila.</summary>
    private static string FirstFrame(Exception e) {
        var frame = new System.Diagnostics.StackTrace(e).GetFrame(0)?.GetMethod();
        return frame != null ? $"{frame.DeclaringType?.Name}.{frame.Name}" : e.Message;
    }

    /// <summary>Lo creado, como está ahora: quién y con qué acción lo creó, su id, posición, giro, tamaño, velocidad y números.</summary>
    private void WriteSpawn(PacketWriter writer, uint creatorId, byte fsmIndex, ushort stateIndex, byte actionIndex,
        string prefab, uint id, GameObject spawned) {
        var transform = spawned.transform;
        var position = transform.position;
        var angles = transform.eulerAngles;
        var scale = transform.localScale;
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(creatorId);
        writer.WriteByte(fsmIndex);
        writer.WriteUShort(stateIndex);
        writer.WriteByte(actionIndex);
        writer.WriteString(prefab);
        writer.WriteUInt(id);
        writer.WriteFloat(position.x);
        writer.WriteFloat(position.y);
        writer.WriteFloat(angles.x);
        writer.WriteFloat(angles.y);
        writer.WriteFloat(angles.z);
        writer.WriteFloat(scale.x);
        writer.WriteFloat(scale.y);
        var velocity = spawned.TryGetComponent<Rigidbody2D>(out var body) ? body.velocity : Vector2.zero;
        writer.WriteFloat(velocity.x);
        writer.WriteFloat(velocity.y);
        WriteSpawnVariables(writer, spawned);
    }

    /// <summary>Cuánto se espera, desde que alguien entra en la sala, para enviarle lo ya creado (ver SendCreatedTo).</summary>
    private const float CreatedResendDelay = 2.5f;

    /// <summary>Quién entró en la sala y cuándo enviarle lo ya creado.</summary>
    private readonly Dictionary<ushort, float> _createdResendAt = new();

    private void UpdateCreatedResends() {
        if (_createdResendAt.Count == 0 || _session == null) {
            return;
        }

        List<ushort> due = null;
        foreach (var pair in _createdResendAt) {
            if (Time.unscaledTime >= pair.Value) {
                (due ??= new List<ushort>()).Add(pair.Key);
            }
        }

        if (due == null) {
            return;
        }

        foreach (var playerId in due) {
            _createdResendAt.Remove(playerId);
            foreach (var player in _session.Players) {
                if (player.Id == playerId && !player.IsLocal && player.Scene == _scene) {
                    SendCreatedTo(player);
                    if (_session.CanSend) {
                        SendParticlesTo(player);
                        SendPaintedTo(player);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A quien entra en la sala le llega como copia lo que la lógica de los enemigos que mueve este PC creó antes y sigue
    /// en ella (lo guardado en una variable con CreateObject que daña o tiene vida: el escudo de Markoth). Lo que se crea al
    /// prepararse el enemigo, o sin nadie más en la sala, no se envía; y en el PC de quien entra después el enemigo ya es
    /// marioneta y su lógica no lo crea. Al llegar juntos a la sala de Markoth en un Panteón, el escudo no salía en el
    /// invitado.
    /// </summary>
    private void SendCreatedTo(SessionPlayer player) {
        if (!_session.CanSend) {
            return;
        }

        var sent = new HashSet<GameObject>();
        foreach (var enemy in _enemies.ToArray()) {
            if (enemy.Puppet || enemy.Spawned || enemy.Root == null || enemy.Fsms == null || enemy.Health == null ||
                enemy.Health.isDead) {
                continue;
            }

            for (var f = 0; f < enemy.Fsms.Length && f <= byte.MaxValue; f++) {
                var fsm = enemy.Fsms[f];
                if (fsm == null) {
                    continue;
                }

                var states = fsm.FsmStates;
                for (var s = 0; s < states.Length && s <= ushort.MaxValue; s++) {
                    var actions = states[s].Actions;
                    for (var a = 0; a < actions.Length && a <= byte.MaxValue; a++) {
                        if (actions[a] is not HutongGames.PlayMaker.Actions.CreateObject create || create.storeObject == null ||
                            create.storeObject.IsNone) {
                            continue;
                        }

                        // Con la comparación de Unity: lo ya destruido no es null para C# (`is { }` lo dejaba pasar y
                        // activeInHierarchy fallaba con los Caballeros Vigía)
                        var made = create.storeObject.Value;
                        if (made == null || !made.activeInHierarchy || made.transform.IsChildOf(enemy.Transform) ||
                            !IsGameplay(made) || !sent.Add(made)) {
                            continue;
                        }

                        var tracked = _enemies.Find(e => e.Spawned && e.Root == made) ??
                                      Track(made, NextSpawnedId(), pooled: false, puppet: false, _session.LocalId);
                        Log.Info($"{enemy.Root.name}: {made.name} ya estaba creado; se envía a {player.Name}, que acaba de entrar");
                        var writer = BeginForEntrant(player, EnemySpawn);
                        WriteSpawn(writer, enemy.Id, (byte) f, (ushort) s, (byte) a, create.gameObject.Value?.name ?? string.Empty,
                            tracked.Id, made);
                        EndForEntrant();
                    }
                }
            }
        }

        SendCreaturesTo(player, sent);
    }

    /// <summary>
    /// Las criaturas vivas que sacaron los jefes antes de que entrara (los globos de Nosk alado, las crías). Solo le llegaban
    /// las que salieran después: a las otras no las veía ni podía golpearlas.
    /// </summary>
    private void SendCreaturesTo(SessionPlayer player, HashSet<GameObject> sent) {
        PruneCreatures();
        foreach (var creature in _creatures) {
            // Aunque a quien las sacó ya lo mueva otro PC (al entrar alguien, el jefe puede pasar a él): las criaturas siguen
            // con el PC que las creó
            if (!_byId.TryGetValue(creature.CreatorId, out var creator) || creator.Root == null || !sent.Add(creature.Object)) {
                continue;
            }

            var tracked = _enemies.Find(e => e.Spawned && e.Root == creature.Object);
            if (tracked == null) {
                tracked = Track(creature.Object, NextSpawnedId(), creature.Pooled, puppet: false, _session.LocalId);
                tracked.Creator = creator;
            } else if (tracked.Puppet) {
                continue;
            }

            Log.Info($"{creator.Root.name}: {creature.Object.name} ya estaba en la sala; se envía a {player.Name}, que acaba de entrar");
            var writer = BeginForEntrant(player, EnemyCreature);
            WriteSpawn(writer, creature.CreatorId, creature.FsmIndex, creature.StateIndex, creature.ActionIndex, creature.Prefab,
                tracked.Id, creature.Object);
            EndForEntrant();
        }
    }

    /// <summary>Una criatura con vida que creó la lógica de un enemigo de este PC, y con qué acción (ver SendCreaturesTo).</summary>
    private struct CreatedCreature {
        public GameObject Object;
        public uint CreatorId;
        public byte FsmIndex;
        public ushort StateIndex;
        public byte ActionIndex;
        public string Prefab;
        public bool Pooled;
    }

    private readonly List<CreatedCreature> _creatures = new();

    /// <summary>Quita las criaturas que ya no están (muertas, o de vuelta en su pool).</summary>
    private void PruneCreatures() {
        for (var i = _creatures.Count - 1; i >= 0; i--) {
            var created = _creatures[i].Object;
            if (created == null || !created.activeInHierarchy || created.GetComponent<HealthManager>() is not { } health ||
                health == null || health.isDead) {
                _creatures.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Mensaje para quien acaba de entrar. Solo el host puede enviar a uno en concreto; desde un invitado va a toda la sala,
    /// y quien ya lo tenía lo deja como está.
    /// </summary>
    private PacketWriter BeginForEntrant(SessionPlayer player, MessageType type) =>
        _session.IsHost ? _session.BeginTo(player, type) : _session.Begin(type);

    private void EndForEntrant() {
        if (_session.IsHost) {
            _session.EndTo();
        } else {
            _session.End();
        }
    }

    /// <summary>
    /// Los números de las FSM de lo creado, como se los dejó quien lo creó (la onda del Falso Caballero recibe su
    /// velocidad y su dirección con SetFsmFloat y SetFsmBool justo después de salir del pool). Lo solo visual corre solo
    /// en cada PC con su lógica: sin ellos, la copia se quedaba quieta echando chorros que dañaban en otro sitio y no se
    /// acababa nunca.
    /// </summary>
    private void WriteSpawnVariables(PacketWriter writer, GameObject spawned) {
        spawned.GetComponents(_spawnFsms);
        var fsmCount = Math.Min(_spawnFsms.Count, MaxSpawnFsms);
        writer.WriteByte((byte) fsmCount);
        for (var f = 0; f < fsmCount; f++) {
            var variables = _spawnFsms[f].FsmVariables;
            var floats = variables.FloatVariables;
            var floatCount = Math.Min(floats.Length, MaxEffectVars);
            writer.WriteByte((byte) floatCount);
            for (var i = 0; i < floatCount; i++) {
                writer.WriteFloat(floats[i].Value);
            }

            var ints = variables.IntVariables;
            var intCount = Math.Min(ints.Length, MaxEffectVars);
            writer.WriteByte((byte) intCount);
            for (var i = 0; i < intCount; i++) {
                writer.WriteInt(ints[i].Value);
            }

            var bools = variables.BoolVariables;
            var boolCount = Math.Min(bools.Length, MaxEffectVars);
            writer.WriteByte((byte) boolCount);
            for (var i = 0; i < boolCount; i++) {
                writer.WriteBool(bools[i].Value);
            }
        }

        _spawnFsms.Clear();
    }

    /// <summary>Lo mismo en la copia, antes de que su lógica empiece (empieza en el frame siguiente, como en el original).</summary>
    private void ReadSpawnVariables(PacketReader reader, GameObject copy) {
        copy.GetComponents(_spawnFsms);
        var fsmCount = reader.ReadByte();
        for (var f = 0; f < fsmCount; f++) {
            var variables = f < _spawnFsms.Count ? _spawnFsms[f].FsmVariables : null;
            var floatCount = reader.ReadByte();
            for (var i = 0; i < floatCount; i++) {
                var value = reader.ReadFloat();
                if (variables != null && i < variables.FloatVariables.Length) {
                    variables.FloatVariables[i].Value = value;
                }
            }

            var intCount = reader.ReadByte();
            for (var i = 0; i < intCount; i++) {
                var value = reader.ReadInt();
                if (variables != null && i < variables.IntVariables.Length) {
                    variables.IntVariables[i].Value = value;
                }
            }

            var boolCount = reader.ReadByte();
            for (var i = 0; i < boolCount; i++) {
                var value = reader.ReadBool();
                if (variables != null && i < variables.BoolVariables.Length) {
                    variables.BoolVariables[i].Value = value;
                }
            }
        }

        _spawnFsms.Clear();
    }

    /// <summary>Estado y algunos números de las FSM de lo creado.</summary>
    private string DescribeSpawnFsms(GameObject spawned) {
        var text = string.Empty;
        foreach (var fsm in spawned.GetComponents<PlayMakerFSM>()) {
            var speed = fsm.FsmVariables.FindFsmFloat("Speed");
            var bools = string.Concat(System.Linq.Enumerable.Select(fsm.FsmVariables.BoolVariables, b => $" {b.Name}={b.Value}"));
            text += $"[{fsm.FsmName}:{fsm.ActiveStateName}{(speed != null ? $" Speed={speed.Value:0.##}" : string.Empty)}{bools}]";
        }

        return text;
    }

    /// <summary>Si lo creado cuenta para el juego: hace daño al tocarlo o se le puede golpear.</summary>
    /// <summary>
    /// Lo que crea un enemigo y cuenta para el juego: tiene vida, daña, es un invocador de enemigos (`EnemySpawner`, el
    /// `Buzzer Summon` del Rey Vengamosca) o es un cristal del Cazador de Cristal (daña por FSM y se queda clavado en el
    /// suelo hasta romperse).
    /// </summary>
    private static bool IsGameplay(GameObject spawned) =>
        spawned.GetComponent<HealthManager>() != null || spawned.GetComponentInChildren<DamageHero>(true) != null ||
        spawned.GetComponent<EnemySpawner>() != null || HasCrystalForm(spawned);

    private static bool HasCrystalForm(GameObject spawned) {
        foreach (var fsm in spawned.GetComponents<PlayMakerFSM>()) {
            if (fsm != null && fsm.FsmName == "Crystal Form") {
                return true;
            }
        }

        return false;
    }

    private Enemy Track(GameObject root, uint id, bool pooled, bool puppet, ushort controller) {
        var health = root.GetComponent<HealthManager>();
        var enemy = new Enemy {
            Id = id,
            Health = health,
            Root = root,
            Transform = root.transform,
            Animator = root.GetComponent<tk2dSpriteAnimator>(),
            Body = root.GetComponent<Rigidbody2D>(),
            Renderer = root.GetComponent<Renderer>(),
            Collider = root.GetComponent<Collider2D>(),
            Damage = root.GetComponent<DamageHero>(),
            LastHp = health != null ? health.hp : 0,
            Spawned = true,
            Pooled = pooled,
            Controller = controller,
            ScannedAt = Time.unscaledTime
        };
        _enemies.Add(enemy);
        _byId[id] = enemy;
        if (health != null) {
            _byHealth[health] = enemy;
        }

        RegisterFsms(enemy);
        if (puppet) {
            SetPuppet(enemy, true);
            // Sin vida propia, un aguijonazo no pasa por HealthManager.Hit: su caja avisa aquí (el escupitajo del Gulka)
            if (health == null && root.GetComponent<Collider2D>() != null && root.GetComponent<NailCatcher>() == null) {
                root.AddComponent<NailCatcher>();
            }
        }

        return enemy;
    }

    /// <summary>
    /// Un aguijonazo o hechizo de este jugador tocó una copia sin vida propia (lo que crean los enemigos): si su lógica,
    /// parada aquí, esperaba ese golpe (devolver el escupitajo del Gulka o devolver/romper el cristal del Cazador de
    /// Cristal), el aviso va al PC que la mueve.
    /// </summary>
    internal static void OnNailTouch(GameObject root, bool nail = true) {
        var sync = _active;
        if (sync?._session == null) {
            return;
        }

        foreach (var enemy in sync._enemies) {
            if (enemy.Root == root) {
                if (enemy.Puppet) {
                    sync.ForwardNailTriggers(enemy, root, nail);
                }

                return;
            }
        }
    }

    private void OnSpawn(SessionPlayer from, PacketReader reader) => OnSpawn(from, reader, existing: false);

    /// <param name="existing">Ya estaba en la sala cuando entró este PC (ver SendCreaturesTo): vale mueva quien mueva a su
    /// creador.</param>
    private void OnSpawn(SessionPlayer from, PacketReader reader, bool existing) {
        var sceneHash = reader.ReadUShort();
        var creatorId = reader.ReadUInt();
        var fsmIndex = reader.ReadByte();
        var stateIndex = reader.ReadUShort();
        var actionIndex = reader.ReadByte();
        var prefabName = reader.ReadName(128);
        var id = reader.ReadUInt();
        var position = new Vector3(reader.ReadFloat(), reader.ReadFloat(), 0f);
        var rotation = Quaternion.Euler(reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());
        var scaleX = reader.ReadFloat();
        var scaleY = reader.ReadFloat();
        var velocity = new Vector2(reader.ReadFloat(), reader.ReadFloat());
        // Lo solo visual se crea aunque este PC ya mueva al creador: el aviso pudo llegar justo después de tomarlo (con
        // retraso, la nube de la muerte del Falso Caballero no salía) y su lógica, que siguió desde más adelante, ya no
        // lo crea. Lo de juego no: este PC ya mueve su lógica y lo que cree será el original
        // (un creador ya destruido aquí, p. ej. al morir, sigue apuntado: sin él no hay a qué altura crearlo)
        // (el cadáver de una medusa que murió en otro PC tampoco crea nada aquí: lo suyo llega siempre como copia)
        var fromCorpse = _byId.TryGetValue(creatorId, out var creator) && creator.DiedElsewhere && creator.DecidingCorpse != null &&
                         creator.Fsms != null && fsmIndex < creator.Fsms.Length && creator.Fsms[fsmIndex] == creator.DecidingCorpse;
        if (sceneHash != _sceneHash || creator == null || creator.Root == null && !fromCorpse ||
            !creator.Puppet && id != 0 && !fromCorpse && !existing || creator.Fsms == null || fsmIndex >= creator.Fsms.Length ||
            creator.Fsms[fsmIndex] == null || id != 0 && (id & SpawnedIdFlag) == 0) {
            return;
        }

        var states = creator.Fsms[fsmIndex].FsmStates;
        if (stateIndex >= states.Length || actionIndex >= states[stateIndex].Actions.Length) {
            return;
        }

        // El mismo prefab que usa esa acción en la marioneta (es el mismo objeto del juego en todos los PCs)
        GameObject prefab;
        bool pooled;
        HutongGames.PlayMaker.FsmGameObject store;
        switch (states[stateIndex].Actions[actionIndex]) {
            case HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPool spawn:
                prefab = spawn.gameObject.Value;
                pooled = true;
                store = spawn.storeObject;
                break;
            case HutongGames.PlayMaker.Actions.CreateObject create:
                prefab = create.gameObject.Value;
                pooled = false;
                store = create.storeObject;
                break;
            case HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPool fling:
                prefab = fling.gameObject.Value;
                pooled = true;
                store = null;
                break;
            case HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolVel flingVel:
                prefab = flingVel.gameObject.Value;
                pooled = true;
                store = null;
                break;
            case HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolTime flingTime:
                prefab = flingTime.gameObject.Value;
                pooled = true;
                store = null;
                break;
            case HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTime overTime:
                prefab = overTime.gameObject.Value;
                pooled = true;
                store = null;
                break;
            case HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTimeV2 overTimeV2:
                prefab = overTimeV2.gameObject.Value;
                pooled = true;
                store = null;
                break;
            default:
                return;
        }

        // El prefab puede venir de una variable que ponen estados anteriores (el Elder Baldur elige en "Goop" o "Roller"
        // qué escupe y "Fire" saca del pool {Projectile}): en la marioneta esos estados no pasan, la variable seguía
        // vacía y no se creaba nada (el otro no veía sus disparos ni sus crías). Se busca por su nombre
        if (prefabName.Length > 0 && (prefab == null || prefab.name != prefabName)) {
            prefab = FindKnownObject(creator, prefabName) ?? prefab;
        }

        if (prefab == null) {
            return;
        }

        if (id != 0 && _byId.TryGetValue(id, out var previous)) {
            // Ya la tiene (lo ya creado que se reenvía a quien entra, ver SendCreatedTo, y que también le llegó al crearse):
            // se deja, en vez de quitarla y crearla otra vez (el escudo de Markoth desaparecía y aparecía de golpe)
            if (previous.Root != null && previous.Puppet) {
                return;
            }

            RemoveSpawned(previous);
        }

        // Se crea a la altura de la marioneta (la z del original puede no ser la de este PC)
        position.z = (fromCorpse ? creator.DecidingCorpse.transform : creator.Transform).position.z;
        GameObject copy;
        _spawningCopy = true;
        try {
            copy = pooled ? prefab.Spawn(position, rotation) : UnityEngine.Object.Instantiate(prefab, position, rotation);
        } finally {
            _spawningCopy = false;
        }

        if (copy == null) {
            return;
        }

        // La lógica de la marioneta lo apunta donde lo apunta la del original: sus efectos siguientes actúan sobre la
        // copia (p. ej. el Coleccionista mete el bicho en el tarro que acaba de lanzar)
        // (solo en la marioneta: si este PC ya mueve al creador, su variable es de su propia lógica)
        if (store != null && !store.IsNone && creator.Puppet) {
            // Lo que su propia lógica creó aquí antes de ser marioneta (si los dos PCs prepararon al enemigo a la vez) se
            // quita: la copia que sigue al original lo sustituye (si no, el escudo de Markoth salía dos veces)
            var own = store.Value;
            if (!pooled && own != null && own != copy && !_enemies.Exists(e => e.Root == own) &&
                !own.transform.IsChildOf(creator.Transform) && IsGameplay(own)) {
                UnityEngine.Object.Destroy(own);
            }

            store.Value = copy;
        }

        // El tamaño del original: el pool reutiliza objetos con el tamaño que les puso su último uso, y quien lo crea a
        // veces lo cambia después (la onda del Falso Caballero, a 2,5)
        copy.transform.localScale = new Vector3(scaleX, scaleY, copy.transform.localScale.z);
        ReadSpawnVariables(reader, copy);

        // La copia de un tarro del Coleccionista va vacía: su bicho lo suelta el original y llega como copia
        var jar = copy.GetComponent<SpawnJarControl>();
        if (jar != null) {
            JarEnemyField?.SetValue(jar, null);
        }

        // Solo visual: corre solo. De juego: copia que sigue al original (daña al tocarla; los golpes van al dueño)
        if (id != 0) {
            // Al reusar del pool, la caja poligonal pudo quedar encendida de un uso anterior
            if (copy.TryGetComponent<PolygonCollider2D>(out var copyPoly) &&
                prefab.TryGetComponent<PolygonCollider2D>(out var prefabPoly)) {
                copyPoly.enabled = prefabPoly.enabled;
            }

            Track(copy, id, pooled, puppet: true, from.Id);
            if (fromCorpse && copy.GetComponent<HealthManager>() != null) {
                copy.AddComponent<HeroCatcher>();
            }
        } else if (velocity.sqrMagnitude is > 0f and < float.PositiveInfinity && copy.TryGetComponent<Rigidbody2D>(out var body)) {
            // Su velocidad se la da otra acción al salir, que aquí no se repite
            body.velocity = velocity;
        }
    }

    private void SendDespawn(uint id) {
        if (!_session.CanSend || !OthersInScene()) {
            return;
        }

        var writer = _session.Begin(EnemyDespawn);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(id);
        _session.End();
    }

    private void OnDespawn(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        // La copia de un disparo chocó en otro PC (con su caballero o una pared): el original también se acaba
        if (sceneHash == _sceneHash && _byId.TryGetValue(id, out var original) && original.Spawned && !original.Puppet &&
            original.Root != null && original.Root.activeInHierarchy && original.Root.GetComponent<EnemyBullet>() != null) {
            if (original.Pooled) {
                original.Root.Recycle();
            } else {
                UnityEngine.Object.Destroy(original.Root);
            }

            return;
        }

        if (sceneHash == _sceneHash && _byId.TryGetValue(id, out var enemy) && enemy.Spawned && enemy.Puppet) {
            // Un tarro del Coleccionista se rompe solo al llegar abajo (y suelta aquí su bicho, que se sigue junto al
            // de allí); su copia va justo detrás del original, así que se deja acabar
            if (enemy.Root != null && enemy.Root.activeInHierarchy && enemy.Root.GetComponent<SpawnJarControl>() != null) {
                return;
            }

            RemoveSpawned(enemy);
        }
    }

    /// <summary>Quita la copia de algo creado en otro PC: vuelve a funcionar normal y al pool (o se destruye).</summary>
    private void RemoveSpawned(Enemy enemy) {
        Forget(enemy);
        if (enemy.Root == null) {
            return;
        }

        SetPuppet(enemy, false);
        if (enemy.Caged != null) {
            ReturnToCage(enemy.Caged);
        } else if (enemy.Pooled) {
            enemy.Root.Recycle();
        } else {
            UnityEngine.Object.Destroy(enemy.Root);
        }

        if (TestMode) {
            Log.Info($"[TEST] copia quitada {enemy.Root.name} {enemy.Id:x8} activa={enemy.Root.activeSelf}");
        }
    }

    /// <summary>Deja de seguir un objeto creado en combate.</summary>
    private void Forget(Enemy enemy) {
        if (TestMode && enemy.Spawned) {
            Log.Info($"[TEST] deja de seguir {(enemy.Root != null ? enemy.Root.name : "-")} {enemy.Id:x8} " +
                     $"marioneta={enemy.Puppet} activa={(enemy.Root != null && enemy.Root.activeInHierarchy)}");
        }

        _enemies.Remove(enemy);
        _byId.Remove(enemy.Id);
        if (enemy.Health != null) {
            _byHealth.Remove(enemy.Health);
        }

        if (enemy.Fsms != null) {
            foreach (var fsm in enemy.Fsms) {
                if (fsm != null) {
                    _enemyFsms.Remove(fsm.Fsm);
                    _soundFsms.Remove(fsm.Fsm);
                }
            }
        }
    }

    /// <summary>Al salir de la sala, las copias de lo creado en otro PC se quitan (las del pool no deben quedar paradas).</summary>
    private void RemoveSpawnedCopies() {
        for (var i = _enemies.Count - 1; i >= 0; i--) {
            var enemy = _enemies[i];
            if (enemy.Spawned && enemy.Puppet) {
                RemoveSpawned(enemy);
            }
        }
    }

    /// <summary>Reenvía el aviso al PC que mueve el enemigo; false si es una repetición de hace un momento.</summary>
    private bool ForwardEvent(Enemy enemy, byte fsmIndex, string eventName) {
        if (!_session.CanSend) {
            return false;
        }

        var key = (enemy.Id, fsmIndex, eventName);
        var now = Time.unscaledTime;
        if (_lastForward.TryGetValue(key, out var last) && now - last < EventForwardInterval) {
            return false;
        }

        _lastForward[key] = now;
        SendEventTo(enemy, fsmIndex, eventName, ControllerOf(enemy, _session.OwnerOf(_scene)), 0);
        return true;
    }

    /// <summary>
    /// Envía el aviso al PC que mueve el enemigo (según este PC). Si es este mismo (lo acaba de recibir y aún no lo ha
    /// tomado), se guarda para cuando lo tome: un mensaje a sí mismo no llega.
    /// </summary>
    private void SendEventTo(Enemy enemy, byte fsmIndex, string eventName, ushort target, byte hops) {
        if (target == _session.LocalId) {
            KeepPendingEvent(enemy, fsmIndex, eventName, _session.LocalId);
            return;
        }

        var writer = _session.Begin(EnemyEvent);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(enemy.Id);
        writer.WriteByte(fsmIndex);
        writer.WriteString(eventName);
        writer.WriteUShort(target);
        writer.WriteByte(hops);
        _session.End();
    }

    private static void KeepPendingEvent(Enemy enemy, byte fsmIndex, string eventName, ushort from) {
        enemy.PendingEvents ??= new List<(byte, string, float, ushort)>();
        // Los viejos se quitan antes de mirar el límite: un PC que nunca lo toma llenaba la lista y después se perdían
        // los nuevos aunque sí lo tomara
        var now = Time.unscaledTime;
        enemy.PendingEvents.RemoveAll(e => now - e.At > PendingEventSeconds);
        if (enemy.PendingEvents.Count < MaxPendingEvents) {
            enemy.PendingEvents.Add((fsmIndex, eventName, Time.unscaledTime, from));
        }
    }

    /// <summary>
    /// Orden de un controlador de batalla (o de su copia) a una marioneta. Esas órdenes no se reenvían: la copia del
    /// controlador se la da al enemigo en el PC que lo mueve. Pero si este PC ya lo mueve según el dueño y aún espera el
    /// traspaso para tomarlo, la orden no la atiende nadie: el PC de antes ya lo tiene parado y aquí aún está parado. Se
    /// guarda para cuando lo tome. Los Señores Mantis de la segunda fase esperan en `Sub Idle`, sin límite de tiempo, a
    /// que `Battle Sub` les diga qué hacer, y ese es justo un estado de reposo en el que cambian de PC: si la orden caía
    /// en el traspaso (más largo por internet), el señor se saltaba ese ataque y se quedaba quieto hasta su siguiente
    /// orden.
    /// </summary>
    private void OnControllerOrder(HutongGames.PlayMaker.Fsm sender, GameObject target, HutongGames.PlayMaker.FsmEvent fsmEvent) {
        if (_session == null || target == null || fsmEvent == null || string.IsNullOrEmpty(fsmEvent.Name) || sender == null ||
            !FsmStateSync.IsSharedController(sender) && !FsmStateSync.IsRemoteCopy(sender.GameObject)) {
            return;
        }

        target.GetComponents(OrderTargets);
        foreach (var component in OrderTargets) {
            if (component != null && !component.enabled && _enemyFsms.TryGetValue(component.Fsm, out var enemy) &&
                enemy.Enemy.Puppet && HandlesAnywhere(component.Fsm, fsmEvent.Name)) {
                KeepOrderForTakeOver(enemy.Enemy, enemy.Index, component.Fsm, fsmEvent.Name);
            }
        }

        OrderTargets.Clear();
    }

    private static readonly List<PlayMakerFSM> OrderTargets = new();

    private void KeepOrderForTakeOver(Enemy enemy, byte fsmIndex, HutongGames.PlayMaker.Fsm fsm, string eventName) {
        var controller = ControllerOf(enemy, _session.OwnerOf(_scene));
        if (TestMode) {
            Log.Info($"[TEST] orden {eventName} a la marioneta {enemy.Root.name} (la mueve {controller}, este PC " +
                     $"{_session.LocalId}, hace {Time.unscaledTime - enemy.LastSwitch:0.00} s del último cambio)");
        }

        if (controller != _session.LocalId) {
            return;
        }

        Log.Info($"{enemy.Root.name}/{fsm.Name}: {eventName} de su controlador mientras se toma, se atiende al tomarlo");
        KeepPendingEvent(enemy, fsmIndex, eventName, _session.LocalId);
    }

    /// <summary>Avisos guardados como mucho para cuando se toma un enemigo, y cuánto valen.</summary>
    private const int MaxPendingEvents = 8;

    private const float PendingEventSeconds = 3f;

    /// <summary>Veces que un aviso se pasa al siguiente PC si el que lo recibe ya no mueve el enemigo.</summary>
    private const byte MaxEventHops = 3;

    /// <summary>
    /// Un objeto de la sala de este PC mandó un aviso a todos. La lógica de las marionetas está parada y no lo oye: si
    /// alguna lo esperaba en su estado de ahora, se reenvía al PC que mueve ese enemigo, como los avisos directos. Así
    /// la zona de abajo del Tirano de Almas (PHASE 2) empieza su segunda fase aunque quien la mueve siga arriba; antes la
    /// fase solo empezaba si caía en ella el caballero del PC que la movía. Basta con que lo atienda en algún estado: el de
    /// la marioneta es el del último traspaso (o ninguno, si nunca la movió este PC) y quien decide es el estado del PC que
    /// la mueve. La Radiancia se quedaba en "Abyss Up" si subía primero un jugador que no era el que la movía.
    /// </summary>
    private void ForwardBroadcast(HutongGames.PlayMaker.Actions.SendEventByName send) {
        var targetKind = send.eventTarget?.target;
        if (_session == null || !_session.CanSend || _replaying || _playingFx || _spawningCopy ||
            FsmStateSync.IsApplyingRemote || targetKind != HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll &&
            targetKind != HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject) {
            return;
        }

        // Los de un enemigo son de su lógica y los de un controlador compartido pasan en todos los PCs. Los de la copia
        // de otro PC ya los manda ese PC con su original
        var sender = send.Fsm;
        var eventName = send.sendEvent?.Value;
        if (sender == null || string.IsNullOrEmpty(eventName) || FsmStateSync.IsSharedController(sender) ||
            FsmStateSync.IsRemoteCopy(sender.GameObject)) {
            return;
        }

        // Los de un enemigo que mueve este PC, a otro que mueve otro PC: allí la lógica del primero está parada y no se lo
        // manda. Markoth (lo movía un PC) mandaba su ATTACK CW al escudo (lo movía el que lo creó) y esperaba su SHIELD
        // END: ninguno llegaba y Markoth se quedaba quieto en el aire, a mitad de su ataque, para siempre (reporte del
        // 18/12). Los dirigidos a un objeto van siempre (la copia del escudo no cuelga de Markoth); los que van a todos,
        // solo a su pieza (lo que cuelga de él o de lo que cuelga él): entre enemigos sueltos ya pasan en el PC que los
        // mueve
        Enemy senderEnemy = null;
        if (_enemyFsms.TryGetValue(sender, out var senderEntry)) {
            senderEnemy = senderEntry.Enemy;
            if (senderEnemy.Puppet || senderEnemy.Root == null) {
                return;
            }
        }

        // Ni los de una pieza de un enemigo que mueve otro PC: allí su pieza hace lo mismo con su lógica de verdad. La
        // aguja de Hornet sigue aquí su recorrido sin velocidad (la de verdad la lanza el PC que la mueve), acababa medio
        // segundo después de salir y su NEEDLE RETURN le llegaba al PC de Hornet mientras la suya aún volaba: Hornet la
        // recogía antes de tiempo y la aguja desaparecía en el aire sin volver (issue #7). Un enemigo que este PC mueve no:
        // el escudo de Markoth cuelga de Markoth aunque Markoth sea aquí marioneta
        if (senderEnemy == null && IsPuppetPart(sender.GameObject)) {
            return;
        }

        // A un objeto concreto: el TAKE DAMAGE que el tajo del aguijón (su FSM damages_enemy) manda a lo que golpea.
        // PlayMaker solo se lo da a las FSM encendidas, y las de una marioneta están paradas: el Rey Vengamosca no se
        // soltaba de su percha ni soltaba a Zote si le pegaba un jugador que no lo movía
        GameObject targetObject = null;
        var toChildren = false;
        if (targetKind == HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject) {
            targetObject = sender.GetOwnerDefaultTarget(send.eventTarget.gameObject);
            toChildren = send.eventTarget.sendToChildren?.Value == true;
            if (targetObject == null) {
                return;
            }
        }

        foreach (var enemy in _enemies) {
            if (!enemy.Puppet || enemy.Fsms == null || enemy.Health != null && enemy.Health.isDead || enemy == senderEnemy) {
                continue;
            }

            for (var i = 0; i < enemy.Fsms.Length && i <= byte.MaxValue; i++) {
                var fsm = enemy.Fsms[i];
                if (fsm != null && targetObject != null && fsm.gameObject != targetObject &&
                    (!toChildren || !fsm.transform.IsChildOf(targetObject.transform))) {
                    continue;
                }

                if (fsm != null && !fsm.enabled && HandlesAnywhere(fsm.Fsm, eventName) &&
                    (senderEnemy == null || targetObject != null || IsPieceOf(enemy, senderEnemy))) {
                    // Una explosión lo manda en cada fotograma mientras lo toca: se apunta solo lo que se envía
                    if (ForwardEvent(enemy, (byte) i, eventName)) {
                        Log.Info($"{enemy.Root.name}/{fsm.FsmName}: {eventName} de {sender.GameObjectName}, al PC que lo mueve");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Si uno de los dos enemigos es pieza del otro: cuelga de él o una de sus FSM lo guarda en una variable. El escudo de
    /// Markoth va suelto en la sala; Markoth lo guarda en `Shield 1` y el escudo a Markoth en `Parent`.
    /// </summary>
    private static bool IsPieceOf(Enemy target, Enemy sender) {
        if (target == sender || target.Root == null || sender.Root == null) {
            return false;
        }

        var targetRoot = target.Root.transform;
        var senderRoot = sender.Root.transform;
        return targetRoot.IsChildOf(senderRoot) || senderRoot.IsChildOf(targetRoot) || Remembers(sender, target.Root) ||
               Remembers(target, sender.Root);
    }

    /// <summary>Si alguna FSM del enemigo guarda ese objeto en una variable.</summary>
    private static bool Remembers(Enemy enemy, GameObject other) {
        foreach (var fsm in enemy.Fsms ?? Array.Empty<PlayMakerFSM>()) {
            if (fsm == null) {
                continue;
            }

            foreach (var variable in fsm.FsmVariables.GameObjectVariables) {
                if (variable.Value == other) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Si el objeto es (o cuelga de) una pieza de un enemigo que mueve otro PC.</summary>
    private bool IsPuppetPart(GameObject sender) {
        if (sender == null) {
            return false;
        }

        var transform = sender.transform;
        foreach (var enemy in _enemies) {
            if (!enemy.Puppet || enemy.Parts == null) {
                continue;
            }

            foreach (var part in enemy.Parts) {
                if (part?.Transform != null && (transform == part.Transform || transform.IsChildOf(part.Transform))) {
                    return true;
                }
            }
        }

        return false;
    }

    private static readonly Dictionary<(HutongGames.PlayMaker.Fsm, string), bool> HandlesAnywhereCache = new();

    /// <summary>Si el evento cambia el estado de la FSM desde alguno de sus estados (o es global).</summary>
    private static bool HandlesAnywhere(HutongGames.PlayMaker.Fsm fsm, string eventName) {
        if (HandlesAnywhereCache.TryGetValue((fsm, eventName), out var cached)) {
            return cached;
        }

        var handles = false;
        foreach (var transition in fsm.GlobalTransitions) {
            handles |= transition.EventName == eventName;
        }

        foreach (var state in fsm.States) {
            foreach (var transition in state.Transitions) {
                handles |= transition.EventName == eventName;
            }
        }

        if (HandlesAnywhereCache.Count > 1024) {
            HandlesAnywhereCache.Clear();
        }

        HandlesAnywhereCache[(fsm, eventName)] = handles;
        return handles;
    }

    /// <summary>Si el evento cambia el estado de la FSM desde donde está (transición del estado o global).</summary>
    private static bool Handles(HutongGames.PlayMaker.Fsm fsm, string eventName) {
        foreach (var transition in fsm.GlobalTransitions) {
            if (transition.EventName == eventName) {
                return true;
            }
        }

        var state = fsm.ActiveState;
        if (state == null) {
            return false;
        }

        foreach (var transition in state.Transitions) {
            if (transition.EventName == eventName) {
                return true;
            }
        }

        return false;
    }

    private void OnEnemyEvent(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var fsmIndex = reader.ReadByte();
        var eventName = reader.ReadName(128);
        var target = reader.ReadUShort();
        var hops = reader.ReadByte();
        // Solo lo atiende el PC al que iba (si no, al cambiar quién lo mueve podrían atenderlo dos o ninguno)
        if (sceneHash != _sceneHash || target != _session.LocalId || !_byId.TryGetValue(id, out var enemy) ||
            enemy.Fsms == null || fsmIndex >= enemy.Fsms.Length || enemy.Fsms[fsmIndex] == null) {
            return;
        }

        if (!enemy.Puppet) {
            var fsm = enemy.Fsms[fsmIndex];
            if (eventName == RemoteDamageEvent) {
                ApplyRemoteDamage(enemy, fsm, from);
            } else {
                PrepareRemoteNail(enemy, fsm, eventName, from);
                fsm.SendEvent(eventName);
            }

            return;
        }

        // Ya no lo mueve este PC (cambió justo al enviarlo): se pasa al que lo mueve ahora, o se guarda si este PC
        // está a punto de tomarlo. Antes se perdía: el BATTLE START de la arena del Campeón Fallido no llegaba a nadie
        // y el jefe se quedaba dormido para siempre
        var controller = ControllerOf(enemy, _session.OwnerOf(_scene));
        // Si ya volvió una vez al que lo envió (cada uno cree que lo mueve el otro: el cambio aún no ha llegado a los
        // dos), se guarda aquí por si este PC lo toma, en vez de ir y venir sin que nadie lo atienda
        if (controller == _session.LocalId || controller == from.Id && hops > 0) {
            KeepPendingEvent(enemy, fsmIndex, eventName, from.Id);
        } else if (hops < MaxEventHops && _session.CanSend) {
            Log.Info($"{enemy.Root.name}/{enemy.Fsms[fsmIndex].FsmName}: {eventName} llegó y ya no lo mueve este PC: " +
                     $"pasa al {controller}");
            SendEventTo(enemy, fsmIndex, eventName, controller, (byte) (hops + 1));
        }
    }

    // =====================================================================================================
    // Piezas que se mueven aparte (aguja de Hornet, mazas, brazos...)
    // =====================================================================================================

    /// <summary>
    /// Hijos del enemigo con animación propia o que hacen daño (y sin vida propia: esos son otro enemigo). Su lógica es la
    /// del enemigo, parada en las marionetas, así que su posición, giro, si se ven y su animación vienen del que lo mueve.
    /// </summary>
    private static void CollectParts(Enemy enemy) {
        List<Part> parts = null;
        enemy.Detachable = DetachablePieces(enemy);
        foreach (var child in enemy.Root.GetComponentsInChildren<Transform>(true)) {
            if (child == enemy.Transform || child.GetComponent<HealthManager>() != null || IsDetachable(enemy, child)) {
                continue;
            }

            // También su cadáver aunque no tenga animación propia: tras morir se sigue un rato (ver CorpseFollowSeconds)
            var animator = child.GetComponent<tk2dSpriteAnimator>();
            if (animator == null && child.GetComponent<DamageHero>() == null &&
                !child.name.StartsWith("Corpse", StringComparison.Ordinal) && !IsBurstGroup(enemy, child)) {
                continue;
            }

            parts ??= new List<Part>();
            parts.Add(new Part {
                Transform = child, Animator = animator, Collider = child.GetComponent<Collider2D>(),
                Renderer = child.GetComponent<Renderer>(), Damage = child.GetComponent<DamageHero>(),
                IsCorpse = child.name.StartsWith("Corpse", StringComparison.Ordinal),
                OwnLogic = child.name.StartsWith("Corpse", StringComparison.Ordinal) && child.GetComponent<PlayMakerFSM>() != null
            });
            if (parts.Count == MaxParts) {
                break;
            }
        }

        enemy.Parts = parts?.ToArray();
    }

    /// <summary>
    /// Los hijos que la lógica del propio enemigo suelta en la sala (`SetParent` a nada): la hoja y el fondo de las Gulkas
    /// (`Cover` y `Under`). Las piezas que cuelgan de él van por su sitio en la lista de hijos, y esa lista se hace al
    /// registrarlo: si en un PC ya las había soltado y en el otro no, las listas no coincidían y cada uno aplicaba lo de
    /// una pieza a otra (en greenpath, la hoja de una Gulka apagada en un PC y su escupitajo encendido en el otro). Estas
    /// van siempre como piezas de fuera, por la variable que las apunta, estén sueltas o no.
    /// </summary>
    private static HashSet<Transform> DetachablePieces(Enemy enemy) {
        HashSet<Transform> pieces = null;
        foreach (var fsm in enemy.Root.GetComponents<PlayMakerFSM>()) {
            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is not HutongGames.PlayMaker.Actions.SetParent { parent.Value: null } setParent ||
                        setParent.gameObject.OwnerOption != HutongGames.PlayMaker.OwnerDefaultOption.SpecifyGameObject) {
                        continue;
                    }

                    // La variable la rellena su estado inicial, que en un PC donde ya era marioneta no se ejecutó: vacía,
                    // la pieza se buscaba como hija normal allí y como suelta en el otro, las listas no coincidían y a cada
                    // pieza le llegaba lo de otra. El cuerpo del Hollow Knight (`Battle Corpse`) recibía la posición de
                    // otra pieza y aparecía fuera de la arena al morir (issue #25). Vacía, se busca qué hijo le pone su FSM
                    var piece = setParent.gameObject.GameObject.Value ??
                                ChildStoredIn(enemy, fsm, setParent.gameObject.GameObject.Name);
                    if (piece != null && piece != enemy.Root && piece.transform.IsChildOf(enemy.Transform)) {
                        (pieces ??= new HashSet<Transform>()).Add(piece.transform);
                    }
                }
            }
        }

        return pieces;
    }

    /// <summary>
    /// El hijo del enemigo que su FSM guarda en esa variable con <c>FindChild</c> (aunque aún no lo haya hecho), o null.
    /// </summary>
    private static GameObject ChildStoredIn(Enemy enemy, PlayMakerFSM fsm, string variable) {
        if (string.IsNullOrEmpty(variable)) {
            return null;
        }

        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                if (action is not HutongGames.PlayMaker.Actions.FindChild find || find.storeResult?.Name != variable ||
                    string.IsNullOrEmpty(find.childName?.Value) || fsm.Fsm.GetOwnerDefaultTarget(find.gameObject) != enemy.Root) {
                    continue;
                }

                foreach (var child in enemy.Root.GetComponentsInChildren<Transform>(true)) {
                    if (child != enemy.Transform && child.name == find.childName.Value) {
                        return child.gameObject;
                    }
                }
            }
        }

        return null;
    }

    private static bool IsDetachable(Enemy enemy, Transform transform) {
        if (enemy.Detachable == null) {
            return false;
        }

        for (var t = transform; t != null && t != enemy.Transform; t = t.parent) {
            if (enemy.Detachable.Contains(t)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Objetos de la sala que la lógica del enemigo mueve y enseña pero que no cuelgan de él: los apunta una variable
    /// de sus FSM, y a veces los suelta al prepararse (el rayo del Guardián de Cristal, su impacto y su bola de luz).
    /// Se siguen como sus piezas, identificados por esa variable porque su sitio en la sala puede no coincidir.
    /// </summary>
    private static void CollectExternalParts(Enemy enemy) {
        // Ya destruido (lo creado en combate, o la sala que se descarga): leer su escena lanzaba NullReferenceException
        // en GameObject.get_scene. Sus FSM sueltas (piezas que su lógica sacó de él, satélites) pueden seguir vivas
        if (enemy.Fsms == null || enemy.Root == null) {
            return;
        }

        List<Part> external = null;
        var hero = Knight.Instance;
        var enemyScene = enemy.Root.scene;
        for (var f = 0; f < enemy.Fsms.Length && f < 256; f++) {
            var fsm = enemy.Fsms[f];
            if (fsm == null) {
                continue;
            }

            if (enemy.FirstSatellite > 0 && f >= enemy.FirstSatellite) {
                external ??= new List<Part>();
                if (!external.Exists(part => part.Transform == fsm.transform)) {
                    external.Add(new Part { Key = (uint) (f << 16 | 0xFFFF) + 1, Transform = fsm.transform });
                }
            }

            var variables = fsm.FsmVariables.GameObjectVariables;
            for (var v = 0; v < variables.Length && v < 0xFFFF; v++) {
                var target = variables[v].Value;
                if (target == null || !SameRoom(target.scene, enemyScene) ||
                    hero != null && target.transform.IsChildOf(hero.transform)) {
                    continue;
                }

                // Lo que su lógica suelta va aquí aunque siga colgando de él (ver DetachablePieces)
                var detachable = enemy.Detachable != null && enemy.Detachable.Contains(target.transform);
                if (!detachable && (target.transform.IsChildOf(enemy.Transform) || IsEnemyObject(target.transform))) {
                    continue;
                }

                var animator = target.GetComponent<tk2dSpriteAnimator>();
                var renderer = target.GetComponent<Renderer>();
                var damage = target.GetComponent<DamageHero>();
                if (animator == null && damage == null && renderer is not MeshRenderer) {
                    continue;
                }

                external ??= new List<Part>();
                if (external.Exists(part => part.Transform == target.transform) ||
                    enemy.Parts != null && Array.Exists(enemy.Parts, part => part.Transform == target.transform)) {
                    continue;
                }

                external.Add(new Part {
                    Key = (uint) (f << 16 | v) + 1, Transform = target.transform, Animator = animator,
                    Collider = target.GetComponent<Collider2D>(), Renderer = renderer, Damage = damage
                });
                if (external.Count == MaxExternalParts) {
                    break;
                }
            }
        }

        if (external == null) {
            return;
        }

        if (enemy.Parts != null) {
            external.InsertRange(0, enemy.Parts);
        }

        enemy.Parts = external.ToArray();
    }

    /// <summary>
    /// Trampas de la sala que el enemigo dispara con un aviso a todos (las torretas del techo del Guardián de Cristal con
    /// LASER SHOOT): cada una apunta y espera al azar, así que solo deben funcionar en el PC que mueve al enemigo. Sus FSM
    /// pasan a ser del enemigo: en la marioneta se paran, sus efectos llegan como los suyos y su giro, rayos y
    /// animaciones se copian como piezas. Solo las que pueden hacer daño (las puertas de la arena van aparte).
    /// </summary>
    private void AddSatellites(Enemy enemy) {
        if (enemy.Fsms == null || enemy.Root == null) {
            return;
        }

        HashSet<string> events = null;
        HashSet<string> registered = null;
        HashSet<GameObject> direct = null;
        foreach (var fsm in enemy.Fsms) {
            if (fsm == null) {
                continue;
            }

            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    // Un aviso por registro va a los objetos de la sala que lo escuchan: Uumuu llama a su fábrica de medusas
                    // (`Jellyfish Spawner`) con SPAWN así. Sin esto la fábrica funcionaba solo en el PC que lo movía y sus
                    // medusas no llegaban a los demás (las veía y las sufría uno solo). Solo cuentan los que crean cosas
                    // (ver abajo): las burbujas del Recipiente Puro escuchan BLAST y van como efecto (EffectRegisterEvents)
                    if (action is HutongGames.PlayMaker.Actions.SendEventToRegister register &&
                        !string.IsNullOrEmpty(register.eventName?.Value)) {
                        (registered ??= new HashSet<string>()).Add(register.eventName.Value);
                        continue;
                    }

                    if (action is not HutongGames.PlayMaker.Actions.SendEventByName send ||
                        string.IsNullOrEmpty(send.sendEvent?.Value)) {
                        continue;
                    }

                    switch (send.eventTarget.target) {
                        case HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll:
                            (events ??= new HashSet<string>()).Add(send.sendEvent.Value);
                            break;
                        case HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject:
                        case HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObjectFSM:
                            // Un objeto de la sala al que avisa directamente (el que hace caer los barriles del Falso
                            // Caballero: SUMMON)
                            var receiver = fsm.Fsm.GetOwnerDefaultTarget(send.eventTarget.gameObject);
                            if (receiver != null && receiver != enemy.Root) {
                                (direct ??= new HashSet<GameObject>()).Add(receiver);
                            }

                            break;
                    }
                }
            }
        }

        var hero = Knight.Instance;
        var enemyScene = enemy.Root.scene;
        var notifiers = PiecesThatNotify(enemy, hero);
        if (events == null && direct == null && registered == null && notifiers == null) {
            return;
        }

        List<(uint Path, PlayMakerFSM Fsm)> found = null;
        foreach (var fsm in notifiers ?? (IEnumerable<PlayMakerFSM>) Array.Empty<PlayMakerFSM>()) {
            (found ??= new List<(uint, PlayMakerFSM)>()).Add((ScenePaths.StableHash(fsm.transform), fsm));
        }

        foreach (var fsm in PlayMakerFSM.FsmList) {
            var owner = fsm != null ? fsm.gameObject : null;
            if (owner == null || !SameRoom(owner.scene, enemyScene) || _enemyFsms.ContainsKey(fsm.Fsm) ||
                owner.transform.IsChildOf(enemy.Transform) || IsEnemyObject(owner.transform) ||
                hero != null && owner.transform.IsChildOf(hero.transform) || IsGrimmSpike(owner.transform) ||
                // Las trampas que dispara con un aviso a todos; o lo que, avisado por él, crea cosas que dañan (cada PC
                // las crearía al azar en otro sitio: los barriles caían distintos en cada uno)
                // También lo que escucha un aviso a todos y crea cosas que dañan sin dañar él mismo: `Barb Region` de Hornet en
                // los Bordes del Reino (SPAWN3) crea las púas; sin esto, en el PC que la mueve no se seguían y en los demás no
                // había (el aviso de un jefe vivo no se repite)
                !(events != null && Listens(fsm, events) &&
                  (owner.GetComponentInChildren<DamageHero>(true) != null || SpawnsGameplay(fsm)) ||
                  direct != null && direct.Contains(owner) && SpawnsGameplay(fsm) ||
                  registered != null && Listens(fsm, registered) && SpawnsGameplay(fsm)) ||
                // No los controladores de combate (el del Coliseo contiene enemigos; ya los lleva un PC para todos)
                owner.GetComponentsInChildren<HealthManager>(true).Length > 0 || FsmStateSync.IsSharedController(fsm.Fsm) ||
                found != null && found.Exists(entry => entry.Fsm == fsm)) {
                continue;
            }

            (found ??= new List<(uint, PlayMakerFSM)>()).Add((ScenePaths.StableHash(owner.transform), fsm));
        }

        if (found == null) {
            return;
        }

        // En el mismo orden en todos los PCs: los mensajes las identifican por su posición en la lista del enemigo
        found.Sort((a, b) => a.Path != b.Path ? a.Path.CompareTo(b.Path) : string.CompareOrdinal(a.Fsm.FsmName, b.Fsm.FsmName));
        var first = enemy.Fsms.Length;
        var count = Math.Min(found.Count, Math.Min(MaxSatellites, byte.MaxValue - first));
        if (count <= 0) {
            return;
        }

        var fsms = new PlayMakerFSM[first + count];
        Array.Copy(enemy.Fsms, fsms, first);
        for (var i = 0; i < count; i++) {
            fsms[first + i] = found[i].Fsm;
        }

        enemy.Fsms = fsms;
        enemy.FirstSatellite = first;
        for (var i = first; i < fsms.Length; i++) {
            RegisterFsm(enemy, i);
            if (enemy.Puppet && fsms[i].enabled) {
                Pause(enemy, fsms[i]);
                fsms[i].enabled = false;
                enemy.Disabled.Add(fsms[i]);
            }
        }

        Log.Info($"{enemy.Root.name}: {count} trampas de la sala van con él");
    }

    /// <summary>
    /// Piezas sueltas del enemigo, con lógica propia, que le avisan de cuándo seguir. La aguja de Hornet vuela con su FSM
    /// y al volver manda NEEDLE RETURN, que Hornet espera en `Thrown`. Era de la sala, así que su lógica corría en todos los
    /// PCs: en el que no movía a Hornet volvía sola a los 0,3 s (sin la velocidad, que la pone Hornet) y encendía el hilo con
    /// la aguja aún saliendo, que se veía estirada; y si Hornet cambiaba de PC durante el lanzamiento, la aguja del nuevo ya
    /// había vuelto, nadie mandaba NEEDLE RETURN y Hornet se quedaba quieta para siempre. Ahora va con Hornet: solo corre en
    /// el PC que la mueve y el que la toma sigue desde el mismo punto del vuelo.
    /// Se buscan por las variables del enemigo que apuntan a ellas (están apagadas casi siempre, y apagadas no salen en
    /// <see cref="PlayMakerFSM.FsmList"/>): tienen que hacer daño, no ser un enemigo y avisar a todos con un evento que
    /// espera alguna FSM del enemigo.
    /// </summary>
    private List<PlayMakerFSM> PiecesThatNotify(Enemy enemy, HeroController hero) {
        HashSet<string> waits = null;
        List<GameObject> referenced = null;
        var enemyScene = enemy.Root.scene;
        foreach (var fsm in enemy.Fsms) {
            if (fsm == null) {
                continue;
            }

            foreach (var state in fsm.FsmStates) {
                foreach (var transition in state.Transitions) {
                    if (!string.IsNullOrEmpty(transition.EventName) && transition.EventName != "FINISHED") {
                        (waits ??= new HashSet<string>()).Add(transition.EventName);
                    }
                }
            }

            foreach (var variable in fsm.FsmVariables.GameObjectVariables) {
                var target = variable.Value;
                if (target == null || !SameRoom(target.scene, enemyScene) || target.transform.IsChildOf(enemy.Transform) ||
                    IsEnemyObject(target.transform) || hero != null && target.transform.IsChildOf(hero.transform) ||
                    target.GetComponent<DamageHero>() == null || target.GetComponentsInChildren<HealthManager>(true).Length > 0 ||
                    referenced != null && referenced.Contains(target)) {
                    continue;
                }

                (referenced ??= new List<GameObject>()).Add(target);
            }
        }

        if (waits == null || referenced == null) {
            return null;
        }

        List<PlayMakerFSM> pieces = null;
        foreach (var target in referenced) {
            foreach (var fsm in target.GetComponents<PlayMakerFSM>()) {
                // Sin iniciar (nunca encendida desde que cargó la sala) sus acciones aún no existen
                if (fsm == null || fsm.Fsm == null || !fsm.Fsm.Initialized || _enemyFsms.ContainsKey(fsm.Fsm) ||
                    FsmStateSync.IsSharedController(fsm.Fsm) || !BroadcastsAny(fsm, waits)) {
                    continue;
                }

                (pieces ??= new List<PlayMakerFSM>()).Add(fsm);
                Log.Info($"{enemy.Root.name}: {target.name}/{fsm.FsmName} le avisa de cuándo seguir: va con él");
            }
        }

        return pieces;
    }

    /// <summary>Si la FSM manda a todos alguno de esos eventos.</summary>
    private static bool BroadcastsAny(PlayMakerFSM fsm, HashSet<string> events) {
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                if (action is HutongGames.PlayMaker.Actions.SendEventByName send &&
                    send.eventTarget?.target == HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll &&
                    !string.IsNullOrEmpty(send.sendEvent?.Value) && events.Contains(send.sendEvent.Value)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Si la FSM crea algo que daña o tiene vida (con el pool del juego o creándolo).</summary>
    private static bool SpawnsGameplay(PlayMakerFSM fsm) {
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                var prefab = action switch {
                    HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPool spawn => spawn.gameObject?.Value,
                    HutongGames.PlayMaker.Actions.CreateObject create => create.gameObject?.Value,
                    _ => null
                };
                if (prefab != null && IsGameplay(prefab)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Si el objeto es una trampa o un invocador que va con el enemigo (su lógica solo corre en el PC que lo mueve).</summary>
    private static bool IsSatellite(Enemy enemy, GameObject target) {
        if (enemy.FirstSatellite <= 0 || enemy.SatellitesReleased || target == null) {
            return false;
        }

        for (var i = enemy.FirstSatellite; i < enemy.Fsms.Length; i++) {
            if (enemy.Fsms[i] != null && enemy.Fsms[i].gameObject == target) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Muerto el enemigo, sus trampas vuelven a ser de la sala en cada PC y lo que estaban enseñando se apaga: el que lo
    /// movía deja de enviar sus piezas, y en las marionetas se quedaría un rayo a medias.
    /// </summary>
    private static void ReleaseSatellites(Enemy enemy) {
        if (enemy.FirstSatellite <= 0 || enemy.SatellitesReleased) {
            return;
        }

        enemy.SatellitesReleased = true;
        if (!enemy.Puppet) {
            return;
        }

        for (var i = enemy.FirstSatellite; i < enemy.Fsms.Length; i++) {
            var satellite = enemy.Fsms[i];
            if (satellite == null || !enemy.Disabled.Remove(satellite)) {
                continue;
            }

            var paused = enemy.PausedFsms.FindIndex(entry => entry.Fsm == satellite);
            if (paused >= 0) {
                satellite.Fsm.RestartOnEnable = enemy.PausedFsms[paused].Restart;
                enemy.PausedFsms.RemoveAt(paused);
            }

            satellite.enabled = true;
            if (satellite.TryGetComponent<AudioSource>(out var audio)) {
                audio.Stop();
            }
        }

        // Lo que enseñaban se apaga, y su choque también: un rayo a medias seguía visible y dañando al que lo tocaba
        // (el animador de tk2d también se para, porque si seguía en el bucle del rayo volvía a encender su caja; los
        // hijos incluyen el brillo `Beam Glow` y las partículas del impacto)
        foreach (var part in enemy.Parts ?? Array.Empty<Part>()) {
            if (part.Key == 0 || part.Transform == null) {
                continue;
            }

            part.Pending?.Clear();
            part.HasWanted = false;
            if (part.Animator != null) {
                part.Animator.Stop();
            }

            foreach (var renderer in part.Transform.GetComponentsInChildren<Renderer>(true)) {
                renderer.enabled = false;
            }

            if (part.Damage != null || part.Transform.GetComponentInChildren<DamageHero>(true) != null) {
                foreach (var collider in part.Transform.GetComponentsInChildren<Collider2D>(true)) {
                    collider.enabled = false;
                }
            }

            foreach (var particles in part.Transform.GetComponentsInChildren<ParticleSystem>(true)) {
                particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }

    /// <summary>
    /// Si las dos escenas son de la misma sala: la misma, o la sala y su escena adicional (los jefes suelen estar en
    /// una "_boss" aparte, como Mines_18 y Mines_18_boss). No la sala que se está descargando al cambiar de sala.
    /// </summary>
    private static bool SameRoom(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.Scene enemyScene) {
        if (scene == enemyScene) {
            return true;
        }

        if (!scene.isLoaded || scene.buildIndex < 0) {
            return false;
        }

        return enemyScene.name.StartsWith(scene.name + "_", StringComparison.Ordinal) ||
               scene.name.StartsWith(enemyScene.name + "_", StringComparison.Ordinal);
    }

    /// <summary>
    /// Si el objeto es un enemigo o cuelga de uno. También desactivado: GetComponentInParent no mira los objetos
    /// inactivos (los Señores Mantis están apagados hasta que empieza su combate).
    /// </summary>
    internal static bool IsEnemyObject(Transform transform) {
        for (var t = transform; t != null; t = t.parent) {
            if (t.GetComponent<HealthManager>() != null) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Si la FSM cambia de estado con alguno de esos avisos.</summary>
    private static bool Listens(PlayMakerFSM fsm, HashSet<string> events) {
        foreach (var transition in fsm.FsmGlobalTransitions) {
            if (events.Contains(transition.EventName)) {
                return true;
            }
        }

        foreach (var state in fsm.FsmStates) {
            foreach (var transition in state.Transitions) {
                if (events.Contains(transition.EventName)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Estado de las piezas de los enemigos que mueve este PC (solo las que cambiaron, o todas de vez en cuando).</summary>
    private void SendParts(uint tick) {
        PacketWriter writer = null;
        var enemyCountPosition = 0;
        var enemyCount = 0;
        var keepAlive = tick - _lastPartsKeepAlive >= KeepAliveTicks;
        // De vez en cuando, también todos los objetos de la arena (por si se perdió algún cambio)
        if (tick - _lastLinkedRefresh >= LinkedRefreshTicks) {
            _lastLinkedRefresh = tick;
            _linkedRefreshDue = true;
        }

        if (keepAlive) {
            _lastPartsKeepAlive = tick;
        }

        var partCountPosition = -1;
        var partCount = 0;

        // Abre la entrada del enemigo (y un mensaje nuevo si hace falta) antes de escribir una pieza suya
        void BeginEntry(Enemy owner) {
            if (writer == null || writer.Position > PartsMessageLimit) {
                if (writer != null) {
                    FinishParts(writer, enemyCountPosition, enemyCount, partCountPosition, partCount);
                    partCountPosition = -1;
                    partCount = 0;
                }

                writer = _session.Begin(EnemyParts);
                writer.WriteUShort(_sceneHash);
                writer.WriteUInt(tick);
                enemyCountPosition = writer.Position;
                writer.WriteByte(0);
                enemyCount = 0;
            }

            if (partCountPosition < 0) {
                writer.WriteUInt(owner.Id);
                partCountPosition = writer.Position;
                writer.WriteByte(0);
                enemyCount++;
            }
        }

        foreach (var enemy in _enemies) {
            // Muerto, solo su cadáver y solo un rato: sale despedido con física, y algunos explotan (el Gruzzer
            // volátil); así cae y explota en el mismo sitio en todos los PCs
            var corpseOnly = enemy.ReportedDead;
            if (corpseOnly && enemy.CorpseFollows) {
                // Murió en otro PC: su cadáver lo envía aquel
                continue;
            }

            // (muerto, el juego suele destruir el enemigo; su cadáver ya se soltó y sigue)
            if (enemy.Puppet ||
                (corpseOnly
                    ? enemy.Parts == null || Time.unscaledTime - enemy.DiedAt > CorpseFollowSeconds
                    : enemy.Root == null || !enemy.Root.activeInHierarchy)) {
                continue;
            }

            partCountPosition = -1;
            partCount = 0;
            // La forma de su caja: cuando cambia y, si alguna vez cambió, en los repasos (por si se perdió)
            if (!corpseOnly && ReadShape(enemy.Collider, out var shape)) {
                if (!enemy.ShapeKnown) {
                    enemy.ShapeKnown = true;
                    enemy.ShapeSent = shape;
                } else if (shape != enemy.ShapeSent || enemy.ShapeChanged && (keepAlive || enemy.SendFull)) {
                    enemy.ShapeChanged = true;
                    enemy.ShapeSent = shape;
                    BeginEntry(enemy);
                    writer.WriteByte(RootShapeIndex);
                    writer.WriteFloat(shape.x);
                    writer.WriteFloat(shape.y);
                    writer.WriteFloat(shape.z);
                    writer.WriteFloat(shape.w);
                    partCount++;
                }
            }

            for (var i = 0; enemy.Parts != null && i < enemy.Parts.Length; i++) {
                var part = enemy.Parts[i];
                if (part.Transform == null || corpseOnly && !part.IsCorpse) {
                    continue;
                }

                var transform = part.Transform;
                var local = transform.localPosition;
                // Si está activa, si su caja de daño está encendida y si se dibuja (lo decide su lógica, parada en la copia;
                // p. ej. el rayo del Guardián de Cristal: se coloca, se estira hasta donde llega y se enciende al disparar)
                var flags = (byte) ((transform.gameObject.activeSelf ? 1 : 0) |
                                    (part.Collider != null && part.Collider.enabled ? 4 : 0) |
                                    (part.Renderer != null && part.Renderer.enabled ? 8 : 0) |
                                    (transform.parent == null ? 16 : 0));
                var scale = transform.localScale;
                var rotation = (ushort) Mathf.RoundToInt(Mathf.Repeat(transform.localEulerAngles.z, 360f) * 100f);
                ushort clip = ushort.MaxValue;
                byte frame = 0;
                var animator = part.Animator;
                if (animator != null && animator.CurrentClip != null) {
                    if (animator.CurrentClip != part.LastClipRef) {
                        part.LastClipRef = animator.CurrentClip;
                        var index = Array.IndexOf(animator.Library.clips, animator.CurrentClip);
                        part.ClipIndex = index < 0 ? ushort.MaxValue : (ushort) index;
                    }

                    clip = part.ClipIndex;
                    frame = (byte) Mathf.Clamp(animator.CurrentFrame, 0, 255);
                }

                // Las piezas de un jefe retenido dormido tampoco dañan (ver Capture)
                var damage = part.Damage != null && !enemy.WaitingWake ? (byte) Mathf.Clamp(part.Damage.damageDealt, 0, 255) : (byte) 0;
                if (!keepAlive && !enemy.SendFull && flags == part.Flags && local.x == part.X && local.y == part.Y && local.z == part.Z &&
                    scale.x == part.ScaleX && scale.y == part.ScaleY &&
                    rotation == part.Rotation &&
                    clip == part.Clip && frame == part.Frame && damage == part.DamageSent) {
                    continue;
                }

                part.DamageSent = damage;

                part.Flags = flags;
                part.X = local.x;
                part.Y = local.y;
                part.Z = local.z;
                part.ScaleX = scale.x;
                part.ScaleY = scale.y;
                part.Rotation = rotation;
                part.Clip = clip;
                part.Frame = frame;
                BeginEntry(enemy);
                if (part.Key != 0 || i >= MaxParts) {
                    writer.WriteByte(ExternalPartIndex);
                    writer.WriteUInt(part.Key);
                } else {
                    writer.WriteByte((byte) i);
                }

                writer.WriteByte(flags);
                writer.WriteFloat(local.x);
                writer.WriteFloat(local.y);
                writer.WriteFloat(local.z);
                writer.WriteFloat(scale.x);
                writer.WriteFloat(scale.y);
                writer.WriteUShort(rotation);
                writer.WriteUShort(clip);
                writer.WriteByte(frame);
                writer.WriteByte(damage);
                partCount++;
            }

            if (partCountPosition >= 0) {
                PatchByte(writer, partCountPosition, partCount);
            }
        }

        if (writer != null) {
            FinishParts(writer, enemyCountPosition, enemyCount, -1, 0);
        }
    }

    private void FinishParts(PacketWriter writer, int enemyCountPosition, int enemyCount, int partCountPosition, int partCount) {
        if (partCountPosition >= 0) {
            PatchByte(writer, partCountPosition, partCount);
        }

        PatchByte(writer, enemyCountPosition, enemyCount);
        _session.End();
    }

    private static void PatchByte(PacketWriter writer, int position, int value) {
        var end = writer.Position;
        writer.Seek(position);
        writer.WriteByte((byte) value);
        writer.Seek(end);
    }

    private void OnParts(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var sentTick = reader.ReadUInt();
        var enemyCount = reader.ReadByte();
        for (var e = 0; e < enemyCount; e++) {
            var id = reader.ReadUInt();
            var partCount = reader.ReadByte();
            _byId.TryGetValue(id, out var enemy);
            // Las copias de lo que crea un enemigo sin vida propia (el escudo de Markoth) también: antes solo las que tienen
            // vida, y la hoja del escudo, que su lógica aleja en el ataque, se quedaba pegada a Markoth en los demás PCs
            var alive = enemy != null && enemy.Puppet && (enemy.Health != null ? !enemy.Health.isDead : enemy.Root != null);
            var corpse = enemy != null && enemy.CorpseFollows && Time.unscaledTime - enemy.DiedAt <= CorpseFollowSeconds;
            var apply = sceneHash == _sceneHash && enemy?.Parts != null && (alive || corpse);
            var fromMover = sceneHash == _sceneHash && alive && ControllerOf(enemy, _session.OwnerOf(_scene)) == from.Id;
            if (fromMover) {
                ForgetSenderClock(enemy, from.Id);
            }

            for (var p = 0; p < partCount; p++) {
                int index = reader.ReadByte();
                if (index == RootShapeIndex) {
                    var shape = new Vector4(reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());
                    // Solo de quien lo mueve y nunca una más vieja que la última (el canal no es fiable)
                    if (fromMover && sentTick >= enemy.ShapeTick && ApplyShape(enemy.Collider, shape)) {
                        enemy.ShapeTick = sentTick;
                        enemy.ShapeSent = shape;
                        enemy.ShapeKnown = true;
                        enemy.ShapeChanged = true;
                    }

                    continue;
                }

                var key = index == ExternalPartIndex ? reader.ReadUInt() : 0u;
                var flags = reader.ReadByte();
                var x = reader.ReadFloat();
                var y = reader.ReadFloat();
                var z = reader.ReadFloat();
                var scaleX = reader.ReadFloat();
                var scaleY = reader.ReadFloat();
                var rotation = reader.ReadUShort();
                var clip = reader.ReadUShort();
                var frame = reader.ReadByte();
                var damage = reader.ReadByte();
                if (!apply) {
                    continue;
                }

                if (index == ExternalPartIndex) {
                    index = Array.FindIndex(enemy.Parts, part => part.Key == key && part.Transform != null);
                }

                if (index < 0 || index >= enemy.Parts.Length || enemy.Parts[index].Transform == null ||
                    !alive && !enemy.Parts[index].IsCorpse) {
                    continue;
                }

                // El cadáver lo mueve la física de allí: aquí se le quita el impulso que le dio la de este PC
                if (!alive) {
                    var body = enemy.Parts[index].Transform.GetComponent<Rigidbody2D>();
                    if (body != null) {
                        body.velocity = Vector2.zero;
                    }
                }

                ApplyPart(enemy.Parts[index], flags, x, y, z, scaleX, scaleY, rotation,
                    !alive && enemy.Parts[index].OwnLogic ? ushort.MaxValue : clip, frame, alive ? enemy : null, sentTick);
                if (enemy.Parts[index].Damage != null) {
                    enemy.Parts[index].Damage.damageDealt = damage;
                }
            }
        }
    }

    /// <summary>
    /// Forma de la caja de un enemigo: radio y centro de un círculo (x, y, z) o tamaño y centro de una caja (x, y, z, w).
    /// False si no tiene caja o es de otra forma.
    /// </summary>
    private static bool ReadShape(Collider2D collider, out Vector4 shape) {
        switch (collider) {
            case CircleCollider2D circle:
                shape = new Vector4(circle.radius, circle.offset.x, circle.offset.y, 0f);
                return true;
            case BoxCollider2D box:
                shape = new Vector4(box.size.x, box.size.y, box.offset.x, box.offset.y);
                return true;
            default:
                shape = default;
                return false;
        }
    }

    /// <summary>Pone a la caja de una marioneta la forma que tiene en el PC que la mueve (ver <see cref="ReadShape"/>).</summary>
    private static bool ApplyShape(Collider2D collider, Vector4 shape) {
        switch (collider) {
            case CircleCollider2D circle:
                circle.radius = Mathf.Clamp(shape.x, 0f, MaxShapeSize);
                circle.offset = new Vector2(Mathf.Clamp(shape.y, -MaxShapeSize, MaxShapeSize), Mathf.Clamp(shape.z, -MaxShapeSize, MaxShapeSize));
                return true;
            case BoxCollider2D box:
                box.size = new Vector2(Mathf.Clamp(shape.x, 0f, MaxShapeSize), Mathf.Clamp(shape.y, 0f, MaxShapeSize));
                box.offset = new Vector2(Mathf.Clamp(shape.z, -MaxShapeSize, MaxShapeSize), Mathf.Clamp(shape.w, -MaxShapeSize, MaxShapeSize));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Lo más grande que se acepta en una forma recibida (lo que llega de otro jugador se acota).</summary>
    private const float MaxShapeSize = 100f;

    /// <summary>Lo más que espera en la cola un encendido o apagado (si el dibujo de la marioneta se parara).</summary>
    private const float MaxQueuedPartSeconds = 1f;

    /// <summary>
    /// Pide encender o apagar (y la caja de) una pieza que hace daño de una marioneta, como estaba en el tick
    /// <paramref name="tick"/> del PC que la mueve: se aplica cuando la marioneta dibuja su posición de ese tick (el reloj de
    /// <see cref="SnapshotBuffer"/>). Las piezas y los efectos se aplicaban al llegar y la posición con su retraso de dibujo:
    /// en los tajos que solo dañan unos frames mientras el jefe embiste (el Caballero Colmena, Sly, Grimm) la pieza ya se
    /// había apagado cuando la marioneta llegaba adonde el original golpeaba, y el jugador de este PC no recibía el tajo.
    /// Devuelve false si no hace falta esperar (no es una pieza que daña o aún no hay posiciones): entonces se aplica ya.
    /// </summary>
    private static bool QueueDamagePart(Part part, bool active, bool collider, Enemy enemy, double tick) {
        if (enemy == null || part.Damage == null || part.Transform == null || enemy.Buffer.Count == 0) {
            return false;
        }

        if (!part.HasWanted) {
            part.HasWanted = true;
            part.WantedActive = part.Transform.gameObject.activeSelf;
            part.WantedCollider = part.Collider == null || part.Collider.enabled;
            part.WantedTick = double.MinValue;
        }

        // Lo de antes de lo último pedido no cuenta: las piezas van por el canal no fiable y una muestra de justo antes del
        // encendido («apagada») llegaba después del efecto que la encendía y la apagaba al momento
        if (tick < part.WantedTick) {
            return true;
        }

        part.WantedTick = tick;
        if (part.WantedActive == active && part.WantedCollider == collider) {
            return true;
        }

        // El apagado, unos ticks más tarde: la marioneta se dibuja entre posiciones que llegan cada StateTickDivider ticks
        // y empieza a moverse un poco después que el original. Medido frame a frame en el tajo del Caballero Colmena: al
        // apagarse, la marioneta iba por 59,8 y el original había llegado a 60,3, y a la caja le faltaba un pelo para llegar
        // al caballero
        var turningOff = part.WantedActive && part.WantedCollider && !(active && collider);
        part.WantedActive = active;
        part.WantedCollider = collider;
        (part.Pending ??= new List<(double, float, bool, bool)>()).Add(
            (tick + (turningOff ? DamageOffMarginTicks : 0), Time.unscaledTime, active, collider));
        return true;
    }

    /// <summary>
    /// `ActivateAllChildren` repetido en una marioneta: sus hijos que son piezas que dañan van por la cola de
    /// <see cref="QueueDamagePart"/>, como un `ActivateGameObject`; los demás, al momento. Antes se repetía tal cual y
    /// apagaba esas piezas sin pasar por la cola: en `Idle Stance` el Vaso Puro apaga todas sus cajas y enciende `Idle`, y
    /// ese encendido, que la cola daba por hecho, no llegaba nunca. La marioneta se quedaba sin cajas y, al retomarlo, el
    /// jefe caía a través del suelo y moría (issue #36).
    /// </summary>
    private static void ReplayActivateAllChildren(Enemy enemy, HutongGames.PlayMaker.Actions.ActivateAllChildren action,
        double tick) {
        var parent = action.gameObject?.Value;
        if (parent == null) {
            return;
        }

        var active = action.activate;
        foreach (Transform child in parent.transform) {
            var part = Array.Find(enemy.Parts, p => p.Transform == child && p.Damage != null);
            if (part != null && QueueDamagePart(part, active,
                    part.HasWanted ? part.WantedCollider : part.Collider == null || part.Collider.enabled, enemy, tick)) {
                continue;
            }

            if (child.gameObject.activeSelf != active) {
                child.gameObject.SetActive(active);
            }
        }
    }

    /// <summary>
    /// Llegan estados o piezas de una marioneta desde otro PC que el de antes (pasó de un PC a otro sin pasar por este).
    /// Los ticks son del reloj de cada PC (el tiempo desde que abrió el juego): lo guardado con el del anterior no vale. Sin
    /// olvidarlo, con 3 jugadores, cuando la tomaba alguien que había abierto el juego más tarde, sus encendidos de piezas
    /// parecían viejos y se tiraban: la Madre Gruz despertada por el tercero no hacía daño a los otros dos, y al pasar a
    /// uno de ellos se quedaba sin daño para todos (su pieza apagada en la marioneta pasaba al original). Lo pedido por el
    /// anterior se aplica ya y las posiciones empiezan de cero.
    /// </summary>
    private static void ForgetSenderClock(Enemy enemy, ushort from) {
        if (enemy.ClockFrom == from) {
            return;
        }

        var first = enemy.ClockFrom == 0;
        enemy.ClockFrom = from;
        if (first) {
            return;
        }

        enemy.Buffer.Clear();
        enemy.ShapeTick = -1;
        if (enemy.Parts == null) {
            return;
        }

        foreach (var part in enemy.Parts) {
            if (part.Transform != null && part.HasWanted) {
                if (part.Collider != null) {
                    part.Collider.enabled = part.WantedCollider;
                }

                if (part.Transform.gameObject.activeSelf != part.WantedActive) {
                    part.Transform.gameObject.SetActive(part.WantedActive);
                }
            }

            part.Pending?.Clear();
            part.WantedTick = double.MinValue;
        }
    }

    /// <summary>Cuántos ticks más tarde se apaga en una marioneta una pieza que daña (ver QueueDamagePart).</summary>
    private const int DamageOffMarginTicks = 3;

    /// <summary>
    /// Los encendidos y apagados pedidos (ver <see cref="QueueDamagePart"/>) cuyo tick ya dibuja la marioneta. Si el
    /// enemigo ya no es marioneta, su lógica manda en sus piezas: lo pendiente se olvida.
    /// </summary>
    private static void ApplyQueuedParts(Enemy enemy) {
        if (enemy.Parts == null) {
            return;
        }

        var render = enemy.Buffer.RenderTick;
        var now = Time.unscaledTime;
        foreach (var part in enemy.Parts) {
            if (part.Pending == null || part.Pending.Count == 0) {
                continue;
            }

            if (!enemy.Puppet || part.Transform == null) {
                // Tomado por este PC con algo aún en la cola: se queda como lo dejó el PC que lo movía (lo último pedido).
                // Antes se tiraba: la Madre Gruz enciende su daño (Hero Damager) una sola vez, al despertar, y tomada
                // justo entonces se quedaba sin él todo el combate y no dañaba a nadie (los demás copian al que la mueve)
                if (part.Transform != null && part.HasWanted) {
                    if (part.Collider != null) {
                        part.Collider.enabled = part.WantedCollider;
                    }

                    if (part.Transform.gameObject.activeSelf != part.WantedActive) {
                        part.Transform.gameObject.SetActive(part.WantedActive);
                    }
                }

                part.Pending.Clear();
                part.HasWanted = false;
                continue;
            }

            while (part.Pending.Count > 0 &&
                   (part.Pending[0].Tick <= render || now - part.Pending[0].Queued > MaxQueuedPartSeconds)) {
                var (_, _, active, collider) = part.Pending[0];
                part.Pending.RemoveAt(0);
                if (part.Collider != null) {
                    part.Collider.enabled = collider;
                }

                if (part.Transform.gameObject.activeSelf != active) {
                    part.Transform.gameObject.SetActive(active);
                }
            }
        }
    }

    private static void ApplyPart(Part part, byte flags, float x, float y, float z, float scaleX, float scaleY, ushort rotation,
        ushort clip, byte frame, Enemy queueFor = null, double tick = 0) {
        var transform = part.Transform;
        var active = (flags & 1) != 0;
        var collider = (flags & 4) != 0;
        if (!QueueDamagePart(part, active, collider, queueFor, tick)) {
            if (part.Collider != null) {
                part.Collider.enabled = collider;
            }

            if (transform.gameObject.activeSelf != active) {
                transform.gameObject.SetActive(active);
            }
        }

        // Hay piezas que su lógica suelta del enemigo al prepararse (el impacto y la bola del rayo del Guardián de
        // Cristal): entonces su posición es la de la sala, y aquí puede que la copia no llegara a soltarlas
        if ((flags & 16) != 0 && transform.parent != null) {
            transform.SetParent(null, true);
        }

        transform.localPosition = new Vector3(x, y, z);
        var angle = rotation / 100f;
        if (Mathf.Abs(Mathf.DeltaAngle(transform.localEulerAngles.z, angle)) > 0.5f) {
            transform.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        var scale = transform.localScale;
        if (scale.x != scaleX || scale.y != scaleY) {
            transform.localScale = new Vector3(scaleX, scaleY, scale.z);
        }

        if (part.Renderer != null) {
            part.Renderer.enabled = (flags & 8) != 0;
        }

        var animator = part.Animator;
        if (animator != null && clip != ushort.MaxValue && animator.Library != null && clip < animator.Library.clips.Length) {
            var animation = animator.Library.clips[clip];
            if (animation != null && (animator.CurrentClip != animation || Math.Abs(animator.CurrentFrame - frame) > 1)) {
                animator.PlayFromFrame(animation, Mathf.Min(frame, Math.Max(0, animation.frames.Length - 1)));
            }
        }
    }

    // =====================================================================================================
    // Objetos de la arena que la lógica del enemigo enciende y apaga
    // =====================================================================================================

    /// <summary>
    /// Objetos que las FSM del enemigo activan o desactivan (cuerpo tumbado, destellos, piezas de la arena...), sin contar
    /// otros enemigos ni lo que no es de la sala. Se buscan cuando su lógica ya se preparó (sus variables apuntan a ellos)
    /// y se identifican por su ruta en la sala, igual en todos los PCs.
    /// </summary>
    private static void ResolveLinked(Enemy enemy) {
        enemy.LinkedResolved = true;
        if (enemy.Fsms == null || enemy.Root == null) {
            return;
        }

        List<Linked> linked = null;
        var hero = Knight.Instance;
        foreach (var fsm in enemy.Fsms) {
            if (fsm == null) {
                continue;
            }

            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is not HutongGames.PlayMaker.Actions.ActivateGameObject activate) {
                        continue;
                    }

                    var target = fsm.Fsm.GetOwnerDefaultTarget(activate.gameObject);
                    if (target == null || target == enemy.Root || target.scene != enemy.Root.scene ||
                        target.GetComponent<HealthManager>() != null ||
                        hero != null && target.transform.IsChildOf(hero.transform)) {
                        continue;
                    }

                    // Sus piezas que dañan van con las piezas y los efectos, en el tick en que la marioneta dibuja su
                    // posición (ver QueueDamagePart). Por aquí se encendían y apagaban al llegar, antes de tiempo: el tajo
                    // del Caballero Colmena se apagaba en el otro PC antes de que la marioneta llegara al caballero
                    var targetTransform = target.transform;
                    if (enemy.Parts != null && Array.Exists(enemy.Parts, p => p.Transform == targetTransform && p.Damage != null)) {
                        continue;
                    }

                    linked ??= new List<Linked>();
                    if (linked.Exists(l => l.Object == target)) {
                        continue;
                    }

                    linked.Add(new Linked { Object = target, Path = ScenePaths.StableHash(target.transform), Active = target.activeSelf });
                    if (linked.Count == MaxLinked) {
                        break;
                    }
                }
            }
        }

        enemy.Linked = linked?.ToArray();
        if (enemy.PendingLinked == null || enemy.Linked == null) {
            return;
        }

        foreach (var link in enemy.Linked) {
            if (enemy.PendingLinked.TryGetValue(link.Path, out var active) && link.Object.activeSelf != active) {
                link.Object.SetActive(active);
            }
        }

        enemy.PendingLinked = null;
    }

    /// <summary>Los que cambiaron (o todos, para quien acaba de entrar) de los enemigos que mueve este PC.</summary>
    private void SendLinked(bool all) {
        foreach (var enemy in _enemies) {
            if (enemy.Linked == null || enemy.Puppet || enemy.Root == null) {
                continue;
            }

            var full = all || enemy.SendFull;

            PacketWriter writer = null;
            var countPosition = 0;
            var count = 0;
            foreach (var link in enemy.Linked) {
                if (link.Object == null) {
                    continue;
                }

                var active = link.Object.activeSelf;
                if (!full && active == link.Active) {
                    continue;
                }

                link.Active = active;
                if (writer == null) {
                    writer = _session.Begin(EnemyLinked);
                    writer.WriteUShort(_sceneHash);
                    writer.WriteUInt(enemy.Id);
                    countPosition = writer.Position;
                    writer.WriteByte(0);
                }

                writer.WriteUInt(link.Path);
                writer.WriteBool(active);
                count++;
            }

            if (writer != null) {
                PatchByte(writer, countPosition, count);
                _session.End();
            }
        }
    }

    private void OnLinked(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var count = reader.ReadByte();
        _byId.TryGetValue(id, out var enemy);
        var apply = sceneHash == _sceneHash && enemy != null && enemy.Puppet;
        for (var i = 0; i < count; i++) {
            var path = reader.ReadUInt();
            var active = reader.ReadBool();
            if (!apply) {
                continue;
            }

            if (!enemy.LinkedResolved) {
                enemy.PendingLinked ??= new Dictionary<uint, bool>();
                enemy.PendingLinked[path] = active;
                continue;
            }

            if (enemy.Linked == null) {
                continue;
            }

            foreach (var link in enemy.Linked) {
                if (link.Path == path && link.Object != null) {
                    link.Active = active;
                    if (link.Object.activeSelf != active) {
                        link.Object.SetActive(active);
                    }

                    break;
                }
            }
        }
    }

    /// <summary>
    /// Mientras se apagan o encienden las FSM de un enemigo al pasar a marioneta (o volver). PlayMaker les manda solo
    /// <c>DISABLE</c> al apagarlas: no es un aviso de fuera y no se reenvía. Antes llegaba al PC que acababa de tomar el
    /// enemigo y su lógica viva lo atendía: el Falso Caballero se quedaba quieto tras cada cambio de quién lo movía.
    /// </summary>
    private static bool _settingPuppet;

    /// <summary>Aviso que PlayMaker manda a una FSM al apagarse su componente.</summary>
    private const string PlayMakerDisableEvent = "DISABLE";

    /// <summary>Convierte un enemigo en marioneta (o lo devuelve a la normalidad).</summary>
    private static void SetPuppet(Enemy enemy, bool puppet) {
        if (enemy.Puppet == puppet || enemy.Root == null) {
            return;
        }

        _settingPuppet = true;
        try {
            SetPuppetUnguarded(enemy, puppet);
        } finally {
            _settingPuppet = false;
        }
    }

    private static void SetPuppetUnguarded(Enemy enemy, bool puppet) {

        enemy.Puppet = puppet;
        if (puppet) {
            // Si su lógica no llegó a arrancar aquí, nunca arrancará mientras sea marioneta: sus piezas se buscan y se
            // sueltan ya, como en el PC que la mueve (ver PrepareUnstarted)
            PrepareUnstarted(enemy);
            enemy.Disabled.Clear();
            enemy.PausedFsms.Clear();
            foreach (var behaviour in enemy.Root.GetComponents<Behaviour>()) {
                if (behaviour.enabled && behaviour is MonoBehaviour && !Keep(behaviour)) {
                    Pause(enemy, behaviour as PlayMakerFSM);
                    behaviour.enabled = false;
                    enemy.Disabled.Add(behaviour);
                    StopWalker(behaviour);
                }
            }

            // La entrada a un sueño que lleva el enemigo (el Hollow Knight caído en la escena de Hornet) tampoco se para:
            // la golpea el aguijón onírico de cada jugador. Parada en las marionetas, solo podía entrar en el sueño el
            // jugador del PC que movía al jefe
            foreach (var fsm in enemy.Root.GetComponentsInChildren<PlayMakerFSM>(true)) {
                if (fsm.enabled && fsm.gameObject != enemy.Root && !IsVisualOnly(fsm) &&
                    !Features.DreamSync.IsDreamEntrance(fsm)) {
                    Pause(enemy, fsm);
                    fsm.enabled = false;
                    enemy.Disabled.Add(fsm);
                }
            }

            for (var i = enemy.FirstSatellite; enemy.FirstSatellite > 0 && i < enemy.Fsms.Length; i++) {
                var satellite = enemy.Fsms[i];
                if (satellite != null && satellite.enabled) {
                    Pause(enemy, satellite);
                    satellite.enabled = false;
                    enemy.Disabled.Add(satellite);
                }
            }

            StopFsmWalks(enemy);
            if (enemy.Body != null) {
                enemy.BodyType = enemy.Body.bodyType;
                enemy.Body.velocity = Vector2.zero;
                enemy.Body.bodyType = RigidbodyType2D.Kinematic;
                // Simulado mientras es marioneta: sin simular, sus colliders no reciben golpes ni tocan al caballero. Su
                // lógica parada no lo vuelve a encender (el Príncipe Gris Zote lo apaga dormido y solo lo enciende el PC
                // que lo mueve). Cinemático, no se mueve solo, y si debe chocar lo dice su estado continuo
                enemy.Simulated = enemy.Body.simulated;
                enemy.Body.simulated = true;
            }

            enemy.Buffer.Clear();
            _active?.FollowStateEffects(enemy);
        } else {
            foreach (var behaviour in enemy.Disabled) {
                if (behaviour != null) {
                    behaviour.enabled = true;
                }
            }

            enemy.Disabled.Clear();
            foreach (var (fsm, restart) in enemy.PausedFsms) {
                if (fsm != null) {
                    fsm.Fsm.RestartOnEnable = restart;
                }
            }

            enemy.PausedFsms.Clear();
            if (enemy.Body != null) {
                enemy.Body.bodyType = enemy.BodyType;
                // (al retomarlo, como lo tenía el PC que lo movía: ver TakeOverUnguarded)
                enemy.Body.simulated = enemy.Simulated;
            }

            // (al retomarlo, después de poner su velocidad: ver TakeOverUnguarded)
            if (!_takingOver) {
                RestartWalkers(enemy);
            }

            RestartFsmWalks(enemy);

            if (enemy.Health != null) {
                enemy.LastHp = enemy.Health.hp;
                enemy.ReportedDead = enemy.Health.isDead;
            }
        }
    }

    // ---- Walker ----

    /// <summary>
    /// Lo que guarda el componente `Walker` (lo usan los enemigos que andan con las acciones StartWalker, StopWalker y
    /// SetWalkerFacing: centinelas de la Ciudad, Husk...). Va en el traspaso: apagado en la marioneta, al retomarlo seguía
    /// con lo que tenía antes de serlo (andaba de espaldas, giraba de golpe o andaba cuando su FSM lo había parado), y su
    /// `Update` pone la velocidad según `currentFacing` cada frame.
    /// </summary>
    private struct WalkerData {
        public byte State;
        public byte StopReason;
        public sbyte Facing;
        public sbyte TurningFacing;
        public float WalkTime;
        public float PauseTime;
    }

    private static readonly System.Reflection.FieldInfo WalkerStateField = WalkerField("state");
    private static readonly System.Reflection.FieldInfo WalkerStopField = WalkerField("stopReason");
    private static readonly System.Reflection.FieldInfo WalkerFacingField = WalkerField("currentFacing");
    private static readonly System.Reflection.FieldInfo WalkerTurningField = WalkerField("turningFacing");
    private static readonly System.Reflection.FieldInfo WalkerWalkTimeField = WalkerField("walkTimeRemaining");
    private static readonly System.Reflection.FieldInfo WalkerPauseTimeField = WalkerField("pauseTimeRemaining");

    private static System.Reflection.FieldInfo WalkerField(string name) =>
        typeof(Walker).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private static void WriteWalker(PacketWriter writer, Enemy enemy) {
        var walker = enemy.Root != null ? enemy.Root.GetComponent<Walker>() : null;
        var known = walker != null && WalkerStateField != null && WalkerStopField != null && WalkerFacingField != null &&
                    WalkerTurningField != null && WalkerWalkTimeField != null && WalkerPauseTimeField != null;
        writer.WriteBool(known);
        if (!known) {
            return;
        }

        writer.WriteByte((byte) Convert.ToInt32(WalkerStateField.GetValue(walker)));
        writer.WriteByte((byte) Convert.ToInt32(WalkerStopField.GetValue(walker)));
        writer.WriteByte((byte) (sbyte) Mathf.Clamp((int) WalkerFacingField.GetValue(walker), -1, 1));
        writer.WriteByte((byte) (sbyte) Mathf.Clamp((int) WalkerTurningField.GetValue(walker), -1, 1));
        writer.WriteFloat((float) WalkerWalkTimeField.GetValue(walker));
        writer.WriteFloat((float) WalkerPauseTimeField.GetValue(walker));
    }

    private static WalkerData? ReadWalker(PacketReader reader) {
        if (!reader.ReadBool()) {
            return null;
        }

        return new WalkerData {
            State = reader.ReadByte(), StopReason = reader.ReadByte(), Facing = (sbyte) reader.ReadByte(),
            TurningFacing = (sbyte) reader.ReadByte(), WalkTime = reader.ReadFloat(), PauseTime = reader.ReadFloat()
        };
    }

    private static void ApplyWalker(Enemy enemy, WalkerData data) {
        var walker = enemy.Root != null ? enemy.Root.GetComponent<Walker>() : null;
        if (walker == null || WalkerStateField == null || data.State > 4 || data.StopReason > 1) {
            return;
        }

        try {
            WalkerStateField.SetValue(walker, Enum.ToObject(WalkerStateField.FieldType, (int) data.State));
            WalkerStopField.SetValue(walker, Enum.ToObject(WalkerStopField.FieldType, (int) data.StopReason));
            WalkerFacingField.SetValue(walker, (int) data.Facing);
            WalkerTurningField.SetValue(walker, (int) data.TurningFacing);
            WalkerWalkTimeField.SetValue(walker, data.WalkTime);
            WalkerPauseTimeField.SetValue(walker, data.PauseTime);
        } catch (Exception e) {
            Log.Warn($"{enemy.Root.name}: no se pudo poner su Walker como iba ({e.Message})");
        }
    }

    /// <summary>
    /// Los que andan por el suelo, las paredes y el techo con su propio código (`Climber`, los Tiktik; `Crawler`) lo
    /// hacen en una corrutina que empieza en su `Start`, y apagar el componente no la para: en la marioneta seguía
    /// girándola, volteándola y moviéndola, y el `Climber` la devuelve a donde estaba si se mueve más de 0,1 en un frame
    /// (todo lo que llega del otro PC). Así iban a saltos o quietos. Se para al hacerse marioneta.
    /// </summary>
    private static void StopWalker(Behaviour behaviour) {
        if (behaviour is Climber or Crawler && WalkerStarted(behaviour)) {
            ((MonoBehaviour) behaviour).StopAllCoroutines();
        }
    }

    /// <summary>
    /// Al volver a moverlo este PC, su `Start` otra vez (elige la dirección por su giro y su escala de ahora, que son las
    /// del PC que lo movía, y vuelve a echar a andar). Antes se quitan sus avisos del retroceso, que `Start` vuelve a
    /// apuntar. Uno que aún no hizo su `Start` (se apagó antes de empezar) lo hará solo al encenderse.
    /// </summary>
    private static void RestartWalkers(Enemy enemy, float climberRadius = ClimberAttachRadius) {
        foreach (var behaviour in enemy.Root.GetComponents<MonoBehaviour>()) {
            if (behaviour is not (Climber or Crawler) || !behaviour.enabled || !WalkerStarted(behaviour)) {
                continue;
            }

            behaviour.StopAllCoroutines();
            var recoil = behaviour.GetComponent<Recoil>();
            if (recoil != null) {
                RemoveHandlersOf(recoil, RecoilFreezeField, behaviour);
                RemoveHandlersOf(recoil, RecoilCancelField, behaviour);
            }

            if (behaviour is Climber climber) {
                PlaceClimber(climber, climberRadius);
            }

            try {
                (behaviour is Climber ? ClimberStart : CrawlerStart)?.Invoke(behaviour, null);
            } catch (Exception e) {
                Log.Warn($"{enemy.Root.name}: no se pudo volver a echar a andar ({e.InnerException?.Message ?? e.Message})");
            }
        }
    }

    /// <summary>
    /// Deja un `Climber` apoyado en su pared antes de repetir su `Start`, que elige hacia dónde va por su giro. Un `Climber`
    /// solo sabe doblar esquinas si va bien colocado: sin suelo a 1 unidad gira 90° y lo vuelve a mirar, y en el aire no
    /// acaba nunca (los Crystallised Lazer Bug de `Mines_20`, girando junto a su repisa con el rayo encendido). Y al
    /// retomarlo cerca de una esquina no iba bien colocado: el giro de una marioneta llega a saltos y su posición
    /// interpolada, y `Turn` se cortaba a medias, con el ángulo sin redondear y sin apuntar dónde giró
    /// (`previousTurnPos`, que evita volver a girar en el mismo sitio y es de cada PC). Devuelve si tiene pared.
    /// </summary>
    private static bool PlaceClimber(Climber climber, float radius) {
        var transform = climber.transform;
        var angle = Mathf.Round(transform.eulerAngles.z / 90f) * 90f;
        transform.rotation = Quaternion.Euler(0f, 0f, angle);
        ClimberTurnRoutine?.SetValue(climber, null);
        var ground = ClimberCheckGround?.Invoke(climber, null) is true;
        if (!ground && NearestWall(climber, radius, out var point, out var normal)) {
            // Con los pies en la pared: la normal es hacia dónde queda su cabeza
            angle = Mathf.Abs(normal.y) >= Mathf.Abs(normal.x) ? normal.y > 0f ? 0f : 180f : normal.x > 0f ? 270f : 90f;
            transform.rotation = Quaternion.Euler(0f, 0f, angle);
            transform.position = new Vector3(point.x, point.y, transform.position.z);
            ground = true;
        }

        ClimberPreviousTurnPos?.SetValue(climber, (Vector2) transform.position);
        return ground;
    }

    /// <summary>El punto de la pared más cercano al centro del `Climber` y hacia dónde queda este visto desde ahí.</summary>
    private static bool NearestWall(Climber climber, float radius, out Vector2 point, out Vector2 normal) {
        var box = climber.GetComponent<BoxCollider2D>();
        var center = (Vector2) climber.transform.TransformPoint(box != null ? box.offset : Vector2.zero);
        var best = float.MaxValue;
        point = default;
        normal = default;
        foreach (var wall in Physics2D.OverlapCircleAll(center, radius, TerrainLayerMask)) {
            if (wall.isTrigger) {
                continue;
            }

            var candidate = wall.ClosestPoint(center);
            var distance = (candidate - center).sqrMagnitude;
            // Dentro de la pared, ClosestPoint devuelve el mismo punto: no dice hacia dónde salir
            if (distance > 0.0001f && distance < best) {
                best = distance;
                point = candidate;
                normal = (center - candidate).normalized;
            }
        }

        return best < float.MaxValue;
    }

    /// <summary>
    /// Por si un `Climber` que mueve este PC se pierde igualmente (un golpe, una pared que se rompe): en el aire no vuelve
    /// nunca solo, así que pasado un rato se le pone en la pared más cercana.
    /// </summary>
    private void UpdateClimbers() {
        var now = Time.unscaledTime;
        if (now < _nextClimberCheck) {
            return;
        }

        _nextClimberCheck = now + ClimberCheckInterval;
        foreach (var enemy in _enemies) {
            if (enemy.Puppet || enemy.Root == null || !enemy.Root.activeInHierarchy || enemy.Health == null ||
                enemy.Health.isDead) {
                continue;
            }

            var climber = enemy.Root.GetComponent<Climber>();
            if (climber == null || !climber.enabled || !WalkerStarted(climber)) {
                continue;
            }

            if (ClimberCheckGround?.Invoke(climber, null) is true) {
                enemy.ClimberLostAt = 0f;
            } else if (enemy.ClimberLostAt <= 0f) {
                enemy.ClimberLostAt = now;
            } else if (now - enemy.ClimberLostAt >= ClimberLostSeconds) {
                enemy.ClimberLostAt = 0f;
                var lost = enemy.Transform.position;
                RestartWalkers(enemy, ClimberLostRadius);
                var back = enemy.Transform.position;
                Log.Info($"{enemy.Root.name}: se quedó sin pared en ({lost.x:0.0}, {lost.y:0.0}), vuelve a ({back.x:0.0}, {back.y:0.0})");
            }
        }
    }

    /// <summary>
    /// El juego no arranca la lógica de muchos enemigos (los que llevan `FSMActivator`: Fragmentitas, Brillomos...) hasta
    /// que entran en la zona activa de la cámara (`ActiveRegion`, algo más grande que la pantalla). En coop eso pasa en
    /// cada PC por su cuenta, y salían dos fallos (issue #8):
    /// <list type="bullet">
    /// <item>Si lo movía un jugador lejano, en su PC seguía dormido aunque el otro estuviera peleando a su lado: quieto, y
    /// sin lo que su lógica prepara al arrancar. Al Fragmentita su `Check Type` le quita el retroceso de los golpes; sin
    /// él, un golpe lo despegaba 7 unidades de su pared y se quedaba flotando girado en el aire. Ahora el PC que lo mueve
    /// lo despierta cuando cualquier jugador lo tiene en su zona activa, como haría la cámara de ese jugador.</item>
    /// <item>En la marioneta, la cámara de ese PC lo despertaba igualmente y su lógica corría por su cuenta (andaba, giraba
    /// y atacaba aparte de lo que llegaba). Se pausa como el resto de su lógica al hacerse marioneta.</item>
    /// </list>
    /// </summary>
    private void UpdateActivators() {
        var now = Time.unscaledTime;
        if (now < _nextActivatorCheck || _session == null) {
            return;
        }

        _nextActivatorCheck = now + ActivatorCheckInterval;
        var region = ActiveRegionExtents();
        foreach (var enemy in _enemies) {
            if (enemy.Root == null || !enemy.Root.activeInHierarchy || enemy.Health == null || enemy.Health.isDead) {
                continue;
            }

            if (enemy.Puppet) {
                PauseWokenPuppet(enemy);
                continue;
            }

            var activator = enemy.Root.GetComponent<FSMActivator>();
            if (activator == null || FsmActivatorActivated?.GetValue(activator) is not false) {
                continue;
            }

            // La cámara de este PC lo quiso despertar cuando era marioneta: ahora que lo mueve este PC, se hace
            if (enemy.ActivationHeld) {
                enemy.ActivationHeld = false;
                ActivateNow(activator);
                Log.Info($"{enemy.Root.name}: este PC lo tenía en pantalla siendo marioneta; su lógica arranca ahora que lo mueve");
                continue;
            }

            var position = enemy.Transform.position;
            foreach (var player in _session.Players) {
                if (player.Id == _session.LocalId || player.Scene != _scene ||
                    !TryGetPlayerPosition(player.Id, out var playerPosition) ||
                    Mathf.Abs(position.x - playerPosition.x) > region.x || Mathf.Abs(position.y - playerPosition.y) > region.y) {
                    continue;
                }

                ActivateNow(activator);
                Log.Info($"{enemy.Root.name}: {player.Name} lo tiene en pantalla, su lógica arranca también en este PC");
                break;
            }
        }
    }

    /// <summary>Enciende la lógica de un enemigo como su FSMActivator, sin escalonar (el componente puede estar apagado y
    /// no podría llevar la corrutina).</summary>
    private static void ActivateNow(FSMActivator activator) {
        var staggered = activator.activateStaggered;
        activator.activateStaggered = false;
        _activatingNow = true;
        try {
            activator.Activate();
        } finally {
            _activatingNow = false;
            activator.activateStaggered = staggered;
        }
    }

    private static bool _activatingNow;

    /// <summary>
    /// La cámara de este PC (`ActiveRegion`) despierta la lógica de un enemigo que aquí es marioneta: no se deja, se apunta
    /// para cuando lo mueva este PC. Antes se dejaba y se paraba en la siguiente comprobación (0,25 s), pero en ese rato
    /// ya corría: una Gulka se asomaba, quitaba su hoja y encendía su escupitajo, que van sueltos de ella, y en este PC se
    /// quedaban así con la Gulka escondida en el otro (greenpath, sala del Cargador Musgoso).
    /// </summary>
    private static bool HoldPuppetActivation(FSMActivator activator) {
        var sync = _active;
        if (sync == null || _activatingNow || activator == null) {
            return false;
        }

        var health = activator.GetComponent<HealthManager>();
        if (health == null || !sync._byHealth.TryGetValue(health, out var enemy) || !enemy.Puppet) {
            return false;
        }

        if (!enemy.ActivationHeld) {
            enemy.ActivationHeld = true;
            Log.Info($"{enemy.Root.name}: la cámara de este PC lo despertaría siendo marioneta; se espera a moverlo");
        }

        return true;
    }

    private static System.Collections.IEnumerator NoRoutine() {
        yield break;
    }

    /// <summary>La lógica propia que el juego encendió en una marioneta se para (y vuelve al retomarla).</summary>
    private static void PauseWokenPuppet(Enemy enemy) {
        foreach (var fsm in enemy.Root.GetComponents<PlayMakerFSM>()) {
            if (!fsm.enabled || enemy.Disabled.Contains(fsm)) {
                continue;
            }

            Pause(enemy, fsm);
            fsm.enabled = false;
            enemy.Disabled.Add(fsm);
            Log.Info($"{enemy.Root.name}/{fsm.FsmName}: su lógica arrancó siendo marioneta en este PC, se para");
        }
    }

    /// <summary>
    /// Media anchura y media altura de la zona activa de la cámara de este PC (la de los demás es igual: depende de la
    /// cámara, no del jugador).
    /// </summary>
    private Vector2 ActiveRegionExtents() {
        if (_activeRegion == null) {
            _activeRegion = UnityEngine.Object.FindObjectOfType<ActiveRegion>();
        }

        var box = _activeRegion != null ? _activeRegion.GetComponent<Collider2D>() : null;
        return box != null && box.enabled ? (Vector2) box.bounds.extents : DefaultActiveRegionExtents;
    }

    /// <summary>
    /// Lo mismo con la acción `WalkLeftRight` (los Reptantes de Cruces): su corrutina corre en el componente de la FSM y
    /// sigue con la FSM apagada, poniendo su velocidad y dándole la vuelta. Se paran las de las FSM que están en un
    /// estado con esa acción (es la única acción del juego que mueve con una corrutina).
    /// </summary>
    private static void StopFsmWalks(Enemy enemy) {
        enemy.StoppedWalks.Clear();
        foreach (var (fsm, _) in enemy.PausedFsms) {
            if (fsm != null && HasWalk(fsm.Fsm.ActiveState)) {
                fsm.StopAllCoroutines();
                enemy.StoppedWalks.Add(fsm);
            }
        }
    }

    /// <summary>Al retomarlo, su acción de andar empieza otra vez en su estado (sigue hacia donde mira).</summary>
    private static void RestartFsmWalks(Enemy enemy) {
        foreach (var fsm in enemy.StoppedWalks) {
            if (fsm == null || !fsm.enabled || fsm.Fsm.ActiveState == null) {
                continue;
            }

            foreach (var action in fsm.Fsm.ActiveState.Actions) {
                if (action is HutongGames.PlayMaker.Actions.WalkLeftRight walk && action.Enabled) {
                    walk.OnExit();
                    walk.OnEnter();
                }
            }
        }

        enemy.StoppedWalks.Clear();
    }

    private static bool HasWalk(HutongGames.PlayMaker.FsmState state) {
        if (state == null) {
            return false;
        }

        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.WalkLeftRight && action.Enabled) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Si ya pasó por su `Start` (lo que este fija y antes vale cero).</summary>
    private static bool WalkerStarted(Behaviour behaviour) {
        var field = behaviour is Climber ? ClimberPreviousPos : CrawlerVelocity;
        return field != null && field.GetValue(behaviour) is Vector2 value && value != Vector2.zero;
    }

    private static void RemoveHandlersOf(Recoil recoil, System.Reflection.FieldInfo field, object target) {
        if (field?.GetValue(recoil) is not Delegate handlers) {
            return;
        }

        foreach (var handler in handlers.GetInvocationList()) {
            if (handler.Target == target) {
                handlers = Delegate.Remove(handlers, handler);
            }
        }

        field.SetValue(recoil, handlers);
    }

    private const System.Reflection.BindingFlags AnyInstance =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    private static readonly System.Reflection.MethodInfo ClimberStart = typeof(Climber).GetMethod("Start", AnyInstance);
    private static readonly System.Reflection.MethodInfo CrawlerStart = typeof(Crawler).GetMethod("Start", AnyInstance);
    private static readonly System.Reflection.FieldInfo ClimberPreviousPos = typeof(Climber).GetField("previousPos", AnyInstance);
    private static readonly System.Reflection.MethodInfo ClimberCheckGround = typeof(Climber).GetMethod("CheckGround", AnyInstance);
    private static readonly System.Reflection.FieldInfo ClimberPreviousTurnPos = typeof(Climber).GetField("previousTurnPos", AnyInstance);
    private static readonly System.Reflection.FieldInfo ClimberTurnRoutine = typeof(Climber).GetField("turnRoutine", AnyInstance);
    private const int TerrainLayerMask = 1 << 8;
    private static readonly System.Reflection.FieldInfo CrawlerVelocity = typeof(Crawler).GetField("velocity", AnyInstance);
    private static readonly System.Reflection.FieldInfo RecoilFreezeField = typeof(Recoil).GetField("OnHandleFreeze", AnyInstance);
    private static readonly System.Reflection.FieldInfo RecoilCancelField = typeof(Recoil).GetField("OnCancelRecoil", AnyInstance);

    /// <summary>
    /// La lógica de la marioneta se pausa, no se reinicia: al volver a moverla este PC sigue desde donde estaba (sin repetir
    /// su preparación, que crea objetos como el cadáver de Hornet y los duplicaría).
    /// </summary>
    private static void Pause(Enemy enemy, PlayMakerFSM fsm) {
        if (fsm == null) {
            return;
        }

        enemy.PausedFsms.Add((fsm, fsm.Fsm.RestartOnEnable));
        fsm.Fsm.RestartOnEnable = false;
    }

    /// <summary>
    /// Acciones (por el principio de su tipo) que solo cambian cómo se ve o se oye su propio objeto: esperas, animación,
    /// partículas, sonido, encenderse o apagarse, moverse o girarse, y sus cuentas y comparaciones.
    /// </summary>
    private static readonly string[] VisualActionPrefixes = {
        "Wait", "Tk2d", "SetMeshRenderer", "SetSpriteRenderer", "SetParticle", "PlayParticle", "StopParticle", "Audio",
        "GetOwner", "BoolTest", "BoolFlip", "NextFrameEvent", "SetPosition", "GetPosition", "SetRotation", "GetRotation",
        "SetScale", "GetScale", "SetParent", "DestroySelf", "iTween", "Fade", "SetColor", "SetFloatValue", "FloatAdd",
        "FloatSubtract", "FloatMultiply", "FloatCompare", "FloatOperator", "IntCompare", "SetIntValue", "IntAdd",
        "SetBoolValue", "RandomFloat", "RandomInt", "SetVector", "Vector", "SetZ", "SendRandomEvent", "FinishFSM",
        // El color de su propio dibujo: los destellos y brillos que se encienden y se apagan poco a poco. Parados en la
        // marioneta, el halo de la Radiancia no salía y el brillo de su ojo, que empieza transparente, se veía todo el
        // combate como una bola blanca pegada a ella
        "SetMaterialColor", "GetMaterialColor", "SetTextMeshPro", "EaseColor", "GetColorRGBA"
    };

    private static readonly Dictionary<HutongGames.PlayMaker.Fsm, bool> VisualOnlyCache = new();

    /// <summary>
    /// FSM de un hijo que solo anima su propio objeto (el efecto de escupir del Gulka o del Elder Baldur: aparece, se
    /// anima y se apaga). En la marioneta sigue funcionando: si se paraba con las demás, el efecto que encendía la
    /// marioneta no se apagaba nunca y se quedaba pegado. Las que deciden algo (zonas de alcance, avisos a otros objetos,
    /// colisiones, daño, crear cosas) se paran.
    /// </summary>
    private static bool IsVisualOnly(PlayMakerFSM fsm) {
        if (VisualOnlyCache.TryGetValue(fsm.Fsm, out var cached)) {
            return cached;
        }

        var visual = fsm.GetComponent<HealthManager>() == null && fsm.GetComponent<DamageHero>() == null &&
                     fsm.GetComponent<Collider2D>() == null;
        foreach (var state in visual ? fsm.FsmStates : Array.Empty<HutongGames.PlayMaker.FsmState>()) {
            foreach (var action in state.Actions) {
                if (!IsVisualAction(fsm, action)) {
                    visual = false;
                    break;
                }
            }

            if (!visual) {
                break;
            }
        }

        if (VisualOnlyCache.Count > 512) {
            VisualOnlyCache.Clear();
        }

        VisualOnlyCache[fsm.Fsm] = visual;
        return visual;
    }

    private static bool IsVisualAction(PlayMakerFSM fsm, HutongGames.PlayMaker.FsmStateAction action) {
        switch (action) {
            case null:
                return true;
            // Encender o apagar: solo a sí mismo o a algo suyo
            case HutongGames.PlayMaker.Actions.ActivateGameObject activate:
                var target = fsm.Fsm.GetOwnerDefaultTarget(activate.gameObject);
                return target == null || target.transform.IsChildOf(fsm.transform);
            case HutongGames.PlayMaker.Actions.SendEvent send:
                return send.eventTarget == null ||
                       send.eventTarget.target == HutongGames.PlayMaker.FsmEventTarget.EventTarget.Self;
        }

        var name = action.GetType().Name;
        foreach (var prefix in VisualActionPrefixes) {
            if (name.StartsWith(prefix, StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    private static bool Keep(Behaviour behaviour) {
        var name = behaviour.GetType().Name;
        foreach (var prefix in KeepOnPuppet) {
            if (name.StartsWith(prefix, StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    // =====================================================================================================
    // Red
    // =====================================================================================================

    private void OnStates(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var tick = reader.ReadUInt();
        var count = reader.ReadByte();
        var time = Time.unscaledTimeAsDouble;
        var reliableTiming = Time.unscaledDeltaTime < 0.1f;
        for (var i = 0; i < count; i++) {
            var id = reader.ReadUInt();
            _incoming.Tick = tick;
            _incoming.SceneHash = sceneHash;
            _incoming.X = reader.ReadFloat();
            _incoming.Y = reader.ReadFloat();
            _incoming.Z = reader.ReadFloat();
            var flags = reader.ReadByte();
            _incoming.FacingRight = (flags & 1) != 0;
            _incoming.Visible = (flags & 2) != 0;
            _incoming.SpriteId = reader.ReadUShort();
            _incoming.Collection = reader.ReadByte();
            _incoming.Rotation = reader.ReadUShort();
            _incoming.Extra = reader.ReadByte();
            _incoming.Damage = reader.ReadByte();
            // Solo del PC que lo mueve: quien acaba de entrar en la sala envía en sus primeros 0,5 s el estado de todos sus
            // enemigos (aún no son marionetas allí), recién cargados, y un tercer jugador los veía saltar al principio
            if (sceneHash == _sceneHash && _byId.TryGetValue(id, out var enemy) && enemy.Puppet &&
                ControllerOf(enemy, _session.OwnerOf(_scene)) == from.Id) {
                ForgetSenderClock(enemy, from.Id);
                enemy.Buffer.Add(_incoming, time, reliableTiming);
                enemy.LastStateAt = Time.unscaledTime;
                // El dueño espera a que repose para pasarlo a otro: lo hace ya, sin esperar al siguiente reparto
                var calm = (flags & CalmStateFlag) != 0;
                if (calm && !enemy.RemoteCalm && enemy.SwitchWantedSince > 0f) {
                    _nextAssign = 0f;
                }

                enemy.RemoteCalm = calm;
                enemy.RemoteScripted = (flags & ScriptedStateFlag) != 0;
                if (enemy.NonBouncer != null) {
                    enemy.NonBouncer.active = (flags & NoBounceStateFlag) != 0;
                }
            }
        }
    }

    private void OnHealth(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var count = reader.ReadByte();
        for (var i = 0; i < count; i++) {
            var id = reader.ReadUInt();
            var kind = (HealthKind) reader.ReadByte();
            var hp = reader.ReadInt();
            if (sceneHash != _sceneHash) {
                continue;
            }

            if (_byId.TryGetValue(id, out var enemy)) {
                // La vida de uno que mueve este PC es la suya. Uno recién encontrado aún no es marioneta (lo será en
                // PuppetDelay) aunque lo mueva otro: la foto de quien llega trae su vida y no se descarta (si no, quien
                // entraba tarde veía con la vida entera a los enemigos ya heridos)
                if (kind == HealthKind.Update && !enemy.Puppet && ControllerOf(enemy, _session.OwnerOf(_scene)) == _session.LocalId) {
                    continue;
                }

                ApplyHealth(enemy, kind, hp);
            } else {
                // Aún no se ha encontrado en la sala (llegó antes de terminar de cargarla)
                _pendingHealth[id] = (kind, hp);
            }
        }
    }

    private void ApplyHealth(Enemy enemy, HealthKind kind, int hp) {
        var health = enemy.Health;
        if (health == null || health.isDead) {
            enemy.ReportedDead |= kind != HealthKind.Update;
            return;
        }

        switch (kind) {
            case HealthKind.Update:
                // Nunca a 0 por aquí: la muerte llega como tal (si no, el siguiente golpe local lo mataría aquí)
                health.hp = Math.Max(1, hp);
                enemy.LastHp = health.hp;
                break;
            case HealthKind.Died:
                // Las trampas de la sala que llevaba la marioneta (torretas láser del Guardián de Cristal) se sueltan y
                // apagan antes de quitarle el estado de marioneta: SetPuppet(false) pone Puppet en falso y las devolvía en
                // Idle con el rayo aún encendido y dañando
                ReleaseSatellites(enemy);
                // Las FSM vuelven para que la muerte siga su curso (cadáver, efectos, botín de este jugador)
                enemy.DiedElsewhere = true;
                SetPuppet(enemy, false);
                var killedBy = hp is >= 0 and <= (int) AttackTypes.NailBeam ? (AttackTypes) hp : AttackTypes.Nail;
                Log.Info($"{enemy.Root.name}: murió en el PC que lo movía ({killedBy})");
                health.Die(null, killedBy, true);
                // Muerte especial (los hermanos de la sombra del Abismo): `Die` solo avisa a su lógica (`ZERO HP`), que
                // hace la muerte por su cuenta, y el juego no lo da por muerto. En el PC que lo movía ya no existe: aquí
                // se da por muerto ya (no se le puede golpear ni cuenta como vivo) y su lógica acaba la muerte igual
                if (health.hasSpecialDeath && !health.isDead) {
                    health.SetIsDead(true);
                }

                enemy.ReportedDead = true;
                enemy.DiedAt = Time.unscaledTime;
                enemy.CorpseFollows = true;
                break;
            case HealthKind.AlreadyDead:
                // Murió antes de entrar: no aparece. Si este PC ya lo tenía vivo desde hace rato, es que no le llegó su
                // muerte (o llegó a otro sitio): para todos está muerto
                if (Time.unscaledTime - enemy.ScannedAt > DesyncGrace) {
                    Desyncs++;
                    Log.Warn($"Desincronizado: {enemy.Root.name} seguía vivo en este PC y para el dueño de la sala está muerto; se quita");
                }

                ReleaseSatellites(enemy);
                health.SetIsDead(true);
                enemy.ReportedDead = true;
                enemy.Root.SetActive(false);
                break;
        }
    }

    private void OnPlayerScene(SessionPlayer player) {
        if (player.IsLocal) {
            return;
        }

        // Lo que dejó dicho al salir vale, aunque vuelva a cargar esta misma sala
        foreach (var enemy in _enemies) {
            if (enemy.HandoverFrom == player.Id && enemy.Handover != null) {
                enemy.HandoverLeft = true;
            }
        }

        // Alguien entra en la sala del dueño: le llega qué está muerto y la vida de cada uno
        if (player.Scene == _scene && _scene.Length > 0 && _session.IsLocalSceneOwner) {
            _sendSnapshot = true;
            // Y el reparto en cuanto haya repasado la sala
            _nextControlResync = Math.Min(_nextControlResync, Time.unscaledTime + 1.5f);
        }

        // Y de cada enemigo que mueve este PC, qué objetos de la arena tiene encendidos, y en cuanto sus enemigos sean
        // marionetas, lo que ya habían creado (ver SendCreatedTo)
        if (player.Scene == _scene && _scene.Length > 0) {
            _sendLinkedSnapshot = true;
            _createdResendAt[player.Id] = Time.unscaledTime + CreatedResendDelay;
        }

        // El host le dice qué murió en esa sala antes (aunque no haya nadie en ella)
        if (_session.IsHost && player.Scene.Length > 0 && _deadByScene.TryGetValue(player.Scene, out var dead) &&
            dead.Count > 0) {
            SendDeadTo(player, dead);
        }
    }

    private void SendDeadTo(SessionPlayer player, HashSet<uint> dead) {
        var sceneHash = PlayerSnapshot.HashScene(player.Scene);
        PacketWriter writer = null;
        var count = 0;
        var countPosition = 0;
        foreach (var id in dead) {
            if (writer == null || count == MaxEntriesPerMessage) {
                if (writer != null) {
                    FinishTo(writer, countPosition, count);
                }

                writer = _session.BeginTo(player, EnemyHealth);
                writer.WriteUShort(sceneHash);
                countPosition = writer.Position;
                writer.WriteByte(0);
                count = 0;
            }

            writer.WriteUInt(id);
            writer.WriteByte((byte) HealthKind.AlreadyDead);
            writer.WriteInt(0);
            count++;
        }

        if (writer != null) {
            FinishTo(writer, countPosition, count);
        }
    }

    private void FinishTo(PacketWriter writer, int countPosition, int count) {
        var end = writer.Position;
        writer.Seek(countPosition);
        writer.WriteByte((byte) count);
        writer.Seek(end);
        _session.EndTo();
    }

    private static readonly System.Reflection.FieldInfo PreventInvincibleEffectField =
        typeof(HealthManager).GetField("preventInvincibleEffect", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private void OnHit(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var hit = new HitInstance {
            DamageDealt = reader.ReadInt(),
            AttackType = (AttackTypes) reader.ReadByte(),
            Direction = reader.ReadFloat(),
            IgnoreInvulnerable = reader.ReadBool(),
            MagnitudeMultiplier = reader.ReadFloat(),
            Multiplier = reader.ReadFloat(),
            SpecialType = (SpecialTypes) reader.ReadByte()
        };

        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var enemy) || enemy.Health == null || enemy.Health.isDead) {
            return;
        }

        hit.DamageDealt = Mathf.Clamp(hit.DamageDealt, 0, 1000);
        hit.Multiplier = Mathf.Clamp(hit.Multiplier, 0f, 10f);
        if (enemy.Puppet) {
            // Este PC lo va a tomar (ya se lo dieron y espera el traspaso): el golpe se aplica al tomarlo. Antes se perdía
            // en cada cambio de PC (el que lo soltó ya es marioneta y este aún no lo movía) aunque quien golpeó ya había
            // cobrado el alma y visto el impacto
            if (enemy.Controller == _session.LocalId) {
                enemy.PendingHits ??= new List<(HitInstance, ushort, float)>();
                if (enemy.PendingHits.Count < MaxPendingHits) {
                    enemy.PendingHits.Add((hit, from.Id, Time.unscaledTime));
                }
            }

            return;
        }

        ApplyRemoteHit(enemy, hit, from.Id);
    }

    private const int MaxPendingHits = 16;

    /// <summary>
    /// Este PC suelta a un jefe que bloquea al caballero con su rugido (`ROAR ENTER` a `Roar Lock`): si estaba a mitad, el
    /// `ROAR EXIT` lo mandará el PC que lo toma a su propio caballero y este se quedaba congelado. Se suelta aquí.
    /// </summary>
    private static void ReleaseRoarLock(Enemy enemy) {
        var hero = Knight.Instance;
        var roar = hero != null ? PlayMakerFSM.FindFsmOnGameObject(hero.gameObject, "Roar Lock") : null;
        if (roar == null || !roar.ActiveStateName.StartsWith("Lock", StringComparison.Ordinal) || !SendsRoar(enemy)) {
            return;
        }

        Log.Info($"{enemy.Root.name}: se suelta a mitad de su rugido; el caballero de este PC deja de estar bloqueado");
        roar.SendEvent("ROAR EXIT");
    }

    private static bool SendsRoar(Enemy enemy) {
        foreach (var fsm in enemy.Fsms) {
            if (fsm == null) {
                continue;
            }

            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is HutongGames.PlayMaker.Actions.SendEventByName { sendEvent: { Value: "ROAR ENTER" } }) {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Los golpes de otros que llegaron mientras este PC esperaba a tomarlo (como mucho de hace 3 s).</summary>
    private void ApplyPendingHits(Enemy enemy) {
        var pending = enemy.PendingHits;
        if (pending == null || enemy.Puppet) {
            return;
        }

        enemy.PendingHits = null;
        var now = Time.unscaledTime;
        foreach (var (hit, from, at) in pending) {
            if (now - at <= PendingEventSeconds && enemy.Health != null && !enemy.Health.isDead) {
                ApplyRemoteHit(enemy, hit, from);
            }
        }
    }

    private static readonly System.Reflection.FieldInfo EvasionField =
        typeof(HealthManager).GetField("evasionByHitRemaining", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private void ApplyRemoteHit(Enemy enemy, HitInstance hit, ushort from) {
        // La ventana sin daño de 0,2 s tras un golpe es para un solo atacante: con dos jugadores, el golpe del compañero
        // que caía en ella se perdía aquí aunque en su PC ya le había dado alma y efectos
        EvasionField?.SetValue(enemy.Health, 0f);
        hit.Source = _players.TryGetAvatarObject(from, out var avatar) ? avatar : enemy.Root;
        _applyingRemoteHit = true;
        _remoteHitter = from;
        // Un golpe de otro a un enemigo que lo bloquea (escudo de Baldur, caballero de musgo, jefe invulnerable): el
        // retroceso, la congelación y el temblor de cámara son de quien golpeó (ya los tuvo en su PC, la marioneta copia la
        // invulnerabilidad). Antes los sufría el caballero de este PC con cada golpe del compañero
        var preventedBefore = PreventInvincibleEffectField != null && (bool) PreventInvincibleEffectField.GetValue(enemy.Health);
        if (PreventInvincibleEffectField != null && !preventedBefore) {
            enemy.Health.SetPreventInvincibleEffect(true);
        }

        try {
            enemy.Health.Hit(hit);
        } finally {
            _applyingRemoteHit = false;
            _remoteHitter = 0;
            if (PreventInvincibleEffectField != null && !preventedBefore && enemy.Health != null) {
                enemy.Health.SetPreventInvincibleEffect(false);
            }
        }
    }

    /// <summary>
    /// Aplica en este PC el golpe que otro jugador dio a algo que no es un enemigo compartido pero que mueve un solo PC (la
    /// sombra de un jugador): como <see cref="ApplyRemoteHit"/>, sin alma, retroceso ni temblor para el caballero de este PC.
    /// </summary>
    internal static void ApplyForeignHit(HealthManager health, HitInstance hit, ushort from) {
        EvasionField?.SetValue(health, 0f);
        _applyingRemoteHit = true;
        _remoteHitter = from;
        var preventedBefore = PreventInvincibleEffectField != null && (bool) PreventInvincibleEffectField.GetValue(health);
        if (PreventInvincibleEffectField != null && !preventedBefore) {
            health.SetPreventInvincibleEffect(true);
        }

        try {
            health.Hit(hit);
        } finally {
            _applyingRemoteHit = false;
            _remoteHitter = 0;
            if (PreventInvincibleEffectField != null && !preventedBefore && health != null) {
                health.SetPreventInvincibleEffect(false);
            }
        }
    }

    /// <summary>Golpe solo de efectos en la marioneta de algo que mueve otro PC (ver <see cref="HitWithoutDamage"/>).</summary>
    internal static void HitEffectsOnly(HealthManager health, HitInstance hit, On.HealthManager.orig_Hit orig) =>
        HitWithoutDamage(health, hit, orig);

    /// <summary>Si está en la ventana de 0,2 s tras un golpe en la que el juego descarta los siguientes.</summary>
    internal static bool IsEvadingHits(HealthManager health) =>
        EvasionField != null && (float) EvasionField.GetValue(health) > 0f;

    /// <summary>El enemigo real de este PC recibió daño: los demás de la sala ven el golpe (salvo quien lo dio).</summary>
    private void SendHitFx(Enemy enemy, HitInstance hit) {
        if (!_session.CanSend || !OthersInScene()) {
            return;
        }

        var writer = _session.Begin(EnemyHitFx);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(enemy.Id);
        writer.WriteUShort(_applyingRemoteHit ? _remoteHitter : _session.LocalId);
        writer.WriteByte((byte) hit.AttackType);
        writer.WriteFloat(hit.GetActualDirection(enemy.Transform));
        _session.End();
    }

    private void OnHitFx(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var hitter = reader.ReadUShort();
        var attackType = (AttackTypes) reader.ReadByte();
        var direction = reader.ReadFloat();
        if (hitter == _session.LocalId || sceneHash != _sceneHash || !_byId.TryGetValue(id, out var enemy) ||
            !enemy.Puppet || enemy.Health == null || enemy.Health.isDead || enemy.Root == null ||
            !enemy.Root.activeInHierarchy) {
            return;
        }

        NoteHit(enemy, hitter);
        // Los efectos salen entre el enemigo y quien golpeó, como en su PC
        var source = _players.TryGetAvatarObject(hitter, out var avatar) ? avatar : enemy.Root;
        var health = enemy.Health;
        var invincible = health.IsInvincible;
        health.IsInvincible = false;
        // La ventana sin golpes de la marioneta es la de los golpes de este jugador: los de otro, que solo se ven aquí, no la
        // abren (un golpe bloqueado la abría y se perdía el siguiente de este jugador, que no llegaba al PC que lo mueve)
        var evasion = EvasionField != null ? (float) EvasionField.GetValue(health) : 0f;
        _playingFx = true;
        _applyingRemoteHit = true;
        try {
            HitFxPlayed++;
            HitWithoutDamage(health, new HitInstance {
                Source = source, AttackType = attackType, DamageDealt = 1, Multiplier = 0f, MagnitudeMultiplier = 0f,
                Direction = direction, IgnoreInvulnerable = true
            }, null);
        } finally {
            _playingFx = false;
            _applyingRemoteHit = false;
            health.IsInvincible = invincible;
            EvasionField?.SetValue(health, evasion);
        }
    }

    /// <summary>
    /// Golpe solo de efectos (impacto, destello, sonido, alma de quien golpea) en una marioneta: su vida no cambia aquí.
    /// Algunos enemigos restan siempre 1 por golpe (<c>damageOverride</c>), así que la vida se guarda y se repone, y
    /// nunca baja a 0 en medio (moriría solo en este PC).
    /// </summary>
    private static void HitWithoutDamage(HealthManager health, HitInstance hit, On.HealthManager.orig_Hit orig) {
        var hp = health.hp;
        health.hp = Math.Max(hp, 2);
        hit.Multiplier = 0f;
        _replaying = true;
        try {
            if (orig != null) {
                orig(health, hit);
            } else {
                health.Hit(hit);
            }
        } finally {
            health.hp = hp;
            _replaying = false;
        }
    }

    // =====================================================================================================
    // Golpes locales a marionetas
    // =====================================================================================================

    private static readonly System.Reflection.FieldInfo JarEnemyField = typeof(SpawnJarControl).GetField("enemyToSpawn",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

    /// <summary>Distancia (en x y en y) a otro jugador a la que el Moss Charger ya no sale de la tierra.</summary>
    private const float EmergeClearance = 4f;

    /// <summary>
    /// El Moss Charger sale de la tierra a 14 del caballero de su PC (`Appear X`, en "Emerge Left/Right") y ya al salir
    /// tiene su caja de daño (en "Emerge", durante la animación de salir). En el juego nunca sale encima del caballero,
    /// pero ese punto se elige con el caballero del PC que lo mueve y podía caer justo debajo del otro jugador: le pegaba
    /// mientras aún salía. Si es así, sale por el otro lado de su caballero (girado y embistiendo hacia el otro lado,
    /// como en el otro estado), si ese lado está dentro de su zona y libre.
    /// </summary>
    /// <returns>El estado al que pasa.</returns>
    private HutongGames.PlayMaker.FsmState AvoidEmergingOnPartner(HutongGames.PlayMaker.Fsm fsm,
        HutongGames.PlayMaker.FsmState toState) {
        if (toState.Name != "Emerge" || fsm.Name != "Mossy Control" || _session == null ||
            !_enemyFsms.TryGetValue(fsm, out var owner) || owner.Enemy.Puppet || owner.Enemy.Root == null) {
            return toState;
        }

        var variables = fsm.Variables;
        var appear = variables.FindFsmFloat("Appear X");
        var heroX = variables.FindFsmFloat("Hero X");
        var startY = variables.FindFsmFloat("Start Y");
        var speed = variables.FindFsmFloat("Current Charge Speed");
        var minX = variables.FindFsmFloat("X Min");
        var maxX = variables.FindFsmFloat("X Max");
        if (appear == null || heroX == null || startY == null || speed == null || minX == null || maxX == null ||
            !NearOtherPlayer(appear.Value, startY.Value)) {
            return toState;
        }

        // (si ese lado no vale, sale como en el juego: esperar escondido lo hacía intentarlo otra vez cada frame)
        var mirrored = 2f * heroX.Value - appear.Value;
        if (mirrored < minX.Value || mirrored > maxX.Value || NearOtherPlayer(mirrored, startY.Value)) {
            return toState;
        }

        appear.Value = mirrored;
        speed.Value = -speed.Value;
        var transform = owner.Enemy.Transform;
        var scale = transform.localScale;
        scale.x = -scale.x;
        transform.localScale = scale;
        Log.Info($"{owner.Enemy.Root.name}: iba a salir encima de otro jugador, sale por el otro lado");
        return toState;
    }

    private bool NearOtherPlayer(float x, float y) {
        foreach (var player in _session.Players) {
            if (player.IsLocal || player.Scene != _scene || !TryGetPlayerPosition(player.Id, out var position)) {
                continue;
            }

            if (Mathf.Abs(position.x - x) < EmergeClearance && Mathf.Abs(position.y - y) < EmergeClearance) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Acción de lanzar objetos que se está ejecutando (para seguir lo que saca del pool).</summary>
    private static HutongGames.PlayMaker.FsmStateAction _flinging;

    /// <summary>Llamadas a ObjectPool.Spawn anidadas (al crear un pool nuevo se llama a sí mismo).</summary>
    private static int _poolDepth;

    private static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        // Enemigos de arena: que su muerte no quede guardada mientras su combate no se gane (ver KeepArenaRestartable)
        InstallPaintHooks();
        On.HealthManager.Awake += (orig, self) => {
            orig(self);
            KeepArenaRestartable(self);
        };
        // Lo que lanzan las acciones Fling (el vómito de los Ogros Hongo): no lo guardan en ninguna variable, así que se
        // sigue lo que sacan del pool mientras se ejecutan. Lo que hace daño va a los demás como copia del original
        On.HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPool.OnEnter += (orig, self) => {
            _flinging = self;
            try {
                orig(self);
            } finally {
                _flinging = null;
            }
        };
        On.HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolVel.OnEnter += (orig, self) => {
            _flinging = self;
            try {
                orig(self);
            } finally {
                _flinging = null;
            }
        };
        // Las que crean "con el tiempo" lo hacen en OnUpdate, no al entrar (los disparos del Hollow Knight, la lluvia de
        // Nosk, el gas de los Fungus Flyer, el rastro de los Mushroom Roller, el de fuego de Grimm de la Pesadilla): solo
        // existían en el PC que mueve al enemigo y el compañero ni los veía ni le dañaban
        On.HutongGames.PlayMaker.Actions.FlingObjectsFromGlobalPoolTime.OnUpdate += (orig, self) => {
            _flinging = self;
            try {
                orig(self);
            } finally {
                _flinging = null;
            }
        };
        On.HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTime.OnUpdate += (orig, self) => {
            _flinging = self;
            try {
                orig(self);
            } finally {
                _flinging = null;
            }
        };
        On.HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPoolOverTimeV2.OnUpdate += (orig, self) => {
            _flinging = self;
            try {
                orig(self);
            } finally {
                _flinging = null;
            }
        };
        On.ObjectPool.Spawn_GameObject_Transform_Vector3_Quaternion += (orig, prefab, parent, position, rotation) => {
            // Si el pool aún no tiene copias de ese prefab, Spawn crea el pool y se llama a sí mismo: solo cuenta la llamada
            // de fuera (si no, el mismo objeto se apuntaba dos veces y el otro PC recibía una copia huérfana)
            _poolDepth++;
            GameObject spawned;
            try {
                spawned = orig(prefab, parent, position, rotation);
            } finally {
                _poolDepth--;
            }

            if (_poolDepth == 0 && _flinging != null && spawned != null && IsGameplay(spawned)) {
                _active?.OnSpawned(_flinging, spawned, pooled: true);
            }

            return spawned;
        };
        On.HealthManager.Hit += (orig, self, hit) => {
            var sync = _active;
            // Lo que golpea la copia de un objeto compartido que mueve otro PC (Cloth) ya lo golpeó el original allí, y
            // de allí llega reenviado si hace falta: aquí, a un enemigo real o a una marioneta, contaba otra vez. Las trampas
            // no: los pinchos del Coliseo siguen al PC que los lleva y están igual en todos, pero solo dañan al enemigo real
            // (la marioneta descarta su golpe, ver abajo). Descartados también aquí, un enemigo que movía el PC que no lleva
            // los pinchos no moría con ellos en ninguno: los guardias de pico seguían vivos sobre los pinchos (issue #35)
            if (sync != null && !_playingFx && hit.Source != null && sync._byHealth.ContainsKey(self) &&
                !IsWorldHazard(hit) && FsmStateSync.IsRemoteCopy(hit.Source)) {
                return;
            }

            if (_playingFx || sync == null || !sync._byHealth.TryGetValue(self, out var enemy) || !enemy.Puppet) {
                orig(self, hit);
                return;
            }

            // El ácido, los pinchos y las prensas también dañan al enemigo real en el PC que lo mueve: reenviado, contaba
            // dos veces
            if (IsWorldHazard(hit)) {
                return;
            }

            // Como el juego: tras un golpe, el enemigo no recibe otro durante 0,2 s (0,15 si lo bloqueó). Un hechizo que
            // sigue tocándolo lo golpea cada frame y el juego descarta esos golpes; en la marioneta se enviaban todos al PC
            // que lo mueve, que quita esa ventana a los golpes de otros y los contaba todos: una bola de fuego quitaba
            // varias veces su daño (issue #21). La ventana de la marioneta solo la abren los golpes de este PC (ver OnHitFx)
            var evaded = EvasionField != null && (float) EvasionField.GetValue(self) > 0f;
            if (!evaded) {
                sync.SendHit(enemy, hit);
            }

            if (hit.AttackType == AttackTypes.Nail) {
                sync.ForwardNailTriggers(enemy, self.gameObject);
            }

            if (!evaded && self.hp > 0) {
                // Efectos del golpe y alma para quien golpea, sin quitar vida aquí (la quita el dueño)
                HitWithoutDamage(self, hit, orig);
            }
        };

        // Una marioneta no retrocede por su cuenta: su posición llega del PC que la mueve, retroceso incluido. Los golpes que
        // se reproducen en ella (también el aguijón onírico) pasaban por RecoilByDirection: con `freezeInPlace` disparaba
        // OnHandleFreeze, que en los Tiktik (`Climber.Stun`) volvía a arrancar su corrutina de andar aunque estuviera
        // apagado, y además mandaba RECOIL HORIZONTAL / HIT LEFT... a sus FSM, que se reenviaban al PC que la mueve
        On.Recoil.RecoilByDirection += (orig, self, direction, magnitude) => {
            var sync = _active;
            var health = sync != null && self != null ? self.GetComponent<HealthManager>() : null;
            if (health != null && sync._byHealth.TryGetValue(health, out var enemy) && enemy.Puppet) {
                return;
            }

            orig(self, direction, magnitude);
        };

        // Daño que no pasa por Hit: nubes de Spore Shroom y Defender's Crest. Se mide lo que quitó (con la vida subida para
        // que no muera dentro) y se aplica aquí con la vida extra de los jefes o, en una marioneta, se envía a quien la mueve
        On.HealthManager.ApplyExtraDamage += (orig, self, damage) =>
            MeasuredDamage(self, DamageKind.Extra, () => orig(self, damage));
        // Moscas de Flukenest: restan la vida directamente y llaman a Die
        On.SpellFluke.DoDamage += (orig, self, target, recursion, burst) => {
            var health = target != null ? target.GetComponent<HealthManager>() : null;
            if (health == null) {
                orig(self, target, recursion, burst);
                return;
            }

            MeasuredDamage(health, DamageKind.Subtract, () => orig(self, target, recursion, burst));
        };
        // Una marioneta no muere aquí por su cuenta (KillOnContact, liana que cae encima...): lo decide quien la mueve, que
        // avisa de la muerte. Antes moría solo en este PC (geo y diario aquí) y en el otro seguía vivo
        On.HealthManager.Die += (orig, self, direction, attackType, ignoreEvasion) => {
            var sync = _active;
            if (sync != null && !self.isDead && sync._byHealth.TryGetValue(self, out var enemy)) {
                if (enemy.Puppet) {
                    sync.SendDamage(enemy, DamageKind.Kill, 0, attackType);
                    return;
                }

                enemy.KilledBy = attackType;
                sync.SendCorpseDeath(enemy);
            }

            orig(self, direction, attackType, ignoreEvasion);
        };

        On.PlayMakerFSM.InitTemplate += (orig, self) => {
            var old = _active != null ? self.Fsm : null;
            orig(self);
            // Un error aquí no puede salir: Unity apagaría para siempre la lógica que se está encendiendo
            try {
                _active?.ReplaceFsm(self, old);
            } catch (Exception e) {
                Log.Error($"{self.gameObject.name}/{self.FsmName}: no se pudo volver a apuntar al encenderse: {e}");
            }
        };

        // Estados de la lógica de los enemigos reales: los que suenan, también en las marionetas
        On.HutongGames.PlayMaker.Fsm.SwitchState += (orig, self, toState) => {
            if (toState != null && _active != null && (_active.HoldCorpse(self) || _active.HoldWake(self, toState))) {
                SwitchToStateField?.SetValue(self, null);
                return;
            }

            if (toState != null && _active != null) {
                toState = _active.AvoidEmergingOnPartner(self, toState);
            }

            var fromState = self.ActiveState;
            try {
                orig(self, toState);
            } catch (Exception e) when (_active != null && _active._enemyFsms.TryGetValue(self, out var copy) &&
                                        (copy.Enemy.Puppet || copy.Enemy.DiedElsewhere)) {
                // Una copia (o una muerte que llegó de otro PC) con una acción que falla: sus variables no las preparó su
                // lógica aquí. Las espadas de Xero persiguen a un objetivo que en la copia nunca se puso, y la excepción
                // cortaba su muerte antes de marcarlo muerto: Xero seguía vivo en todos menos en el PC que lo movía
                // Sin "Exception" en el texto: es un caso previsto, no un error del mod
                Log.Warn($"{self.GameObjectName}/{self.Name}: {toState?.Name} falló en la copia " +
                         $"({e.GetType().Name.Replace("Exception", "")} en {FirstFrame(e)}); sigue");
            }

            var sync = _active;
            if (sync?._session != null && toState != null && sync._enemyFsms.TryGetValue(self, out var switching)) {
                sync.OnCalmFsmState(switching.Enemy, switching.Index, fromState, toState);
            }

            if (sync?._session != null && toState?.Name == "Ready" && self.Name == GrimmSpikeFsm) {
                sync.PlaceGrimmSpikes(self);
            }

            if (sync?._session != null && toState != null && IsDeathState(toState.Name) &&
                sync._enemyFsms.TryGetValue(self, out var dying) && !dying.Enemy.Puppet) {
                if (!dying.Enemy.DeathState) {
                    dying.Enemy.DeathStateAtZeroHp = dying.Enemy.Health != null && dying.Enemy.Health.hp <= 0;
                }

                dying.Enemy.DeathState = true;
            }

            if (sync?._session != null && toState != null && sync._soundFsms.Count > 0) {
                sync.OnFsmState(self, toState);
                // Entrar en ese estado provocó otro cambio dentro (un aviso de otra FSM): el de dentro ya se avisó antes
                // que este, y el último que recibían los demás era el viejo (con él, sus efectos continuos)
                if (self.ActiveState != null && self.ActiveState != toState) {
                    sync.OnFsmState(self, self.ActiveState);
                }
            }

            // Ya avisado a los demás (llevan el mismo estado): desde aquí su final es de este PC
            if (sync?._session != null && toState?.Name == FinaleState && sync._enemyFsms.TryGetValue(self, out var finale) &&
                !finale.Enemy.Puppet && finale.Enemy.Root != null && IsFinaleBoss(finale.Enemy.Root.name)) {
                sync.StartFinale(finale.Enemy, null);
            }
        };

        // Lo que crea la lógica de los enemigos reales (proyectiles, crías, efectos)
        On.HutongGames.PlayMaker.Actions.SpawnObjectFromGlobalPool.OnEnter += (orig, self) => {
            if (_active != null && _active.SkipsCorpseSpawn(self, self.gameObject?.Value)) {
                self.Finish();
                return;
            }

            orig(self);
            _active?.OnSpawned(self, self.storeObject?.Value, pooled: true);
        };
        // La cámara no despierta la lógica de una marioneta (ver HoldPuppetActivation)
        On.FSMActivator.Activate += (orig, self) => {
            if (!HoldPuppetActivation(self)) {
                orig(self);
            }
        };
        On.FSMActivator.ActivateStaggered += (orig, self) => HoldPuppetActivation(self) ? NoRoutine() : orig(self);
        On.HealthManager.OnEnable += (orig, self) => {
            orig(self);
            _active?.NoteEnabled(self);
        };

        On.HutongGames.PlayMaker.Actions.CreateObject.OnEnter += (orig, self) => {
            if (_active != null && _active.SkipsCorpseSpawn(self, self.gameObject?.Value)) {
                self.Finish();
                return;
            }

            orig(self);
            _active?.OnSpawned(self, self.storeObject?.Value, pooled: false);
            _active?.OnSceneCreated(self, self.storeObject?.Value);
        };

        // Los invocadores creados de antemano (el Rey Vengamosca del Salón de los Dioses: "Set GG" los crea apagados y
        // "GG Summon" los enciende): se avisan como el CreateObject de ese prefab de la misma FSM ("Summon" fuera del
        // Salón), que el otro PC ya sabe crear. Antes solo salían en el PC que movía al jefe
        On.GetNextPreSpawnedGameObject.OnEnter += (orig, self) => {
            orig(self);
            if (_active != null && self.storeObject?.Value != null && PreSpawnedCreator(self) is { } create) {
                _active.OnSpawned(create, self.storeObject.Value, pooled: false);
            }
        };

        // Los avisos de fuera a la lógica de una marioneta (parada aquí) van al PC que la mueve
        On.HutongGames.PlayMaker.Fsm.ProcessEvent += (orig, self, fsmEvent, eventData) => {
            // La vida de un jefe real llegó a cero y su lógica lo atiende (la muerte de Grimm va por ZERO HP, sin
            // HealthManager.Die): desde ahí sus avisos a todos son los de después de vencerlo
            if (fsmEvent?.Name == ZeroHpEvent && _active != null && _active._enemyFsms.TryGetValue(self, out var dying) &&
                !dying.Enemy.Puppet && Handles(self, ZeroHpEvent)) {
                dying.Enemy.ZeroHp = true;
                dying.Enemy.ZeroHpAt = Time.unscaledTime;
            }

            // El remitente antes de procesarlo: `Fsm.EventData` es estático y los avisos que se mandan dentro lo cambian.
            // Con `eventData` se usa ese (si su remitente es null, es que no lo tiene: no se toma el estático). Sin él y sin
            // ninguna FSM ejecutándose, el aviso viene del código del juego (el TAKE DAMAGE del aguijón, en
            // DamageEnemies) y no tiene remitente: el estático era el de un aviso anterior, a veces de otro enemigo, y el
            // aviso se tomaba por lógica de ese enemigo y no se reenviaba (el Rey Vengamosca no se soltaba de su percha)
            var sentBy = eventData != null ? eventData.SentByFsm
                : HutongGames.PlayMaker.FsmExecutionStack.ExecutingFsm != null ? HutongGames.PlayMaker.Fsm.EventData?.SentByFsm
                : null;
            orig(self, fsmEvent, eventData);
            var sync = _active;
            if (sync?._session == null || fsmEvent == null || _replaying || _playingFx || _spawningCopy || _settingPuppet ||
                FsmStateSync.IsApplyingRemote || fsmEvent.Name == "FINISHED" ||
                !sync._enemyFsms.TryGetValue(self, out var target) || !target.Enemy.Puppet) {
                return;
            }

            // Los de otro enemigo son de su lógica: ya pasan en el PC que los mueve. Uno cuyo remitente es la propia FSM no:
            // PlayMaker pone como remitente a la FSM que recibe un aviso mandado desde código (Fsm.Event), y la lógica de la
            // marioneta está parada, así que no puede mandárselo ella. Es el TAKE DAMAGE del aguijón de este jugador: antes
            // se tomaba por lógica del enemigo y no llegaba al PC que lo mueve (el Rey Vengamosca no se soltaba si le
            // pegaba otro)
            var sender = sentBy == self ? null : sentBy;
            if (sender != null && (sync._enemyFsms.ContainsKey(sender) || FsmStateSync.IsSharedController(sender))) {
                return;
            }

            // DISABLE sin remitente es el que manda PlayMaker al apagarse la FSM en este PC (ver _settingPuppet)
            if (sender == null && fsmEvent.Name == PlayMakerDisableEvent) {
                return;
            }

            sync.ForwardEvent(target.Enemy, target.Index, fsmEvent.Name);
        };

        // Los avisos a todos de la sala, o a un objeto, no llegan a la lógica de una marioneta (parada, fuera de la lista de
        // FSM activas)
        On.HutongGames.PlayMaker.Actions.SendEventByName.OnEnter += (orig, self) => {
            // A quién saca de su jaula, antes de que salga (al salir deja la jaula)
            var released = _active?.ReleaseTarget(self);
            orig(self);
            _active?.ForwardBroadcast(self);
            if (released != null) {
                _active?.OnReleased(released);
            }
        };

        // Los avisos a un objeto (también los que salen con retraso, que no pasan por SendEventByName) solo llegan a sus FSM
        // encendidas: las órdenes de un controlador de batalla a una marioneta se miran aquí (ver OnControllerOrder)
        On.HutongGames.PlayMaker.Fsm.BroadcastEventToGameObject_GameObject_FsmEvent_FsmEventData_bool_bool +=
            (orig, self, go, fsmEvent, eventData, toChildren, excludeSelf) => {
                orig(self, go, fsmEvent, eventData, toChildren, excludeSelf);
                _active?.OnControllerOrder(self, go, fsmEvent);
            };

        // Al empezar a cambiar de sala (aún dentro de la anterior): los enemigos que movía este PC, a los demás
        On.GameManager.BeginSceneTransition += (orig, self, info) => {
            _active?.ReleaseAll();
            orig(self, info);
        };

        // Un jefe retenido dormido no golpea al caballero de este PC (en los demás, su marioneta recibe daño 0: ver Capture)
        On.HeroController.TakeDamage += (orig, self, source, side, amount, hazard) => {
            if (_active?.HeldDormant(source) == true) {
                return;
            }

            orig(self, source, side, amount, hazard);
        };

        // Daño recibido por un enemigo real: los demás de la sala lo ven
        On.HealthManager.TakeDamage += (orig, self, hit) => {
            orig(self, hit);
            var sync = _active;
            if (!_playingFx && sync?._session != null && sync._byHealth.TryGetValue(self, out var enemy) && !enemy.Puppet) {
                if (!IsWorldHazard(hit)) {
                    NoteHit(enemy, _applyingRemoteHit ? _remoteHitter : sync._session.LocalId);
                }

                sync.SendHitFx(enemy, hit);
            }
        };

        // Lo que hace el juego para que los enemigos vuelvan (sus datos "semipersistentes"): al descansar en un banco y al
        // morir. El banco no llama a SetBenchRespawn (pone el punto de reaparición dato a dato): sentarse no hacía nada y
        // los enemigos muertos seguían muertos; morir tampoco los devolvía
        On.GameManager.ResetSemiPersistentItems += (orig, self) => {
            orig(self);
            _active?.OnLocalRest();
        };

        // SetBenchRespawn no es descansar: lo llaman los puntos de reaparición al cruzarlos (`RespawnTrigger`), y estaba
        // enganchado: cruzar uno devolvía antes de tiempo los enemigos muertos de la sala

        // Los golpes de otros aplicados en este PC no dan alma a este jugador
        On.HeroController.SoulGain += (orig, self) => {
            if (!_applyingRemoteHit) {
                orig(self);
            }
        };
    }

    /// <summary>Aviso interno para golpes de otro jugador a objetos que esperan daño con <c>ReceivedDamage</c>.</summary>
    private const string RemoteDamageEvent = "__HKMP_DAMAGE__";

    /// <summary>
    /// Un golpe de este jugador a una marioneta: si su lógica (parada aquí) esperaba un aguijonazo en su caja
    /// (<c>Trigger2dEvent</c> con la etiqueta "Nail Attack") o daño (<c>ReceivedDamage</c>), su aviso va al PC que la mueve.
    /// El golpe final de la Radiancia (FINAL HIT), devolver el escupitajo del Gulka y devolver o romper el cristal del
    /// Cazador de Cristal funcionan así.
    /// </summary>
    private void ForwardNailTriggers(Enemy enemy, GameObject struck, bool nail = true) {
        if (enemy.Fsms == null) {
            return;
        }

        for (var i = 0; i < enemy.Fsms.Length && i <= byte.MaxValue; i++) {
            var fsm = enemy.Fsms[i];
            if (fsm == null || fsm.enabled || fsm.gameObject != struck) {
                continue;
            }

            // Se mira en todos sus estados: el de la marioneta es el del último traspaso (o ninguno, si este PC nunca la
            // movió), y la copia de algo creado en combate nace parada en su estado inicial. El PC que la mueve solo atiende
            // el aviso que espera en su estado de ahora
            HashSet<string> sent = null;
            var hasReceivedDamage = false;
            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    // (también la variante por capa: el escupitajo del Gulka se devuelve de un aguijonazo con ella)
                    if (nail && NailTrigger(action, out var eventName, out _) &&
                        (sent ??= new HashSet<string>()).Add(eventName)) {
                        Log.Info($"{enemy.Root.name}/{fsm.FsmName}: {eventName} por un aguijonazo de este PC, al PC que lo mueve");
                        ForwardEvent(enemy, (byte) i, eventName);
                    }

                    if (!hasReceivedDamage && ReceivedDamageTrigger(action, out _)) {
                        hasReceivedDamage = true;
                    }
                }
            }

            // El aviso real de ReceivedDamage (p. ej. COLLIDE en el cristal clavado) solo se manda en el PC que lo mueve si
            // su estado actual tiene ReceivedDamage: en vuelo ese mismo nombre lo clavaría en el aire
            if (hasReceivedDamage) {
                ForwardEvent(enemy, (byte) i, RemoteDamageEvent);
            }
        }
    }

    private static bool ReceivedDamageTrigger(HutongGames.PlayMaker.FsmStateAction action,
        out HutongGames.PlayMaker.Actions.ReceivedDamage received) {
        if (action is HutongGames.PlayMaker.Actions.ReceivedDamage { Enabled: true } r &&
            r.sendEvent != null && !string.IsNullOrEmpty(r.sendEvent.Name) &&
            (r.fsmName == null || r.fsmName.IsNone || string.IsNullOrEmpty(r.fsmName.Value) ||
             r.fsmName.Value == "damages_enemy")) {
            received = r;
            return true;
        }

        received = null;
        return false;
    }

    /// <summary>
    /// Si la acción espera un aguijonazo en su caja (Trigger2dEvent o Trigger2dEventLayer con la etiqueta "Nail Attack"):
    /// su aviso y la variable donde guarda el objeto que la golpeó.
    /// </summary>
    private static bool NailTrigger(HutongGames.PlayMaker.FsmStateAction action, out string eventName,
        out HutongGames.PlayMaker.FsmGameObject store) {
        eventName = null;
        store = null;
        switch (action) {
            case HutongGames.PlayMaker.Actions.Trigger2dEvent trigger
                when trigger.trigger != PlayMakerUnity2d.Trigger2DType.OnTriggerExit2D &&
                     trigger.collideTag?.Value == "Nail Attack":
                eventName = trigger.sendEvent?.Name;
                store = trigger.storeCollider;
                break;
            case HutongGames.PlayMaker.Actions.Trigger2dEventLayer layer
                when layer.trigger != PlayMakerUnity2d.Trigger2DType.OnTriggerExit2D &&
                     layer.collideTag?.Value == "Nail Attack":
                eventName = layer.sendEvent?.Name;
                store = layer.storeCollider;
                break;
        }

        return action.Enabled && !string.IsNullOrEmpty(eventName);
    }

    private static GameObject _remoteNail;
    private static HutongGames.PlayMaker.FsmFloat _remoteNailDirection;

    private GameObject EnsureRemoteNail(Enemy enemy, SessionPlayer from) {
        if (_remoteNail == null || _remoteNailDirection == null) {
            if (_remoteNail != null) {
                UnityEngine.Object.Destroy(_remoteNail);
            }

            var nail = new GameObject("HKMultiplayer aguijón remoto");
            nail.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(nail);
            var nailFsm = nail.AddComponent<PlayMakerFSM>();
            // Apagado no pasa por su Awake: su Fsm se crea aquí (como en el editor)
            nailFsm.Reset();
            nailFsm.FsmName = "damages_enemy";
            var direction = new HutongGames.PlayMaker.FsmFloat("direction");
            var damage = new HutongGames.PlayMaker.FsmInt("damageDealt") { Value = 1 };
            nailFsm.FsmVariables.FloatVariables = new[] { direction };
            nailFsm.FsmVariables.IntVariables = new[] { damage };
            _remoteNail = nail;
            _remoteNailDirection = direction;
        }

        if (TryGetPlayerPosition(from.Id, out var hitter)) {
            var target = enemy.Transform.position;
            var dx = target.x - hitter.x;
            var dy = target.y - hitter.y;
            _remoteNailDirection.Value = Mathf.Abs(dy) > Mathf.Abs(dx) ? (dy > 0f ? 90f : 270f) : (dx > 0f ? 0f : 180f);
            _remoteNail.transform.position = hitter;
        }

        return _remoteNail;
    }

    /// <summary>
    /// Antes de atender aquí un aguijonazo que dio otro jugador en su PC: la lógica guarda el objeto que la golpeó y lee
    /// de su FSM `damages_enemy` hacia dónde iba el golpe (el Gulka devuelve así su escupitajo). Ese golpe no existe en
    /// este PC: se le da un aguijón de referencia (apagado, sin caja) con la dirección del golpe, deducida de dónde
    /// estaba ese caballero (a la derecha, izquierda, arriba o abajo del enemigo). Si no, salía siempre hacia la
    /// derecha, al revés si se golpeaba desde la derecha.
    /// </summary>
    private void PrepareRemoteNail(Enemy enemy, PlayMakerFSM fsm, string eventName, SessionPlayer from) {
        var state = fsm.Fsm.ActiveState;
        if (state == null || !TryGetPlayerPosition(from.Id, out _)) {
            return;
        }

        foreach (var action in state.Actions) {
            if (!NailTrigger(action, out var name, out var store) || name != eventName || store == null || store.IsNone) {
                continue;
            }

            store.Value = EnsureRemoteNail(enemy, from);
        }
    }

    /// <summary>
    /// Golpe de otro jugador a un objeto que espera daño en su estado actual (<c>ReceivedDamage</c>, como el cristal del
    /// Cazador de Cristal clavado en el suelo). Solo se aplica si el estado actual lo espera.
    /// </summary>
    private void ApplyRemoteDamage(Enemy enemy, PlayMakerFSM fsm, SessionPlayer from) {
        var state = fsm.Fsm.ActiveState;
        if (state == null) {
            return;
        }

        foreach (var action in state.Actions) {
            if (!ReceivedDamageTrigger(action, out var received)) {
                continue;
            }

            var nail = EnsureRemoteNail(enemy, from);
            if (received.storeGameObject != null && !received.storeGameObject.IsNone) {
                received.storeGameObject.Value = nail;
            }

            fsm.SendEvent(received.sendEvent.Name);
            return;
        }
    }

    private enum DamageKind : byte {
        /// <summary><c>ApplyExtraDamage</c>: nubes de Spore Shroom, Defender's Crest y estiércol.</summary>
        Extra,

        /// <summary>Resta directa (<c>SpellFluke.DoDamage</c>).</summary>
        Subtract,

        /// <summary>Muerte directa (<c>Die</c> sin pasar por la vida).</summary>
        Kill
    }

    /// <summary>
    /// Golpes del mundo, no de un jugador: ácido, salpicadura y agua de la Ciudad, y los genéricos de 50 o más (pinchos,
    /// prensas de los ascensores, pinchos del Coliseo: <c>damages_enemy</c> con 50 o 9999). Ningún ataque del caballero ni
    /// de sus acompañantes llega a 50.
    /// </summary>
    private static bool IsWorldHazard(HitInstance hit) =>
        hit.AttackType is AttackTypes.Acid or AttackTypes.Splatter or AttackTypes.RuinsWater ||
        hit.AttackType == AttackTypes.Generic && hit.DamageDealt >= 50;

    /// <summary>
    /// Ejecuta algo que resta vida sin pasar por Hit y lo mide: con la vida subida antes, no puede morir dentro. En una
    /// marioneta la vida queda como estaba y el daño va a quien la mueve; en un enemigo real se aplica con la vida extra
    /// del host (<see cref="Features.Difficulty"/>, que solo actuaba en TakeDamage) y muere si llega a 0.
    /// </summary>
    private static void MeasuredDamage(HealthManager health, DamageKind kind, Action run) {
        var sync = _active;
        if (sync == null || health == null || health.isDead) {
            run();
            return;
        }

        const int Reserve = 100000;
        var before = health.hp;
        health.hp = before + Reserve;
        try {
            run();
        } finally {
            var dealt = before + Reserve - health.hp;
            health.hp = before;
            if (dealt > 0) {
                if (sync._byHealth.TryGetValue(health, out var enemy) && enemy.Puppet) {
                    sync.SendDamage(enemy, kind, dealt, AttackTypes.Generic);
                } else {
                    ApplyDamage(health, kind, dealt, AttackTypes.Generic);
                }
            }
        }
    }

    /// <summary>Lo que hace el juego con ese daño, con la vida extra de los jefes.</summary>
    private static void ApplyDamage(HealthManager health, DamageKind kind, int damage, AttackTypes attackType) {
        if (health == null || health.isDead) {
            return;
        }

        if (kind == DamageKind.Kill) {
            health.Die(null, attackType, true);
            return;
        }

        health.hp = Math.Max(health.hp - Features.Difficulty.ScaleDamage(health, damage), -50);
        if (health.hp <= 0) {
            health.Die(null, attackType, kind == DamageKind.Extra);
        }
    }

    private void SendDamage(Enemy enemy, DamageKind kind, int damage, AttackTypes attackType) {
        if (_session == null || !_session.CanSend || enemy.Health == null || enemy.Health.isDead) {
            return;
        }

        var writer = _session.Begin(EnemyDamage);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(enemy.Id);
        writer.WriteByte((byte) kind);
        writer.WriteInt(damage);
        writer.WriteByte((byte) attackType);
        _session.End();
    }

    private void OnDamage(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var kind = (DamageKind) reader.ReadByte();
        var damage = Mathf.Clamp(reader.ReadInt(), 0, 1000);
        var attackType = (AttackTypes) reader.ReadByte();
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var enemy) || enemy.Puppet || enemy.Health == null ||
            enemy.Health.isDead || kind > DamageKind.Kill) {
            return;
        }

        if (kind == DamageKind.Kill) {
            Log.Info($"{enemy.Root.name}: muere en el PC de {from.Name} (sin golpe)");
        }

        ApplyDamage(enemy.Health, kind, damage, attackType);
    }

    private void SendHit(Enemy enemy, HitInstance hit) {
        if (!_session.CanSend || hit.DamageDealt <= 0 || enemy.Health.isDead) {
            return;
        }

        NoteHit(enemy, _session.LocalId);

        var writer = _session.Begin(EnemyHit);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(enemy.Id);
        writer.WriteInt(hit.DamageDealt);
        writer.WriteByte((byte) hit.AttackType);
        writer.WriteFloat(hit.GetActualDirection(enemy.Transform));
        writer.WriteBool(hit.IgnoreInvulnerable);
        writer.WriteFloat(hit.MagnitudeMultiplier);
        writer.WriteFloat(hit.Multiplier);
        writer.WriteByte((byte) hit.SpecialType);
        _session.End();
    }

    // =====================================================================================================
    // Diagnóstico
    // =====================================================================================================

    /// <summary>Golpes y sonidos de otros reproducidos en marionetas.</summary>
    public int HitFxPlayed { get; private set; }

    public int EffectsPlayed { get; private set; }

    /// <summary>Jugadores caídos o en pausa (no mueven enemigos).</summary>
    private string DescribeInactive() {
        var text = new StringBuilder();
        if (_session == null) {
            return string.Empty;
        }

        foreach (var player in _session.Players) {
            if (Features.PartyState.IsInactive(player.Id)) {
                text.Append(text.Length > 0 ? "," : string.Empty).Append(player.Id);
            }
        }

        return text.ToString();
    }

    public IEnumerable<string> Describe() {
        yield return $"efectos de golpes ajenos={HitFxPlayed} efectos de marionetas={EffectsPlayed} " +
                     $"fsm con sonido={_soundFsms.Count} sala={_scene} dueño={_session?.OwnerOf(_scene)} " +
                     $"inactivos={DescribeInactive()}";
        foreach (var enemy in _enemies) {
            if (enemy.Root == null) {
                yield return $"id={enemy.Id:x8} MUERTO (ya no existe)";
                continue;
            }

            var p = enemy.Transform.position;
            if (enemy.Health == null) {
                yield return $"{enemy.Root.name} id={enemy.Id:x8} {(enemy.Puppet ? "copia" : "creado")} pos=({p.x:0.00},{p.y:0.00})";
                continue;
            }

            yield return $"{enemy.Root.name} id={enemy.Id:x8} {(enemy.Puppet ? "marioneta" : "real")}{(enemy.Spawned ? " creado" : "")}" +
                         $" mueve={ControllerOf(enemy, _session.OwnerOf(_scene))}" +
                         $" hp={enemy.Health.hp}{(enemy.Damage != null ? $" daño={enemy.Damage.damageDealt}" : "")}" +
                         $"{(enemy.Health.isDead ? " MUERTO" : "")}{(enemy.Health.IsInvincible ? " invencible" : "")}" +
                         $"{(enemy.Root.activeInHierarchy ? "" : " (inactivo)")}" +
                         $"{(enemy.Root.GetComponent<Renderer>() is { enabled: false } ? " oculto" : "")}" +
                         $"{(enemy.Root.GetComponent<Collider2D>() is { enabled: false } ? " sin-caja" : "")} " +
                         $"pos=({p.x:0.00},{p.y:0.00}) giro={enemy.Transform.eulerAngles.z:0}" +
                         $"{(enemy.Body != null ? $" vel=({enemy.Body.velocity.x:0.00},{enemy.Body.velocity.y:0.00})" : "")}";
        }
    }

    /// <summary>
    /// Jefes de la sala (vida de jefe): por cada FSM, su estado y los eventos que lo hacen avanzar, y las transiciones
    /// globales (para saber cómo despertarlos).
    /// </summary>
    public IEnumerable<string> DescribeBosses() {
        foreach (var enemy in _enemies) {
            // Los de mucha vida y los que el juego tiene por jefes (estatua en el Salón de los Dioses): la Madre Gruz o el
            // Falso Caballero (65 por fase) tienen menos de BossHp
            if (enemy.Root == null || enemy.Health == null || enemy.Fsms == null ||
                enemy.Health.hp < BossHp && !Features.Difficulty.IsBoss(enemy.Health)) {
                continue;
            }

            var p = enemy.Transform.position;
            var arena = BattleSceneField?.GetValue(enemy.Health) as GameObject;
            yield return $"jefe {enemy.Root.name} hp={enemy.Health.hp} pos=({p.x:0.0},{p.y:0.0}) {(enemy.Puppet ? "marioneta" : "real")}" +
                         $" arena={(arena != null ? arena.name : "-")} dormido={enemy.DormantState ?? "-"} despierto={enemy.Awake}" +
                         $" esperando={enemy.WaitingWake}{(enemy.Health.isDead ? " MUERTO" : "")}";
            foreach (var fsm in enemy.Fsms) {
                if (fsm == null) {
                    continue;
                }

                var state = fsm.Fsm.ActiveState;
                var exits = state == null
                    ? "-"
                    : string.Join(", ", Array.ConvertAll(state.Transitions, t => $"{t.EventName}->{t.ToState}"));
                var globals = string.Join(", ", Array.ConvertAll(fsm.FsmGlobalTransitions, t => $"{t.EventName}->{t.ToState}"));
                yield return $"  {fsm.gameObject.name}/{fsm.FsmName} estado={fsm.ActiveStateName} sale=[{exits}] globales=[{globals}]";
            }
        }
    }

    /// <summary>Piezas del primer enemigo con ese nombre: si se ven, posición local y animación.</summary>
    public IEnumerable<string> DescribeParts(string name) {
        foreach (var enemy in _enemies) {
            if (enemy.Root == null || enemy.Parts == null || !enemy.Root.name.StartsWith(name, StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            foreach (var part in enemy.Parts) {
                if (part.Transform == null) {
                    continue;
                }

                var local = part.Transform.localPosition;
                var clip = part.Animator != null && part.Animator.CurrentClip != null ? part.Animator.CurrentClip.name : "-";
                var drawn = part.Renderer == null ? "-" : part.Renderer.enabled ? "sí" : "no";
                var angle = part.Transform.localEulerAngles.z;
                yield return $"{enemy.Root.name}/{part.Transform.name}{(part.Key != 0 ? " (fuera)" : "")} " +
                             $"{(part.Transform.gameObject.activeSelf ? "visible" : "oculta")} dibujada={drawn} " +
                             $"pos=({local.x:0.00},{local.y:0.00}) giro={angle:0} escala={part.Transform.localScale.x:0.00} anim={clip}";
            }

            yield break;
        }
    }

    /// <summary>Golpea al enemigo vivo y activo con ese nombre, como un golpe de aguijón del jugador.</summary>
    /// <summary>Golpe de aguijón de este jugador a un enemigo concreto, por su id (el que sale en la lista de enemigos).</summary>
    /// <summary>Lo mata solo en este PC, sin avisar a nadie (como una muerte perdida por el camino).</summary>
    public bool TestSilentKill(string name) {
        foreach (var enemy in _enemies) {
            if (enemy.Root != null && enemy.Health != null && !enemy.Health.isDead &&
                string.Equals(enemy.Root.name, name, StringComparison.OrdinalIgnoreCase)) {
                enemy.ReportedDead = true;
                enemy.Health.SetIsDead(true);
                enemy.Root.SetActive(false);
                return true;
            }
        }

        return false;
    }

    public bool TestHitId(uint id, int damage) {
        var hero = Knight.Instance;
        foreach (var enemy in _enemies) {
            if (enemy.Id == id && enemy.Root != null && enemy.Root.activeInHierarchy && enemy.Health != null &&
                !enemy.Health.isDead) {
                enemy.Health.Hit(new HitInstance {
                    Source = hero.gameObject, AttackType = AttackTypes.Nail, DamageDealt = damage, Multiplier = 1f,
                    MagnitudeMultiplier = 1f, Direction = 0f
                });
                return true;
            }
        }

        return false;
    }

    public bool TestHit(string namePrefix, int damage, AttackTypes type = AttackTypes.Nail) {
        var hero = Knight.Instance;
        foreach (var enemy in _enemies) {
            if (enemy.Root != null && enemy.Root.activeInHierarchy && enemy.Health != null && !enemy.Health.isDead &&
                string.Equals(enemy.Root.name, namePrefix, StringComparison.OrdinalIgnoreCase)) {
                enemy.Health.Hit(new HitInstance {
                    Source = hero.gameObject, AttackType = type, DamageDealt = damage, Multiplier = 1f,
                    MagnitudeMultiplier = 1f, Direction = 0f
                });
                return true;
            }
        }

        return false;
    }

    /// <summary>Golpea a todos los enemigos vivos y activos de la sala; devuelve cuántos.</summary>
    /// <summary>
    /// Golpea a todos los enemigos vivos. Con <paramref name="ignoreInvulnerable"/> falso, como un aguijonazo
    /// de verdad: no hiere a quien está invulnerable (un jefe rugiendo o entrando), que si no moría en momentos en que un
    /// jugador no puede herirlo y dejaba estados que el juego no tiene (el rugido del Maestro de Almas sin acabar).
    /// </summary>
    /// <summary>Por qué un HealthManager con ese nombre se sigue o no (los filtros del repaso).</summary>
    public IEnumerable<string> ExplainTracking(string name) {
        foreach (var health in Resources.FindObjectsOfTypeAll<HealthManager>()) {
            if (health == null || !health.gameObject.scene.isLoaded || !health.name.StartsWith(name, StringComparison.Ordinal)) {
                continue;
            }

            var tracked = _byHealth.TryGetValue(health, out var enemy);
            yield return $"{health.name} escena={health.gameObject.scene.name} activo={health.gameObject.activeInHierarchy} " +
                         $"seguido={tracked}{(tracked ? $"(id={enemy.Id:x8})" : "")} primero={health.GetComponent<HealthManager>() == health} " +
                         $"invocador={_spawnerHeld.Contains(health.gameObject)} jaula={_caged.ContainsKey(health)} " +
                         $"id={ScenePaths.StableHash(health.transform):x8} ocupado={_byId.ContainsKey(ScenePaths.StableHash(health.transform))} " +
                         $"sala={_scene} enemigos={_enemies.Count}";
        }
    }

    public int TestHitAll(int damage, bool ignoreInvulnerable = true) {
        var hero = Knight.Instance;
        var count = 0;
        foreach (var enemy in _enemies.ToArray()) {
            if (enemy.Root != null && enemy.Root.activeInHierarchy && enemy.Health != null && !enemy.Health.isDead &&
                (ignoreInvulnerable || CanBeStruck(enemy))) {
                // Como un aguijonazo (DamageEnemies.DoDamage): primero el aviso TAKE DAMAGE a su FSM. El Rey Vengamosca
                // colgado despierta con él; sin él, los golpes directos lo mataban sin que llegara a soltarse
                if (!ignoreInvulnerable) {
                    FSMUtility.SendEventToGameObject(enemy.Health.gameObject, "TAKE DAMAGE");
                }

                enemy.Health.Hit(new HitInstance {
                    Source = hero.gameObject, AttackType = AttackTypes.Nail, DamageDealt = damage, Multiplier = 1f,
                    MagnitudeMultiplier = 1f, Direction = 0f, IgnoreInvulnerable = ignoreInvulnerable
                });
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Si un aguijonazo de verdad podría alcanzarlo (se ve y tiene algo con lo que chocar). La Radiancia,
    /// escondida mientras se sube a la segunda arena, seguía perdiendo vida con los golpes directos y repetía la subida.
    /// </summary>
    private static bool CanBeStruck(Enemy enemy) {
        var renderer = enemy.Root.GetComponent<Renderer>();
        if (renderer != null && !renderer.enabled) {
            return false;
        }

        foreach (var collider in enemy.Root.GetComponentsInChildren<Collider2D>()) {
            if (collider.enabled && collider.gameObject.activeInHierarchy) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Avisa en el registro si alguien apaga el enemigo estando vivo, y desde dónde.</summary>
    private static void WatchDisable(Enemy enemy) {
        if (!TestMode || enemy.Root == null) {
            return;
        }

        // Puede que ya lo vigilara con otro identificador (lo creó su jaula antes de repasar la sala)
        var watch = enemy.Root.GetComponent<DisableWatch>() ?? enemy.Root.AddComponent<DisableWatch>();
        watch.Health = enemy.Health;
        watch.Id = enemy.Id;
    }

    /// <summary>Registra quién apaga un enemigo vivo.</summary>
    internal sealed class DisableWatch : MonoBehaviour {
        public HealthManager Health;
        public uint Id;

        private void OnDisable() {
            // Si sigue activo es que solo se apagó este componente; al descargar la sala se apaga todo
            if (Health == null || Health.isDead || gameObject.activeSelf || !gameObject.scene.isLoaded) {
                return;
            }

            var sync = _active;
            var enemy = sync != null && sync._byId.TryGetValue(Id, out var found) ? found : null;
            var caller = string.Join(" < ", Array.ConvertAll(new System.Diagnostics.StackTrace().GetFrames() ??
                                                             Array.Empty<System.Diagnostics.StackFrame>(),
                frame => $"{frame.GetMethod()?.DeclaringType?.Name}.{frame.GetMethod()?.Name}"));
            Log.Info($"[TEST] apagado vivo {name} id={Id:x8} hp={Health.hp} " +
                     $"{(enemy == null ? "sin seguir" : enemy.Puppet ? "marioneta" : "real")} " +
                     $"pos=({transform.position.x:0.00},{transform.position.y:0.00}) fsm={DescribeExecuting()} por {caller}");
        }

        private static string DescribeExecuting() {
            var fsm = HutongGames.PlayMaker.FsmExecutionStack.ExecutingFsm;
            return fsm == null ? "-" : $"{fsm.GameObjectName}/{fsm.Name}/{fsm.ActiveStateName}";
        }
    }

    /// <summary>Los que andan por paredes y techos (`Climber`): por dónde van y si tienen suelo.</summary>
    public IEnumerable<string> DescribeClimbers() {
        foreach (var enemy in _enemies) {
            var climber = enemy.Root != null ? enemy.Root.GetComponent<Climber>() : null;
            if (climber == null || enemy.Health == null || enemy.Health.isDead) {
                continue;
            }

            var p = enemy.Transform.position;
            var ground = ClimberCheckGround?.Invoke(climber, null);
            var box = climber.GetComponent<BoxCollider2D>();
            var turn = ClimberPreviousTurnPos?.GetValue(climber) is Vector2 value ? value : Vector2.zero;
            yield return $"{enemy.Root.name} {(enemy.Puppet ? "marioneta" : "real")} pos=({p.x:0.00},{p.y:0.00}) " +
                         $"giro={enemy.Transform.eulerAngles.z:0.0} suelo={ground} vel=({enemy.Body?.velocity.x:0.00},{enemy.Body?.velocity.y:0.00}) " +
                         $"velocidad={climber.speed:0.00} giroTiempo={climber.spinTime:0.00} minGiro={climber.minTurnDistance:0.00} " +
                         $"caja=({box?.size.x:0.00},{box?.size.y:0.00}) centro=({box?.offset.x:0.00},{box?.offset.y:0.00}) " +
                         $"ultimoGiro=({turn.x:0.00},{turn.y:0.00})";
        }
    }

    /// <summary>
    /// El enemigo vivo y visible más cercano a <paramref name="position"/> (a menos de <paramref name="maxDistance"/>), por
    /// su número, que es el mismo en todos los PCs. 0 si no hay ninguno. La distancia en vertical cuenta 1,8 veces, como
    /// la pantalla, que es más ancha que alta: así se elige el que se ve, no uno de otro piso.
    /// </summary>
    public uint NearestEnemyId(Vector3 position, float maxDistance) {
        uint best = 0;
        var bestDistance = maxDistance * maxDistance;
        foreach (var enemy in _enemies) {
            if (enemy.Root == null || !enemy.Root.activeInHierarchy || enemy.Health == null || enemy.Health.GetIsDead() ||
                enemy.Renderer != null && !enemy.Renderer.enabled) {
                continue;
            }

            var offset = enemy.Transform.position - position;
            var distance = offset.x * offset.x + offset.y * offset.y * 3.24f;
            if (distance < bestDistance) {
                bestDistance = distance;
                best = enemy.Id;
            }
        }

        return best;
    }

    /// <summary>Dónde está ahora el enemigo de ese número y lo alto que llega su caja (false si ya no está o murió).</summary>
    public bool TryGetEnemyTop(uint id, out Vector3 top) {
        if (_byId.TryGetValue(id, out var enemy) && enemy.Root != null && enemy.Root.activeInHierarchy &&
            enemy.Health != null && !enemy.Health.GetIsDead()) {
            var position = enemy.Transform.position;
            top = enemy.Collider != null
                ? new Vector3(enemy.Collider.bounds.center.x, enemy.Collider.bounds.max.y, position.z)
                : position;
            return true;
        }

        top = default;
        return false;
    }

    /// <summary>Lleva a este jugador junto al primer enemigo con ese nombre.</summary>
    public bool TryGetPosition(string namePrefix, out Vector3 position) {
        foreach (var enemy in _enemies) {
            if (enemy.Root != null && enemy.Root.name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase)) {
                position = enemy.Transform.position;
                return true;
            }
        }

        position = default;
        return false;
    }
}

/// <summary>Avisa de los golpes de este jugador que tocan una copia sin vida propia (ver EnemySync.OnNailTouch).</summary>
internal sealed class NailCatcher : MonoBehaviour {
    private void OnTriggerEnter2D(Collider2D other) => Check(other.gameObject);

    private void OnCollisionEnter2D(Collision2D collision) => Check(collision.gameObject);

    private void Check(GameObject other) {
        if (other.CompareTag("Nail Attack")) {
            EnemySync.OnNailTouch(gameObject, nail: true);
        } else if (IsDamageSource(other)) {
            EnemySync.OnNailTouch(gameObject, nail: false);
        }
    }

    private static bool IsDamageSource(GameObject go) {
        var fsm = FSMUtility.LocateFSM(go, "damages_enemy");
        if (fsm == null) {
            return false;
        }

        var damage = fsm.FsmVariables.FindFsmInt("damageDealt");
        return damage != null && damage.Value > 0;
    }
}
