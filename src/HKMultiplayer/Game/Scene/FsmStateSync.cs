using System;
using System.Collections.Generic;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Util;
using HutongGames.PlayMaker;
using UnityEngine;
using HKMultiplayer.UI;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Objetos de sala con movimiento propio y objetos que se golpean, igual en todos los PCs.
/// <list type="bullet">
/// <item>Ascensores y rejas de arena: cada uno tiene un controlador, el último jugador que lo usó (al principio, el
/// dueño de la sala). Su objeto es el único que se mueve por sí mismo, con su caballero encima; envía su posición 30
/// veces por segundo y cada cambio de estado en el momento en que ocurre, y las copias de los demás los siguen
/// (interpoladas). Las copias no avanzan solas: pasan solo por los estados que llegan, una vez cada uno (si no,
/// estados con efectos fuera del objeto, como el que voltea la palanca al llegar, se harían dos veces). Quien lo usa
/// pasa a ser el controlador y avisa a los demás.</item>
/// <item>Palancas, interruptores y objetos guardables (paredes, puertas): su golpe lo detecta su propia FSM, así que se
/// copia el golpe y toda su cadena hasta volver al reposo. Las órdenes que la copia de una palanca manda a un ascensor
/// no lo mueven: ya lo mueve quien golpeó de verdad.</item>
/// </list>
/// </summary>
internal sealed partial class FsmStateSync {
    private static readonly bool TestMode = HKMultiplayer.Testing.TestDriver.IsEnabled();

    public const MessageType ControllerState = (MessageType) 51;
    public const MessageType Transition = (MessageType) 53;
    public const MessageType Pose = (MessageType) 54;
    public const MessageType Positions = (MessageType) 55;
    public const MessageType Claim = (MessageType) 56;
    public const MessageType Aboard = (MessageType) 57;
    public const MessageType Order = (MessageType) 58;
    public const MessageType Vars = (MessageType) 59;

    /// <summary>Un jugador terminó de leer el diálogo de un encuentro (al que lo controla).</summary>
    public const MessageType ConvoDone = (MessageType) 72;

    /// <summary>Evento con el que el juego avisa de que se cerró un diálogo.</summary>
    private const string ConvoFinish = "CONVO_FINISH";

    /// <summary>Lo más que se espera a que los demás terminen de leer (si alguno no responde, se sigue).</summary>
    private const float ConvoWaitSeconds = 30f;

    /// <summary>Máximo de variables de una FSM que se copian (los ascensores tienen unas pocas).</summary>
    private const int MaxVars = 32;

    // Variables recién leídas de un paquete, antes de saber a qué van (se reutilizan)
    private static readonly int[] ReadInts = new int[MaxVars];
    private static readonly bool[] ReadBools = new bool[MaxVars];

    /// <summary>Cada cuánto envía el controlador la posición y variables de un objeto quieto.</summary>
    private const float PoseInterval = 1f;

    /// <summary>Al entrar en la sala, lo que se espera a oír al controlador de un objeto antes de tomar su control.</summary>
    private const float ClaimGrace = 2.5f;

    /// <summary>
    /// Sin noticias de quien consta como controlador sin haberlo reclamado, lo recupera el dueño de la sala. Quien lo controla
    /// de verdad lo reclama a los <see cref="ClaimGrace"/> y envía cómo está cada <see cref="PoseInterval"/>.
    /// </summary>
    private const float SilentControllerSeconds = 4f;

    /// <summary>Tiempo en un estado para considerar el objeto quieto (o de reposo, para las palancas).</summary>
    private const float StillSeconds = 1f;

    /// <summary>Lo que hace falta haber dejado un estado de la arena para que una cadena que salga de él sea de alguien atrasado.</summary>
    private const float ArenaBehindSeconds = 1.5f;

    /// <summary>
    /// Posiciones por mensaje (12 bytes cada una). El Coliseo tiene más de cien objetos con controlador: cuando un PC
    /// los toma todos a la vez no caben en un mensaje y van en varios.
    /// </summary>
    private const int PositionsPerMessage = 64;

    /// <summary>Partes del nombre de los objetos con golpe propio (palancas, interruptores).</summary>
    private static readonly string[] SwitchNames = { "Lever", "lever", "Switch", "switch", "Button" };

    private const string GateFsm = "BG Control";

    /// <summary>Puertas de la arena de los sueños de jefe (Campeón Fallido...): "DREAM GATE CLOSE" / "DREAM GATE OPEN".</summary>
    private const string DreamGateName = "Dream Gate";

    private const string DreamGateFsm = "Control";

    /// <summary>Las de la segunda fase del Tirano de Almas del sueño ("Dream Gate Phase 2": se cierran con "PHASE 2").</summary>
    private const string DreamGatePhase2Fsm = "Control2";

    /// <summary>
    /// Rejas que se cierran con un jugador dentro: las de batalla y de jefe ("Battle Gate") y las puertas de la arena de
    /// los sueños ("Dream Gate"). Antes las de los sueños no se copiaban: se cerraban solo en el PC de quien empezaba el
    /// combate.
    /// </summary>
    private static bool IsGate(PlayMakerFSM fsm) =>
        fsm.FsmName == GateFsm || (fsm.FsmName == DreamGateFsm || fsm.FsmName == DreamGatePhase2Fsm) && IsDreamGate(fsm.gameObject.name) ||
        fsm.FsmName == ColosseumGateFsm && fsm.gameObject.name == ColosseumGateName;

    /// <summary>
    /// La reja de la izquierda de las arenas del Coliseo (`Colosseum Gate`, FSM `Rise`): se cierra al empezar la prueba.
    /// Era un objeto más de la batalla y no se podía cruzar: quien llegaba tarde se quedaba fuera, en la entrada, y los
    /// enemigos que movía su PC (o el de un caído, cuya cámara lo sigue) se pegaban a la pared persiguiéndolo (issue #8).
    /// Ahora es una reja de batalla: se cruza hacia dentro, no hacia fuera.
    /// </summary>
    private const string ColosseumGateName = "Colosseum Gate";

    private const string ColosseumGateFsm = "Rise";
    private const string ColosseumWallName = "Colosseum Wall";
    private const string ColosseumWallFsm = "Control";
    private const string ColosseumWallBody = "Wall";

    /// <summary>"Dream Gate", "Dream Gate (1)", "Dream Gate Phase 2 (2)"...; no "Dream Gate Set Lock" (no es una puerta).</summary>
    private static bool IsDreamGate(string name) =>
        name == DreamGateName || name.StartsWith(DreamGateName + " (", StringComparison.Ordinal) ||
        name.StartsWith(DreamGateName + " Phase 2", StringComparison.Ordinal);

    /// <summary>
    /// Distancia a la reja (además de su grosor) a la que el caballero ya cruzó del todo: entonces vuelve a ser sólida sin
    /// empujarlo de vuelta.
    /// </summary>
    private const float GateClearance = 0.9f;

    private const string LiftFsm = "Lift Control";

    /// <summary>Lo que manda el ascensor de la Ciudad al bajar sobre el caballero (su detector de debajo): da la vuelta.</summary>
    private const string BonkEvent = "BONK";

    /// <summary>Lo que manda la palanca de llamada al ascensor, tras ponerle en `Call Stop` el piso al que ir.</summary>
    private const string CallEvent = "CALL";

    private const string CallStopVariable = "Call Stop";

    private const string BonkDetectorName = "Hero Bonk Detector";

    private const string QuakeFloorFsm = "quake_floor";
    private const string QuakeFloorSolid = "Solid";
    private const string QuakeFloorTransient = "Transient";

    /// <summary>Cartel para desafiar a un jefe (Señores Mantis) y su estado de reposo.</summary>
    private const string ChallengeFsm = "Challenge Start";

    private const string ChallengeIdle = "Idle 2";

    /// <summary>Aviso que manda el cartel al aceptar el desafío (a los tronos y a la reja de Deepnest).</summary>
    private const string ChallengeEvent = "MLORD CHALLENGE";

    /// <summary>
    /// Objetos con controlador: principio del nombre del objeto y nombre de su FSM. Además de ascensores y rejas, los
    /// controladores de batalla que no son enemigos (los tronos y la batalla de los Señores Mantis: quién acepta el
    /// desafío, cuándo baja la jaula, qué señores salen y la IA que coordina a la pareja; el Coliseo de los Tontos: su
    /// entrada, sus oleadas y las jaulas que sueltan enemigos, algunas con esperas al azar). Así el combate empieza y
    /// avanza igual en todos, y lo que decide al azar lo decide un solo PC.
    /// </summary>
    private static readonly (string Name, string Fsm)[] Targets = {
        // Todos los ascensores, se llamen como se llamen: antes solo los de la Ciudad de las Lágrimas ("Ruins Lift"), y
        // el de Bocasucia a la Cumbre de Cristal ("Mines Exit Lift") se movía solo en el PC de quien lo usaba
        ("", LiftFsm),
        ("Battle Gate", GateFsm),
        (DreamGateName, DreamGateFsm),
        (DreamGateName, DreamGatePhase2Fsm),
        ("Mantis Lord Throne", "Mantis Throne Main"),
        ("Mantis Lord Throne", "Mantis Throne Sub"),
        ("Mantis Battle", "Battle Control"),
        ("Battle Main", "Start"),
        ("Battle Sub", "Start"),
        ("Colosseum Manager", "Manager"),
        ("Colosseum Manager", "Battle Control"),
        ("Colosseum Cage", "Spawn"),
        ("Colosseum Cage Zote", "Control"),
        (ColosseumGateName, ColosseumGateFsm),
        // El techo y las paredes que se mueven en las pruebas del Coliseo (`Colosseum Wall C`, `L` y `R`): los mueve el
        // combate con avisos solo a ellos, y quien entraba a mitad (por la reja o al volver tras morir) saltaba a la oleada
        // de ahora sin el aviso: allí el techo seguía arriba y su caballero lo atravesaba, y los enemigos que movía su PC
        // pasaban por donde el otro tenía techo (issue #35). Ahora siguen al PC que los lleva, con su posición
        (ColosseumWallName, ColosseumWallFsm),
        ("Hornet Outskirts Battle Encounter", "Encounter"),
        // La Radiancia: la desafía uno en su cartel y su presentación (y la Radiancia, que enciende) va en todos
        ("Boss Control", "Control"),
        // El tranvía (`Room_Tram`, `Room_Tram_RG`): quien pulsa la consola lo controla y el viaje (sacudida, fondo,
        // fundido y llegada) va en todos los que están dentro. En la copia la suma de la estación no se hace (llega por el
        // progreso compartido) y su llegada (`TRAM ARRIVE`) hace que la puerta lea la estación nueva. Antes quien pulsaba
        // viajaba solo y el otro salía por la puerta a la estación vieja
        ("Tram Control", "Control"),
        // El tranvía de las estaciones (`Crossroads_46/46b`, `Abyss_03/03_b/03_c`): llega con el CALL TRAM del llamador de
        // un PC; quien llama lo controla. Antes en el otro PC se quedaba lejos (`Away`) y el compañero no podía subir
        ("Tram Main", "Tram Control"),
        // El ascensor de luz del Palacio Blanco (`White_Palace_01`, `_03_hub`, `_09`): sube al pisarlo el caballero local y
        // no es `Lift Control`; cada uno usaba el suyo y el compañero subía flotando
        ("White Palace Lift", "Control"),
        // Plataformas con esperas al azar que mueve un controlador ya compartido: las del Coliseo (`Expand Pause`, `Slow
        // Rand`) y las de la Radiancia (`Pre Vanish`, de 2 a 3 s). Cada PC esperaba distinto y el compañero parecía estar
        // en el aire o caer
        ("Colosseum Platform", "Control"),
        ("Radiant Plat", "radiant_plat"),
        // Los pinchos del suelo del Coliseo: suben con EXPAND tras 2 s de aviso (`Antic`) y solo atienden RETRACT ya
        // arriba (`Expand`). En el PC que copiaba el combate, un RETRACT que llegaba durante el aviso (con el juego en pausa,
        // que para la espera, o con los avisos desfasados) se perdía y los pinchos se quedaban arriba para siempre: el
        // invitado no podía seguir la prueba (issue #14). Ahora siguen los estados del PC que los lleva
        ("Colosseum Spike", "Control"),
        // El orbe falso del Maestro de Almas (`Ruins1_24`): al cogerlo, un caballero falso lo levanta, el jefe vuelve,
        // rompe la ventana y el suelo (`MAGE WINDOW BREAK`, `break_ground`) y empieza la segunda fase. Todo eso iba solo en
        // el PC de quien lo cogía: los demás no veían nada y se quedaban arriba, sobre un suelo que allí seguía entero,
        // mientras la segunda fase iba abajo
        ("Quake Fake", "FSM"),
        ("Knight Get Quake Fake", "Get Quake"),
        // Cloth, que ayuda contra el Señor Traidor (`Fungus3_23_boss`): entra cuando el maniquí de mantis la llama y
        // persigue y golpea al jefe con su propia lógica. El aviso lo manda el maniquí, que solo tiene lógica en el PC que
        // lo mueve: en los demás se quedaba quieta en la entrada todo el combate
        ("Cloth Fighter", "Control"),
        // La guadaña de Galien (ver EnemyWeapons). En su sala la seguía la arena porque el fantasma del guerrero manda
        // READY a todos al empezar (ver AddBattleListeners); en el Panteón (`GG_Ghost_Galien`) no hay fantasma, nadie la
        // seguía y su `Attack` corría en cada PC tras su propio caballero: cada jugador veía una guadaña distinta
        ("Galien Hammer", "Control")
    };

    /// <summary>
    /// Encuentros con diálogo antes del combate (Hornet en los Bordes del Reino): los empieza quien entra en su zona,
    /// los dos lo ven (diálogos incluidos, con su caballero quieto mientras) y no siguen hasta que todos los de la sala
    /// terminan de leer. Si no, el combate empezaba mientras el otro leía y quedaba la Hornet que habla en su PC.
    /// </summary>
    private static readonly (string Name, string Fsm)[] Encounters = {
        ("Hornet Outskirts Battle Encounter", "Encounter"),
        // Los guerreros soñadores (Gorb, Anciano Hu, Galien, Markoth, Marmu, Sin Ojos, Xero): su fantasma empieza el
        // combate encendiendo la carpeta del guerrero (ActivateAllChildren de una variable que se busca al empezar, que
        // HasBattleDialogue no ve). Sin compartirlo, el combate solo empezaba en el PC del que lo golpeó con el aguijón
        // onírico, y si el guerrero lo movía otro PC no aparecía nunca
        ("Ghost Warrior NPC", "Conversation Control"),
        // La puerta del Huevo Negro (`Room_temple`): con los tres soñadores, la abre quien entra en su zona (temblor,
        // rotura y rugido). En los demás PCs el dato abierta llegaba y la puerta pasaba a abierta de golpe, sin la escena.
        // Es un encuentro y no un objeto con controlador: así la empieza el PC de quien entra, sea o no el dueño de la sala
        ("Final Boss Door", "Control"),
        // La presentación del Hollow Knight (`Room_Final_Boss_Core`) cuando ya se soltó otra vez (`unchainedHollowKnight`):
        // sin cadenas, el combate empieza cuando un caballero entra en su zona (`Revisit` → ENTER), que su FSM solo ve con
        // el caballero de su PC. Empezaba solo en el PC de quien entraba; si no era quien movía al jefe, allí seguía
        // apagado y en su pantalla desaparecía tras el rugido. La primera vez (cadenas rotas) la lleva igual quien la tiene
        ("Boss Control", "Battle Start"),
        // El cuerpo del Hollow Knight vencido (`Room_Final_Boss_Core`): el final empieza cuando un jugador lo absorbe con
        // el foco. Solo lo veía ese jugador; los demás, con el cuerpo quieto, pasaban de golpe a la cinemática del final
        ("Boss Corpse", "Corpse")
    };

    /// <summary>
    /// Encuentros que solo empieza su zona (o el caballero de este PC): sus demás avisos propios (esperas, comprobaciones de
    /// a qué distancia está el caballero) no son usarlos. El cuerpo del Hollow Knight mira en cada frame si el caballero
    /// se aleja; con la regla general, cada PC con el suyo lejos se habría quedado el control a cada momento.
    /// </summary>
    private static readonly string[] ZoneOnlyEncounters = { "Final Boss Door", "Boss Corpse", "Boss Control" };

    /// <summary>
    /// FSM de las partes de un encuentro que solo reaccionan al caballero de su PC: el cartel de hablar y el golpe del
    /// aguijón onírico del fantasma de un guerrero soñador. Su aviso al encuentro es usarlo (ver <c>OnEvent</c>).
    /// </summary>
    private static readonly HashSet<string> LocalUseFsms = new() { "npc_control", "ghost_npc_dreamnail" };

    /// <summary>
    /// Armas que son un objeto de la sala aparte de su enemigo (principio del nombre del arma, nombre del enemigo): la
    /// guadaña de Galien (`Galien Hammer`, hermana de `Ghost Warrior Galien`). Su `Control` lo sigue la arena del guerrero
    /// (como un controlador de batalla) y su `Attack` persigue al caballero con física cuando Galien se lo pide. Antes el
    /// control de la guadaña y Galien acababan en PCs distintos, y en cada PC su `Attack` la movía hacia su propio
    /// caballero mientras llegaba la posición del otro: la guadaña saltaba y sus ataques no coincidían (issue #8). Ahora la
    /// lleva siempre el PC que mueve al enemigo; en los demás solo sigue su posición y sus estados.
    /// </summary>
    private static readonly (string Weapon, string Enemy)[] EnemyWeapons = { ("Galien Hammer", "Ghost Warrior Galien") };

    private static string WeaponOwner(GameObject owner) {
        if (owner == null) {
            return null;
        }

        foreach (var (weapon, enemy) in EnemyWeapons) {
            if (owner.name.StartsWith(weapon, StringComparison.Ordinal)) {
                return enemy;
            }
        }

        return null;
    }

    /// <summary>
    /// El arma de un enemigo va con quien lo mueve: ese PC la controla y su ataque corre allí; en los demás su ataque se
    /// apaga (sigue la posición que llega) y no se le reenvían los avisos del enemigo (ver <see cref="EnemyWeapons"/>).
    /// </summary>
    private void UpdateWeapon(Tracked item) {
        var here = EnemySync.MovesHere(item.FollowsEnemy);
        if (here == true && item.Controller != _session.LocalId) {
            TakeControl(item, $"este PC mueve a {item.FollowsEnemy}");
        }

        var runs = here ?? IsController(item);
        FollowWeaponAttack(item);
        foreach (var other in item.Fsm.GetComponents<PlayMakerFSM>()) {
            if (other == item.Fsm || other.enabled == runs) {
                continue;
            }

            other.enabled = runs;
            if (!runs) {
                // Lo que llevaba de su persecución no debe seguir moviéndola: aquí la mueve la posición recibida
                var body = other.GetComponent<Rigidbody2D>();
                if (body != null) {
                    body.velocity = Vector2.zero;
                }
            } else if (here == true) {
                ResumeWeaponAttack(item, other);
            }

            Log.Info($"{other.gameObject.name}/{other.FsmName}: {(runs ? "corre en este PC (mueve a " : "parado aquí (lo lleva quien mueve a ")}{item.FollowsEnemy})");
        }
    }

    /// <summary>
    /// El enemigo pide el ataque del arma una sola vez, al empezar (Galien: `HAMMER ATTACK` desde su estado `Attack`). Si
    /// el arma pasa a este PC con el combate ya en marcha (su `Control` girando), su `Attack` vuelve a encenderse en
    /// reposo y se quedaba quieta para siempre: sigue persiguiendo desde `Chase`, con el enemigo que busca al empezar.
    /// </summary>
    private static void ResumeWeaponAttack(Tracked item, PlayMakerFSM attack) {
        if (attack.FsmName != WeaponAttackFsm || item.Fsm.ActiveStateName is not ("Start Spin" or "Spinning" or "Decel")) {
            return;
        }

        var enemy = GameObject.Find(item.FollowsEnemy);
        var variable = attack.FsmVariables.FindFsmGameObject(item.FollowsEnemy);
        if (enemy == null || variable == null || attack.Fsm.GetState(WeaponChaseState) == null) {
            return;
        }

        variable.Value = enemy;
        SetWeaponSelf(attack, attack.gameObject);
        attack.SetState(WeaponChaseState);
        Log.Info($"{attack.gameObject.name}/{attack.FsmName}: sigue persiguiendo en este PC desde {WeaponChaseState}");
    }

    private const string WeaponAttackFsm = "Attack";
    private const string WeaponChaseState = "Chase";

    private static bool IsZoneOnly(Fsm fsm) {
        var name = fsm.GameObject != null ? fsm.GameObject.name : null;
        return name != null && Array.Exists(ZoneOnlyEncounters, prefix => name.StartsWith(prefix, StringComparison.Ordinal));
    }

    private sealed class Tracked {
        public uint Id;
        public PlayMakerFSM Fsm;

        /// <summary>
        /// Su lógica con la que está apuntado (ver <see cref="Rekey"/>): una FSM hecha de una plantilla cambia de lógica al
        /// encenderse su objeto por primera vez.
        /// </summary>
        public Fsm Key;
        public string LastState;
        public float LastStateTime;
        public bool CopyTransitions;

        // Palancas y guardables
        public string RestState;
        public bool LocalChain;
        public float RemoteChainUntil;

        /// <summary>Peaje que está usando el caballero de este PC (desde que pulsa hasta que contesta).</summary>
        public bool TollInUse;

        /// <summary>Ya le llegó algún estado de otro PC (si no, lo que haga es de la lógica de este).</summary>
        public bool GotRemote;

        // Ascensores y rejas: 0 = aún sin controlador conocido (manda el dueño de la sala)
        public ushort Controller;
        public float NextPose;
        public readonly SnapshotBuffer Positions = new();
        public float LastSentX = float.NaN;
        public float LastSentY = float.NaN;
        public uint LastSentTick;

        /// <summary>
        /// Lo que se mueve, si no es el propio objeto: el hijo `Wall` de las paredes y el techo móviles del Coliseo (su
        /// objeto tiembla en el sitio). Va en coordenadas locales, así el temblor de cada PC no se suma.
        /// </summary>
        public Transform Body;

        /// <summary>Quien mueve <see cref="Body"/> cuando la lleva otro PC: con la física, para que empuje al caballero.</summary>
        public SweptWall Swept;

        /// <summary>Controlador de la prueba del Coliseo que enciende las paredes (ver <see cref="UpdateColosseumWall"/>).</summary>
        public PlayMakerFSM Trial;

        /// <summary>Caja de <see cref="Body"/> y hacia dónde queda la arena (1 derecha, -1 izquierda, 0 el techo).</summary>
        public BoxCollider2D WallBox;

        public int WallInside;

        // Quién va subido (ascensores): la orden de moverlo la ejecuta alguien que vaya encima
        public Collider2D Platform;
        public bool LocalAboard;
        public readonly List<ushort> RemoteRiders = new();

        // Variables de la FSM ya enviadas (piso actual, siguiente...), para enviar solo cuando cambian
        public readonly int[] SentInts = new int[MaxVars];
        public readonly bool[] SentBools = new bool[MaxVars];
        public bool VarsSent;

        // Las últimas variables que mandó otro PC con su cadena (en las batallas, antes de cada paso), y de quién: quien
        // entra en la cadena desde otro estado las toma antes del paso, aunque aquí no se le acepten como controlador
        public readonly int[] ChainInts = new int[MaxVars];
        public readonly bool[] ChainBools = new bool[MaxVars];
        public int ChainIntCount = -1;
        public int ChainBoolCount;
        public ushort ChainVarsFrom;

        // La copia sigue al controlador solo cuando ya terminó de iniciarse (si no, se saltaría su preparación)
        public bool Ready;

        // Cambio de estado propio retenido por ser copia; si este PC toma el control en ese estado, se hace entonces
        public string HeldFrom;
        public string HeldTo;

        // Ascensores de la ciudad: sus pisos y el piso actual, para no mandarlo nunca fuera de su recorrido
        public RuinsLift Lift;
        public FsmInt CurrentPosition;

        // Ascensores de la ciudad: su detector de debajo, y hasta dónde baja la copia mientras el caballero de este PC está
        // debajo (ver HoldLiftOverHero)
        public Collider2D BonkDetector;
        public bool BonkSearched;
        public float? BonkHoldY;

        // Cómo se mueve aquí el ascensor (ver RideHeight): altura del frame anterior, velocidad y cuándo se movió por
        // última vez
        public float MotionY = float.NaN;
        public float MotionVy;
        public float MovedAt = -100f;

        // Su velocidad en el último viaje (sigue valiendo un rato tras pararse aquí)
        public float RideSpeed = 10f;
        public float BonkOrderAt = -100f;

        // Rejas de batalla y de jefes: cerradas por otro, se dejan cruzar hacia dentro pero no hacia fuera
        public BoxCollider2D Gate;
        public int InsideSign;
        public bool Passing;

        /// <summary>Pared solo para los enemigos mientras el caballero de este PC cruza la reja (ver <c>RestoreGate</c>).</summary>
        public GameObject EnemyBlocker;

        /// <summary>Tapa de la ranura del suelo de la reja mientras el caballero de este PC la cruza (ver <c>AddSlotPlug</c>).</summary>
        public GameObject SlotPlug;

        /// <summary>Pared invisible que la batalla activa por fuera de la reja, abierta mientras se cruza (ver <c>OpenOuterWall</c>).</summary>
        public BattleWall OuterWall;

        /// <summary>Cuándo se vuelve a buscar <see cref="OuterWall"/> (la batalla puede activarla después de cerrar la reja).</summary>
        public float OuterWallRetryAt;

        public float PlugRetryAt;
        public bool PlugFailLogged;

        /// <summary>Cuándo volver a buscar el centro de la arena de la reja (ver <see cref="ArenaCenter"/>).</summary>
        public float ArenaRetryAt;

        /// <summary>Cuándo se vio cerrada en este PC (-1 si está abierta): da un margen a que aparezca el jefe (ver <see cref="ArenaCenter"/>).</summary>
        public float ClosedSeenAt = -1f;

        // Se vio abierta (ya iniciada): solo entonces su cierre es de una batalla. Las que empiezan cerradas lo siguen
        public bool GateWasOpen;

        // Controlador de batalla (o lo que mueve con sus avisos): quien entra tarde se pone en su estado
        public bool Battle;

        /// <summary>Estados a los que llega sin el aviso del desafío (ver <see cref="AfterChallenge"/>); se calculan al usarlos.</summary>
        public HashSet<string> BeforeChallenge;

        // Combate de jefe que su zona quiso empezar sin estar todos dentro: el aviso, para darlo cuando entren
        public string PendingStart;

        /// <summary>Estado en el que estaba al retener el comienzo (si cambia, el combate ya empezó por otro lado).</summary>
        public string PendingFrom;
        public Collider2D Zone;

        /// <summary>
        /// Zona fina (una línea que se cruza, como la del Campeón Fallido): lado de la arena según hacia dónde iba el
        /// caballero al cruzarla (1 o -1; 0 si la zona no es fina).
        /// </summary>
        public sbyte ZoneSide;

        public float NextWaitNotice;

        // Encuentro con diálogo: quién terminó de leer el de ahora (el controlador espera a todos)
        public bool Encounter;
        public bool LocalConvoDone;

        /// <summary>Estado llegado de otro PC con la FSM apagada o sin empezar: se pone en cuanto esté en marcha.</summary>
        public string PendingRemoteState;

        /// <summary>Estados por los que pasó sola la copia desde el último paso recibido de la cadena de otro PC.</summary>
        public HashSet<string> SelfVisited;

        /// <summary>
        /// Arena de oleadas que se copia por cadena ("Battle Control"): cuándo dejó este PC cada estado. Una cadena de otro
        /// PC que arranca de uno ya dejado hace rato es de alguien que va por detrás (ver <see cref="IsBehind"/>).
        /// </summary>
        public Dictionary<string, float> ArenaLeftAt;

        /// <summary>Último estado visto de la arena (para apuntar cuándo se deja).</summary>
        public string ArenaSeen;

        /// <summary>
        /// Acciones del estado en que entró sola la copia a mitad de la cadena de otro PC que eran para quien lo usa allí
        /// (su caballero, el cuadro de diálogo): apagadas mientras siga en ese estado.
        /// </summary>
        public List<FsmStateAction> SelfMuted;

        /// <summary>Bloqueos de este jugador que puso aquí su lógica y aún no quitó (ver <see cref="NoteHeroLocks"/>).</summary>
        public List<string> HeroLocks;

        /// <summary>Cuándo lo reclamó su controlador (este PC u otro) por última vez: para desempatar dos cruzadas.</summary>
        public float ClaimedAt = -100f;

        /// <summary>
        /// Si el controlador que se conoce salió de una reclamación (de este PC o recibida) y no solo de que llegaran sus
        /// estados (<see cref="AcceptFrom"/>, que da por controlador al que envía mientras no haya otro).
        /// </summary>
        public bool ControllerClaimed;

        /// <summary>Cuándo llegó lo último de quien lo controla.</summary>
        public float HeardAt;

        /// <summary>
        /// En una copia: el estado de diálogo que este jugador ya cerró (su CONVO_FINISH se avisó al controlador y no se
        /// atendió aquí). Si el controlador se va antes de seguir, este PC lo es y sigue desde ahí.
        /// </summary>
        public string ConvoClosedIn;
        public readonly HashSet<ushort> ConvoDone = new();
        public bool WaitingConvo;
        public float WaitingSince;

        /// <summary>Arma de un enemigo: el nombre de ese enemigo (ver <see cref="EnemyWeapons"/>); null si no lo es.</summary>
        public string FollowsEnemy;
    }

    private readonly List<Tracked> _tracked = new();
    private readonly Dictionary<uint, Tracked> _byId = new();
    private readonly Dictionary<Fsm, Tracked> _byFsm = new();
    private readonly MessageHandler _onState;
    private readonly MessageHandler _onTransition;
    private readonly MessageHandler _onPose;
    private readonly MessageHandler _onPositions;
    private readonly MessageHandler _onClaim;
    private readonly MessageHandler _onAboard;
    private readonly MessageHandler _onOrderMessage;
    private readonly MessageHandler _onVars;
    private readonly MessageHandler _onConvoDone;
    private readonly PlayerSync.RideAdjust _rideHeight;
    private uint _lastPositionTick;
    private PlayerSnapshot _incoming;
    private GameSession _session;
    private PlayerSync _players;
    private string _scene = string.Empty;
    private ushort _sceneHash;
    private float _rescanAt;
    private int _seenLoads;
    private float _loadRescanAt;
    private float _scannedAt;
    private PlayMakerFSM _activeDreamDialogue;

    private static FsmStateSync _active;
    private static bool _hooked;

    /// <summary>Objeto al que se está poniendo un estado llegado de otro PC (null si ninguno).</summary>
    private static Tracked _applying;

    /// <summary>Si ahora mismo se está poniendo un estado llegado de otro PC (lo que provoque no es de este PC).</summary>
    public static bool IsApplyingRemote => _applying != null;

    /// <summary>
    /// Si la FSM es de un objeto con controlador: sus estados llegan a todos los PCs, así que sus órdenes a un enemigo
    /// ya se dan en el PC que lo mueve (no hay que reenviárselas).
    /// </summary>
    public static bool IsSharedController(Fsm fsm) =>
        _active != null && fsm != null && _active._byFsm.TryGetValue(fsm, out var item) && !item.CopyTransitions;

    /// <summary>
    /// Si el objeto (o algo de lo que cuelga) es la copia de un objeto compartido que mueve otro PC: lo que golpea ya lo
    /// golpeó el original allí (Cloth contra el Señor Traidor).
    /// </summary>
    public static bool IsRemoteCopy(GameObject source) {
        var sync = _active;
        if (sync == null || source == null) {
            return false;
        }

        for (var t = source.transform; t != null; t = t.parent) {
            foreach (var fsm in t.GetComponents<PlayMakerFSM>()) {
                if (sync._byFsm.TryGetValue(fsm.Fsm, out var item) && !item.CopyTransitions && !sync.IsController(item)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Si el directo de un guardable (su golpe y su animación) lo lleva la copia de su cadena, y si ahora mismo va a
    /// mitad de una (propia o llegada de otro PC: <paramref name="remote"/>). Mientras, nadie más debe moverle el estado.
    /// </summary>
    public static bool CopiesChain(PlayMakerFSM fsm, out bool busy, out bool remote) {
        busy = false;
        remote = false;
        if (_active == null || fsm == null || !_active._byFsm.TryGetValue(fsm.Fsm, out var item) || !item.CopyTransitions) {
            return false;
        }

        remote = Time.unscaledTime < item.RemoteChainUntil;
        busy = remote || item.LocalChain || item.Fsm.ActiveStateName != item.RestState;
        return true;
    }

    /// <summary>
    /// Se está poniendo un guardable en su estado de "ya activado" por lo que llegó de otro PC (lo que ve quien entra):
    /// no es un golpe de este PC y no se copia a los demás.
    /// </summary>
    internal static bool ApplyingSavedState;

    /// <summary>El primer cambio de estado al aplicar uno de otro PC es el pedido; los que encadene, se retienen.</summary>
    private static bool _requested;

    /// <summary>Se ejecuta una orden o un cambio retenido en este PC, que ya es el controlador: pasa sin más.</summary>
    private static bool _executing;

    /// <summary>Cambio de estado pendiente de una FSM (privado en PlayMaker): se anula al retener un cambio.</summary>
    private static readonly System.Reflection.FieldInfo SwitchToStateField =
        typeof(Fsm).GetField("switchToState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    static FsmStateSync() {
        MessageRoutes.Register(Positions, Route.SameScene, reliable: false);
        MessageRoutes.Register(ControllerState, Route.SameScene, reliable: true);
        MessageRoutes.Register(Transition, Route.SameScene, reliable: true);
        MessageRoutes.Register(Pose, Route.SameScene, reliable: true);
        MessageRoutes.Register(Claim, Route.SameScene, reliable: true);
        MessageRoutes.Register(Aboard, Route.SameScene, reliable: true);
        MessageRoutes.Register(Order, Route.SameScene, reliable: true);
        MessageRoutes.Register(Vars, Route.SameScene, reliable: true);
        MessageRoutes.Register(ConvoDone, Route.SameScene, reliable: true);
        MessageRoutes.Register(WeaponHit, Route.SameScene, reliable: true);
    }

    public FsmStateSync() {
        _onState = OnControllerState;
        _onTransition = OnTransition;
        _onPose = OnPose;
        _onPositions = OnPositions;
        _onClaim = OnClaim;
        _onAboard = OnAboard;
        _onOrderMessage = OnOrderMessage;
        _onVars = OnVars;
        _onConvoDone = OnConvoDone;
        _onLeft = OnPlayerLeft;
        _onPlayerScene = OnPlayerScene;
        _rideHeight = RideHeight;
    }

    private readonly Action<SessionPlayer> _onLeft;
    private readonly Action<SessionPlayer> _onPlayerScene;

    /// <summary>
    /// Un jugador salió de la sala o volvió a cargarla: lo que controlaba queda libre y lo toma el dueño de la sala. Si se
    /// iba y volvía antes de <see cref="ClaimGrace"/> (muere y reaparece en la misma sala), aquí seguía constando como el
    /// controlador, y él, recién cargado, creía que lo era otro: nadie avanzaba el objeto. Nosk alado no empezaba la pelea.
    /// </summary>
    private void OnPlayerScene(SessionPlayer player) {
        if (!player.IsLocal) {
            OnPlayerLeft(player);
        }
    }

    /// <summary>
    /// Un jugador se fue: lo que controlaba queda sin controlador en todos los PCs. El servidor reutiliza los números: un
    /// jugador nuevo con el número del que se fue heredaba el control de sus objetos sin saberlo (nadie enviaba).
    /// </summary>
    private void OnPlayerLeft(SessionPlayer player) {
        foreach (var item in _tracked) {
            if (item.Controller == player.Id) {
                item.Controller = 0;
                item.ControllerClaimed = false;
                item.Positions.Clear();
            }
        }
    }

    public void Attach(GameSession session, PlayerSync players) {
        _session = session;
        _players = players;
        session.On(ControllerState, _onState);
        session.On(Transition, _onTransition);
        session.On(Pose, _onPose);
        session.On(Positions, _onPositions);
        session.On(Claim, _onClaim);
        session.On(Aboard, _onAboard);
        session.On(Order, _onOrderMessage);
        session.On(Vars, _onVars);
        session.On(ConvoDone, _onConvoDone);
        session.On(WeaponHit, OnWeaponHit);
        session.PlayerLeft += _onLeft;
        session.PlayerSceneChanged += _onPlayerScene;
        players.Ride = _rideHeight;
        _active = this;
        InstallHooks();
        Clear();
    }

    public void Detach() {
        if (_session != null) {
            _session.On(ControllerState, null);
            _session.On(Transition, null);
            _session.On(Pose, null);
            _session.On(Positions, null);
            _session.On(Claim, null);
            _session.On(Aboard, null);
            _session.On(Order, null);
            _session.On(Vars, null);
            _session.On(ConvoDone, null);
            _session.On(WeaponHit, null);
            _session.PlayerLeft -= _onLeft;
            _session.PlayerSceneChanged -= _onPlayerScene;
        }

        if (_players != null && _players.Ride == _rideHeight) {
            _players.Ride = null;
        }

        // Las rejas que se dejaban cruzar vuelven a frenar
        foreach (var item in _tracked) {
            if (item.Gate != null) {
                RestoreGate(item);
            } else if (item.WallBox != null) {
                RestoreWall(item);
            }
        }

        _session = null;
        _players = null;
        if (_active == this) {
            _active = null;
        }

        Clear();
    }

    private void Clear() {
        foreach (var item in _tracked) {
            UnmuteSelfStep(item);
        }

        _tracked.Clear();
        _battleWalls.Clear();
        _byId.Clear();
        _byFsm.Clear();
        ClearWeaponHits();
        _activeDreamDialogue = null;
        _scene = string.Empty;
        _sceneHash = 0;
    }

    // =====================================================================================================
    // Controlador de ascensores y rejas
    // =====================================================================================================

    /// <summary>Si este PC mueve el objeto: es su controlador, o no hay uno presente en la sala y aquí manda la sala.</summary>
    private bool IsController(Tracked item) {
        if (item.Controller == _session.LocalId) {
            return true;
        }

        return !ControllerPresent(item) && _session.IsLocalSceneOwner;
    }

    private bool ControllerPresent(Tracked item) {
        if (item.Controller == 0) {
            return false;
        }

        foreach (var player in _session.Players) {
            if (player.Id == item.Controller) {
                return player.Scene == _scene;
            }
        }

        return false;
    }

    /// <summary>Este jugador usa el objeto: pasa a controlarlo (su caballero va encima) y se avisa a los demás.</summary>
    /// <summary>Dos reclamaciones con menos de esto entre ellas se consideran cruzadas.</summary>
    private const float ClaimCrossSeconds = 1f;

    private void TakeControl(Tracked item, string reason) {
        if (item.Controller == _session.LocalId) {
            return;
        }

        Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: lo controla este PC (antes {item.Controller}; {reason})");
        var previous = item.Controller;
        var previousClaimed = item.ControllerClaimed;
        item.Controller = _session.LocalId;
        item.ControllerClaimed = true;
        item.ClaimedAt = Time.unscaledTime;
        item.Positions.Clear();
        if (_session.CanSend) {
            var writer = _session.Begin(Claim);
            writer.WriteUShort(_sceneHash);
            writer.WriteUInt(item.Id);
            // Quién creía este PC que lo controlaba, y si lo sabía por su reclamación: así los demás saben si esta se
            // cruzó con otra
            writer.WriteUShort(previous);
            writer.WriteBool(previousClaimed);
            _session.End();
        }
    }

    private void OnClaim(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var previous = reader.ReadUShort();
        var previousClaimed = reader.ReadBool();
        if (sceneHash == _sceneHash && _byId.TryGetValue(id, out var item)) {
            // Dos reclamaciones cruzadas (la automática del dueño de la sala con la de un invitado que lo usó, o dos al
            // irse el controlador): gana el número menor en todos los PCs. Antes cada uno se quedaba con la del otro, los
            // dos retenían y nadie enviaba (un ascensor o una oleada del Coliseo se quedaban parados). Vale también en un
            // tercero que solo las recibe: antes se quedaba con la última que le llegaba y descartaba los estados del que
            // de verdad lo controlaba (el ascensor, el Coliseo o los Señores Mantis, parados solo para él). Solo es cruzada
            // si quien reclama no sabía de la otra (creía que lo controlaba otro): si ya la conocía, va después y gana
            // ella. Si no, el que la hizo después de recibir la otra se quedaba con el control solo en su PC.
            // Conocerla es haber recibido su reclamación: creer que lo controlaba solo porque llegaban sus estados no cuenta.
            // Al entrar juntos en los Señores Mantis de un Panteón, los dos reclamaban los tronos a la vez con MLORD CHALLENGE;
            // el invitado creía que ya los movía el dueño (le llegaban sus estados) y su reclamación pasaba por posterior:
            // el dueño cedía al invitado y el invitado al dueño, nadie los movía y las Mantis no salían nunca
            var now = Time.unscaledTime;
            var knewIt = previous == item.Controller && previousClaimed;
            if (!knewIt && item.Controller != 0 && item.Controller != from.Id &&
                item.Controller < from.Id && now - item.ClaimedAt < ClaimCrossSeconds) {
                var keeper = item.Controller == _session.LocalId ? "este PC" : item.Controller.ToString();
                Log.Info($"{NameOf(item)}: {from.Id} también lo reclamó; se queda {keeper}");
                return;
            }

            Log.Info($"{NameOf(item)}: lo controla {from.Id}");
            item.Controller = from.Id;
            item.ControllerClaimed = true;
            item.ClaimedAt = now;
            item.Positions.Clear();
        }
    }

    /// <summary>"objeto/FSM" para el registro; el objeto puede estar ya destruido (la reclamación llega igual).</summary>
    private static string NameOf(Tracked item) =>
        item.Fsm != null ? $"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}" : $"(destruido {item.Id:x8})";

    /// <summary>Lo que envía otro jugador sobre un objeto solo vale si es quien lo controla (o si aún no se sabe).</summary>
    private bool AcceptFrom(Tracked item, SessionPlayer from) {
        if (IsController(item) && item.Controller == _session.LocalId) {
            return false;
        }

        if (item.Controller == 0 || !ControllerPresent(item)) {
            item.Controller = from.Id;
            item.ControllerClaimed = false;
        }

        if (item.Controller != from.Id) {
            return false;
        }

        item.HeardAt = Time.unscaledTime;
        return true;
    }

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    public void Update(string scene) {
        if (_session == null) {
            return;
        }

        if (scene != _scene) {
            Clear();
            _scene = scene;
            _sceneHash = PlayerSnapshot.HashScene(scene);
            if (scene.Length == 0) {
                return;
            }

            Scan();
            _scannedAt = Time.unscaledTime;
            _rescanAt = Time.unscaledTime + 1.5f + SceneLoads.MoversTurn;
            return;
        }

        if (scene.Length == 0) {
            return;
        }

        CheckInterruptedDreamDialogue();

        if (_rescanAt > 0f && Time.unscaledTime >= _rescanAt) {
            _rescanAt = 0f;
            Scan();
        }

        // Una parte de la sala cargada aparte después (la del jefe; en un PC lento tarda más que el repaso de arriba)
        if (SceneLoads.ShouldRescan(ref _seenLoads, ref _loadRescanAt, SceneLoads.MoversTurn)) {
            Scan();
        }

        var now = Time.unscaledTime;
        var anyControlled = false;
        for (var i = 0; i < _tracked.Count; i++) {
            var item = _tracked[i];
            if (item.Fsm == null) {
                continue;
            }

            Rekey(item);
            if (item.PendingRemoteState != null && item.Fsm.Fsm.Started && item.Fsm.isActiveAndEnabled) {
                var pending = item.PendingRemoteState;
                item.PendingRemoteState = null;
                ApplyRemoteState(item, pending);
            }

            var state = item.Fsm.ActiveStateName;
            if (item.ArenaLeftAt != null && state != item.ArenaSeen) {
                if (!string.IsNullOrEmpty(item.ArenaSeen)) {
                    item.ArenaLeftAt[item.ArenaSeen] = now;
                }

                item.ArenaSeen = state;
            }

            if (state != item.LastState) {
                item.LastState = state;
                item.LastStateTime = now;
            } else if (item.CopyTransitions && now - item.LastStateTime >= StillSeconds) {
                // Quieto: ese es su reposo y la cadena (si la había) terminó
                item.RestState = state;
                item.LocalChain = false;
            }

            if (item.WaitingConvo && (now - item.WaitingSince > ConvoWaitSeconds || AllConvoDone(item))) {
                ReleaseConvo(item);
            }

            UpdatePendingStart(item, now);

            if (item.CopyTransitions) {
                // La cadena de otro PC se cortó a medias (se fue de la sala): sigue sola desde donde quedó
                if (item.HeldTo != null && now >= item.RemoteChainUntil) {
                    ReplayHeld(item);
                }

                continue;
            }

            if (!item.Ready && now - item.LastStateTime >= StillSeconds) {
                item.Ready = true;
            }

            UpdateAboard(item);
            if (item.Gate != null) {
                UpdateGatePassage(item);
            }

            if (item.Body != null) {
                UpdateColosseumWall(item);
            }

            if (item.FollowsEnemy != null) {
                UpdateWeapon(item);
            }

            // Quien vuelve a cargar la sala se cree su dueño hasta que le llega el cambio, y el estado que envía entonces lo deja
            // aquí como controlador; después ya no lo mueve, y cada uno esperaba al otro (Nosk alado no empezaba)
            if (!item.ControllerClaimed && item.Controller != 0 && item.Controller != _session.LocalId && _session.IsLocalSceneOwner &&
                now - Mathf.Max(item.HeardAt, _scannedAt) >= SilentControllerSeconds) {
                Log.Info($"{NameOf(item)}: {item.Controller} constaba como quien lo controla, pero no lo reclamó ni envía nada");
                item.Controller = 0;
            }

            if (IsController(item)) {
                item.Swept?.Release();

                // Lo mueve este PC porque el controlador se fue (o nadie lo había usado): pasa a serlo de verdad. Así,
                // si vuelve (p. ej. tras morir), no manda con lo que cargó su sala; antes se espera un poco por si ya
                // hay quien lo controle aquí (al entrar, su pose llega en un segundo)
                if (item.Controller != _session.LocalId && now - _scannedAt >= ClaimGrace) {
                    TakeControl(item, "no está quien lo controlaba");
                }

                // Este jugador ya había cerrado el diálogo en el que se quedó: antes se perdía (en la copia no se atiende
                // y el nuevo controlador no tenía nada retenido) y el encuentro se quedaba en el diálogo sin control
                if (item.ConvoClosedIn != null) {
                    if (item.ConvoClosedIn == item.Fsm.ActiveStateName && !item.WaitingConvo) {
                        item.LocalConvoDone = true;
                        item.WaitingConvo = true;
                        item.WaitingSince = now;
                        Log.Info($"{item.Fsm.gameObject.name}: el diálogo ya estaba cerrado aquí; sigue cuando terminen los demás");
                    }

                    item.ConvoClosedIn = null;
                }

                // Un caído no lee el diálogo, tampoco el que controla el encuentro: si cayó a mitad, su diálogo se cerró
                // y el siguiente no lo puede leer. Antes el encuentro se quedaba esperando su CONVO_FINISH para siempre
                // y el compañero, sin control, delante de un cuadro vacío
                if (item.Encounter && !item.LocalConvoDone && Features.PartyState.IsDown(_session.LocalId) &&
                    item.Fsm.Fsm.ActiveState != null && Handles(item.Fsm.Fsm, ConvoFinish)) {
                    item.LocalConvoDone = true;
                    if (AllConvoDone(item)) {
                        Log.Info($"{item.Fsm.gameObject.name}: este jugador está caído; el diálogo sigue sin él");
                        ReleaseConvo(item);
                    } else if (!item.WaitingConvo) {
                        item.WaitingConvo = true;
                        item.WaitingSince = now;
                        Log.Info($"{item.Fsm.gameObject.name}: este jugador está caído; se espera solo a los demás");
                    }
                }

                anyControlled = true;
                ReplayHeld(item);
                SendVarsIfChanged(item);
                if (now - item.LastStateTime >= StillSeconds && now >= item.NextPose && _session.CanSend) {
                    item.NextPose = now + PoseInterval;
                    SendPose(item);
                }

                continue;
            }

            // Copia: su posición es la del controlador, interpolada (después de que su FSM se haya movido este frame)
            if (item.Positions.Sample(Time.unscaledTimeAsDouble, out var pose)) {
                if (item.Body != null) {
                    item.Swept ??= SweptWall.On(item.Body, item.Fsm);
                    item.Swept.Follow(new Vector2(pose.X, pose.Y));
                    continue;
                }

                var transform = item.Fsm.transform;
                var position = transform.position;
                var y = pose.Y;
                if (item.BonkHoldY is { } hold) {
                    if (LocalHeroUnder(item)) {
                        y = Mathf.Max(y, hold);
                    } else {
                        item.BonkHoldY = null;
                        Log.Info($"{item.Fsm.gameObject.name}: el caballero de este PC ya no está debajo; sigue al controlador");
                    }
                }

                transform.position = new Vector3(pose.X, y, position.z);
            }
        }

        TrackLiftMotion();
        if (anyControlled && _session.CanSend) {
            SendPositions();
        }
    }

    /// <summary>Velocidad de cada ascensor en este PC, ya colocado este frame (la usa <see cref="RideHeight"/>).</summary>
    private void TrackLiftMotion() {
        var now = Time.unscaledTime;
        var dt = Time.unscaledDeltaTime;
        foreach (var item in _tracked) {
            if (item.Platform == null || item.Fsm == null || item.Fsm.FsmName != LiftFsm) {
                continue;
            }

            var y = item.Fsm.transform.position.y;
            if (!float.IsNaN(item.MotionY) && dt > 0f) {
                var vy = (y - item.MotionY) / dt;
                if (Mathf.Abs(y - item.MotionY) > 0.0005f) {
                    item.MotionVy = vy;
                    item.MovedAt = now;
                } else if (now - item.MovedAt > RideSettleSeconds) {
                    item.MotionVy = 0f;
                }
            }

            item.MotionY = y;
        }
    }

    /// <summary>
    /// Tras pararse el ascensor aquí, cuánto se sigue poniendo de pie encima a quien va subido: su avatar llega con
    /// retraso y aún va de camino.
    /// </summary>
    private const float RideSettleSeconds = 1f;

    /// <summary>
    /// Altura a la que se dibuja un compañero que va de pie en un ascensor que se mueve. Su posición llega con el retraso de
    /// la red y de la interpolación, y la del ascensor de este PC (el que lo mueve, o su copia) con otro distinto: en el
    /// PC que movía el ascensor, el compañero subiendo iba hundido en el suelo y bajando flotaba hasta 3 por encima
    /// con un ping alto.
    /// Solo se llama si pisa suelo en su PC (saltando se dibuja como llega): se pone sobre la plataforma, a la misma
    /// altura que el caballero de este PC al estar encima.
    /// </summary>
    private bool RideHeight(ushort playerId, float x, float y, out float rideY) {
        rideY = y;
        var hero = Knight.Instance;
        var heroBox = hero != null ? hero.GetComponent<Collider2D>() : null;
        if (heroBox == null) {
            return false;
        }

        var now = Time.unscaledTime;
        foreach (var item in _tracked) {
            if (item.Platform == null || item.Fsm == null || item.Fsm.FsmName != LiftFsm ||
                !item.RemoteRiders.Contains(playerId) || now - item.MovedAt > RideSettleSeconds) {
                continue;
            }

            var bounds = item.Platform.bounds;
            if (x < bounds.min.x - 0.3f || x > bounds.max.x + 0.3f) {
                continue;
            }

            // De pie en un suelo: lo que va el centro del caballero por encima de sus pies
            var standY = bounds.max.y + (hero.transform.position.y - heroBox.bounds.min.y);
            var speed = Mathf.Abs(item.MotionVy) > 0.5f ? Mathf.Abs(item.MotionVy) : item.RideSpeed;
            if (Mathf.Abs(item.MotionVy) > 0.5f) {
                item.RideSpeed = speed;
            }

            // Lo más que puede ir desplazado por el retraso (hasta unos 0,6 s de viaje) y algo de margen: más lejos pisa
            // otra cosa (el suelo del piso, si se bajó)
            var reach = speed * 0.6f + 1.5f;
            if (y < standY - reach || y > standY + reach) {
                continue;
            }

            rideY = standY;
            return true;
        }

        return false;
    }

    /// <summary>Posición de los objetos que controla este PC, 30 veces por segundo (los quietos, cada medio segundo).</summary>
    private void SendPositions() {
        var tick = (uint) (Time.unscaledTimeAsDouble * NetConstants.TickRate);
        if (tick / 2 == _lastPositionTick / 2) {
            return;
        }

        _lastPositionTick = tick;
        PacketWriter writer = null;
        var countPosition = 0;
        var count = 0;
        foreach (var item in _tracked) {
            if (item.CopyTransitions || item.Fsm == null || !IsController(item)) {
                continue;
            }

            var position = item.Body != null ? item.Body.localPosition : item.Fsm.transform.position;
            var moved = Mathf.Abs(position.x - item.LastSentX) > 0.001f || Mathf.Abs(position.y - item.LastSentY) > 0.001f;
            if (!moved && tick - item.LastSentTick < 30) {
                continue;
            }

            item.LastSentX = position.x;
            item.LastSentY = position.y;
            item.LastSentTick = tick;
            if (writer == null || count == PositionsPerMessage) {
                if (writer != null) {
                    FinishPositions(writer, countPosition, count);
                }

                writer = _session.Begin(Positions);
                writer.WriteUShort(_sceneHash);
                writer.WriteUInt(tick);
                countPosition = writer.Position;
                writer.WriteByte(0);
                count = 0;
            }

            writer.WriteUInt(item.Id);
            writer.WriteFloat(position.x);
            writer.WriteFloat(position.y);
            count++;
        }

        if (writer != null) {
            FinishPositions(writer, countPosition, count);
        }
    }

    private void FinishPositions(PacketWriter writer, int countPosition, int count) {
        var end = writer.Position;
        writer.Seek(countPosition);
        writer.WriteByte((byte) count);
        writer.Seek(end);
        _session.End();
    }

    private void OnPositions(SessionPlayer from, PacketReader reader) {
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
            _incoming.Visible = true;
            if (sceneHash == _sceneHash && _byId.TryGetValue(id, out var item) && !item.CopyTransitions &&
                AcceptFrom(item, from)) {
                item.Positions.Add(_incoming, time, reliableTiming);
            }
        }
    }

    private void Scan() {
        // Va siempre al momento, pero cuenta: los que pueden esperar dejan sitio en este frame (ver ScanBudget)
        var start = ScanBudget.Begin();
        ScanFsms();
        ScanBudget.End(start);
    }

    private void ScanFsms() {
        var hero = Knight.Instance;
        foreach (var fsm in ScanBudget.Fsms()) {
            // Solo lo de la sala: no lo persistente (DontDestroyOnLoad) ni lo del caballero, como en AddBattleListeners
            if (fsm.gameObject.scene.buildIndex < 0 || hero != null && fsm.transform.IsChildOf(hero.transform)) {
                continue;
            }

            var target = IsTarget(fsm) || IsEncounter(fsm);
            if (!target && !IsSwitchLike(fsm)) {
                continue;
            }

            var id = FsmId(fsm);
            if (_byId.ContainsKey(id) || _byFsm.ContainsKey(fsm.Fsm)) {
                continue;
            }

            var item = new Tracked {
                Id = id, Fsm = fsm, LastState = fsm.ActiveStateName, CopyTransitions = !target,
                LastStateTime = Time.unscaledTime, Platform = target && (fsm.FsmName == LiftFsm || IsGate(fsm)) ? FindPlatform(fsm) : null,
                Lift = target ? fsm.GetComponent<RuinsLift>() : null,
                CurrentPosition = target ? fsm.FsmVariables.FindFsmInt("Current Position") : null,
                Gate = target && IsGate(fsm) ? fsm.GetComponent<BoxCollider2D>() : null,
                Battle = target && fsm.FsmName != LiftFsm && !IsGate(fsm),
                Encounter = target && IsEncounter(fsm),
                Body = target && IsColosseumWall(fsm) ? fsm.transform.Find(ColosseumWallBody) : null,
                ArenaLeftAt = !target && fsm.FsmName == "Battle Control" ? new Dictionary<string, float>() : null,
                ArenaSeen = fsm.ActiveStateName
            };
            if (item.Body != null) {
                PrepareColosseumWall(item);
            }

            if (item.Encounter) {
                Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: encuentro con diálogo (los dos lo ven y esperan a leerlo)");
            }

            Add(item);
        }

        AddBattleListeners();
        WatchBattleWalls();
    }

    private void Add(Tracked item) {
        // Un guardable recién cargado aún se está iniciando (p. ej. "Pause" → "Idle"): su reposo se toma cuando lleva un
        // rato quieto; si no, el fin de su inicio parecía un golpe y se copiaba a los demás al entrar en la sala
        item.RestState = item.CopyTransitions ? null : item.LastState;
        item.FollowsEnemy = item.CopyTransitions ? null : WeaponOwner(item.Fsm.gameObject);
        _tracked.Add(item);
        _byId[item.Id] = item;
        item.Key = item.Fsm.Fsm;
        _byFsm[item.Key] = item;
    }

    /// <summary>
    /// Una FSM hecha de una plantilla (las zonas que suben el abismo en la subida de la Radiancia Absoluta) estrena su
    /// lógica al encenderse su objeto: la que se apuntó al cargar la sala, apagada, ya no es la que cambia de estado.
    /// Sin volver a apuntarla, sus cambios no se veían: el abismo solo subía en el PC del que pasaba por ellas y los
    /// demás reaparecían abajo, dentro del abismo, una y otra vez.
    /// </summary>
    private void Rekey(Tracked item) {
        var current = item.Fsm.Fsm;
        if (current == null || current == item.Key) {
            return;
        }

        if (item.Key != null && _byFsm.TryGetValue(item.Key, out var old) && old == item) {
            _byFsm.Remove(item.Key);
        }

        item.Key = current;
        _byFsm[current] = item;
    }

    /// <summary>
    /// Lo que mueven los controladores de batalla con avisos a toda la sala (la jaula, el suelo que se retira dejando
    /// pinchos y las puertas de los Señores Mantis) va igual que ellos: lo lleva un PC y los demás siguen sus estados.
    /// Así quien entra a mitad del combate también lo ve como está. Sin enemigos ni el caballero.
    /// </summary>
    private void AddBattleListeners() {
        HashSet<string> events = null;
        foreach (var item in _tracked) {
            if (!item.Battle || item.Fsm == null) {
                continue;
            }

            foreach (var state in item.Fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is HutongGames.PlayMaker.Actions.SendEventByName send &&
                        send.eventTarget.target == FsmEventTarget.EventTarget.BroadcastAll &&
                        !string.IsNullOrEmpty(send.sendEvent?.Value)) {
                        (events ??= new HashSet<string>()).Add(send.sendEvent.Value);
                    }
                }
            }
        }

        if (events == null) {
            return;
        }

        var hero = Knight.Instance;
        foreach (var fsm in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None)) {
            if (_byFsm.ContainsKey(fsm.Fsm) || fsm.gameObject.scene.buildIndex < 0 ||
                EnemySync.IsEnemyObject(fsm.transform) ||
                hero != null && fsm.transform.IsChildOf(hero.transform) || !Listens(fsm, events) ||
                WatchesHero(fsm, hero)) {
                continue;
            }

            var id = FsmId(fsm);
            if (_byId.ContainsKey(id)) {
                continue;
            }

            Add(new Tracked {
                Id = id, Fsm = fsm, LastState = fsm.ActiveStateName, LastStateTime = Time.unscaledTime, Battle = true
            });
        }
    }

    /// <summary>
    /// Si la FSM mira dónde está el caballero de este PC: lo que hace depende de cada jugador. El techo de la arena del
    /// Maestro de Almas se vuelve sólido cuando el caballero ya cayó al piso de abajo; copiado del PC del primero que caía,
    /// se ponía sólido en los demás con su caballero aún arriba, y se quedaban de pie encima sin caer.
    /// </summary>
    private static bool WatchesHero(PlayMakerFSM fsm, HeroController hero) {
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                switch (action) {
                    case global::WaitForHeroInPosition:
                        return true;
                    case HutongGames.PlayMaker.Actions.GetPosition position:
                        var owner = position.gameObject;
                        if (owner != null && owner.OwnerOption == OwnerDefaultOption.SpecifyGameObject &&
                            (owner.GameObject?.Name == "Hero" ||
                             hero != null && owner.GameObject?.Value == hero.gameObject)) {
                            return true;
                        }

                        break;
                }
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

    private static bool IsEncounter(PlayMakerFSM fsm) {
        foreach (var (name, fsmName) in Encounters) {
            if (fsm.FsmName == fsmName && fsm.gameObject.name.StartsWith(name, StringComparison.Ordinal)) {
                return true;
            }
        }

        return HasBattleDialogue(fsm);
    }

    /// <summary>Avisos con los que un encuentro da paso al combate.</summary>
    private static readonly HashSet<string> BattleStartEvents = new() { "BATTLE START", "WAKE", "BG CLOSE" };

    /// <summary>
    /// Encuentro con diálogo antes de un combate, sea cual sea el jefe: un objeto de la sala que no es enemigo, con un
    /// diálogo, que después despierta o enciende a un enemigo o cierra la arena. Los diálogos normales (personajes que
    /// solo hablan) no lo cumplen y siguen siendo de cada jugador.
    /// </summary>
    private static bool HasBattleDialogue(PlayMakerFSM fsm) {
        if (EnemySync.IsEnemyObject(fsm.transform)) {
            return false;
        }

        bool dialogue = false, battle = false;
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                switch (action) {
                    case HutongGames.PlayMaker.Actions.CallMethodProper call:
                        dialogue |= call.methodName?.Value == "StartConversation";
                        break;
                    case HutongGames.PlayMaker.Actions.SendEventByName send:
                        if (BattleStartEvents.Contains(send.sendEvent?.Value ?? string.Empty)) {
                            battle = true;
                        } else if (send.eventTarget.target is FsmEventTarget.EventTarget.GameObject
                                   or FsmEventTarget.EventTarget.GameObjectFSM) {
                            var receiver = fsm.Fsm.GetOwnerDefaultTarget(send.eventTarget.gameObject);
                            battle |= receiver != null && EnemySync.IsEnemyObject(receiver.transform);
                        }

                        break;
                    case HutongGames.PlayMaker.Actions.ActivateGameObject activate:
                        var target = fsm.Fsm.GetOwnerDefaultTarget(activate.gameObject);
                        battle |= activate.activate.Value && target != null &&
                                  target.GetComponentsInChildren<HealthManager>(true).Length > 0;
                        break;
                }
            }
        }

        return dialogue && battle;
    }

    /// <summary>Hija de la batalla de la Nosk alada (`GG_Nosk_Hornet`) con su disfraz de Hornet.</summary>
    private const string NoskDisguise = "Nosk Transform";

    /// <summary>
    /// La batalla de la Nosk alada: su «Battle Control» hace la transformación del disfraz (`Nosk Transform`), lo apaga y
    /// despierta a la Nosk. Cada PC la hacía con su reloj: el jefe arrancaba con la del PC que lo movía y en el otro se
    /// veían a la vez el disfraz y la Nosk peleando. Solo esta: «Battle Scene/Battle Control» lo usan muchas salas.
    /// </summary>
    private static bool IsNoskBattle(PlayMakerFSM fsm) =>
        fsm != null && fsm.FsmName == "Battle Control" && fsm.gameObject.name == "Battle Scene" &&
        fsm.transform.Find(NoskDisguise) != null;

    private static bool IsTarget(PlayMakerFSM fsm) {
        if (IsNoskBattle(fsm)) {
            return true;
        }

        foreach (var (name, fsmName) in Targets) {
            if (name == DreamGateName && !IsDreamGate(fsm.gameObject.name)) {
                continue;
            }

            if (fsm.FsmName == fsmName && fsm.gameObject.name.StartsWith(name, StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Objetos con golpe propio: palancas e interruptores (por su nombre) y la FSM guardable (variable "Activated") de
    /// los objetos guardables que no son de cada jugador.
    /// </summary>
    private static bool IsSwitchLike(PlayMakerFSM fsm) {
        // Lo que recoge cada jugador por su cuenta nunca se copia, se llame como se llame
        var persistent = fsm.GetComponent<PersistentBoolItem>();
        var id = persistent != null ? persistent.persistentBoolData?.id : null;
        if (persistent != null && World.CharacterData.IsIndividualItem(string.IsNullOrEmpty(id) ? persistent.name : id)) {
            return false;
        }

        if (IsViewMask(fsm)) {
            return false;
        }

        var name = fsm.gameObject.name;
        if (IsMimicBottle(fsm) || IsHollowKnightChain(fsm) || IsStagBell(fsm) || IsStruckQuestObject(fsm) ||
            fsm.FsmName == AbyssRaiserFsm) {
            return true;
        }

        foreach (var part in SwitchNames) {
            if (name.Contains(part)) {
                return true;
            }
        }

        return persistent != null && fsm.FsmVariables.FindFsmBool("Activated") != null || IsBreakableTemplate(fsm);
    }

    /// <summary>
    /// Zonas de la subida final de la Radiancia Absoluta que suben el abismo al pasar el caballero por ellas. Cada PC lo
    /// subía solo con su jugador: el que se quedaba abajo no tenía abismo y no subía. Se copia como una palanca: en cuanto
    /// uno pasa, sube en todos (ver <see cref="FollowAbyssRaise"/>).
    /// </summary>
    private const string AbyssRaiserFsm = "raise_abyss_pit";

    private const string AbyssRespawnMarker = "Hazard Respawn Marker";

    /// <summary>
    /// El abismo subió por el paso de un compañero: el caballero de este PC reaparece en esa plataforma si lo alcanza (como
    /// el juego con el que pasa por la zona). Si no, el que se quedaba abajo reaparecía dentro del abismo una y otra vez.
    /// </summary>
    private static void FollowAbyssRaise(Tracked item) {
        var hero = Knight.Instance;
        var marker = item.Fsm.transform.Find(AbyssRespawnMarker);
        if (item.Fsm.FsmName != AbyssRaiserFsm || hero == null || marker == null) {
            return;
        }

        // Solo hacia arriba: si el que sube pasa dos zonas casi a la vez, sus avisos pueden llegar al revés y la
        // reaparición se quedaba en la de abajo, ya dentro del abismo (que sube con la de arriba)
        var pd = PlayerData.instance;
        if (pd != null && pd.hazardRespawnLocation.y >= marker.position.y) {
            return;
        }

        hero.SetHazardRespawn(marker.position, hero.cState.facingRight);
    }

    /// <summary>
    /// Tarro de una larva falsa (la oleada del Grub Mimic del Coliseo de Plata): se rompe con el aguijón de quien lo
    /// golpea y suelta al enemigo. El del Coliseo lo crea su jaula y no es guardable, así que no entra como los demás
    /// tarros: sin copiar su cadena, en los otros PCs el tarro seguía entero con el enemigo ya fuera.
    /// </summary>
    private static bool IsMimicBottle(PlayMakerFSM fsm) =>
        fsm.FsmName == "Bottle Control" && fsm.gameObject.name.StartsWith("Grub Mimic Bottle", StringComparison.Ordinal);

    /// <summary>
    /// Campana de una estación del ciervo: al tocarla avisa a toda la sala ("STAG BELL RUNG") y el ciervo llega. Sin
    /// copiar su cadena, el ciervo solo llegaba en el PC de quien la tocaba y el otro no lo veía ni podía subirse.
    /// </summary>
    private static bool IsStagBell(PlayMakerFSM fsm) =>
        fsm.FsmName == "Bell Control" && fsm.transform.parent != null && fsm.transform.parent.name == "Station Bell";

    /// <summary>
    /// Objetos de misión que se golpean con el aguijón y cambian un dato del mundo: Zote atrapado en la telaraña de
    /// Nido Profundo (al cortarla se descuelga y se puede hablar con él) o el farol de la Pesadilla (cada aguijonazo lo
    /// aviva y al sexto se enciende y llega la Compañía de Grimm; encendido, otra tanda lo destruye). Se copia su cadena
    /// como la de una palanca: si no, el otro jugador seguía viendo a Zote colgado, o el farol contaba solo los golpes de
    /// cada PC (repartidos entre los dos, no se encendía en ninguno) y no lo veía encenderse.
    /// </summary>
    private static bool IsStruckQuestObject(PlayMakerFSM fsm) {
        if (EnemySync.IsEnemyObject(fsm.transform)) {
            return false;
        }

        bool struck = false, setsWorld = false;
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                switch (action) {
                    case HutongGames.PlayMaker.Actions.Trigger2dEvent trigger:
                        struck |= trigger.collideTag?.Value == "Nail Attack" && trigger.sendEvent != null &&
                                  Array.Exists(state.Transitions, t => t.EventName == trigger.sendEvent.Name);
                        break;
                    case HutongGames.PlayMaker.Actions.SetPlayerDataBool set:
                        setsWorld |= IsWorldField(set.boolName?.Value);
                        break;
                    case HutongGames.PlayMaker.Actions.SetPlayerDataInt set:
                        setsWorld |= IsWorldField(set.intName?.Value);
                        break;
                    case HutongGames.PlayMaker.Actions.IncrementPlayerDataInt increment:
                        setsWorld |= IsWorldField(increment.intName?.Value);
                        break;
                }
            }
        }

        if (struck && setsWorld) {
            Log.Info($"{fsm.gameObject.name}/{fsm.FsmName}: objeto de misión que se golpea (se copia su cadena)");
        }

        return struck && setsWorld;
    }

    /// <summary>Un dato de la partida del mundo (no del personaje): su cambio llega a todos por el progreso compartido.</summary>
    private static bool IsWorldField(string name) =>
        !string.IsNullOrEmpty(name) && !World.CharacterData.IsCharacterField(name);

    /// <summary>
    /// Cadenas que sujetan al Hollow Knight: cada una aguanta unos golpes de aguijón del caballero local y, rota, avisa a
    /// "Boss Control", que empieza el combate cuando están rotas todas. Se copia su cadena como la de una palanca: si no,
    /// cada PC contaba solo los golpes de su jugador y, repartidas entre los dos, el combate no empezaba en ninguno.
    /// </summary>
    private static bool IsHollowKnightChain(PlayMakerFSM fsm) =>
        fsm.FsmName == "Control" && fsm.gameObject.name.StartsWith("hollow_knight_chain_base", StringComparison.Ordinal);

    private static readonly List<PlayMakerFSM> SiblingFsms = new();

    /// <summary>
    /// Identificador de la FSM igual en todos los PCs: por su ruta en la sala. Los clonados en la raíz (lo que crean las
    /// jaulas del Coliseo) se llaman igual y tienen el mismo puesto entre hermanos: van por su sitio, como los enemigos.
    /// Si el objeto tiene otra FSM antes con el mismo nombre, cuenta también su puesto entre ellas (si no, chocaban).
    /// </summary>
    internal static uint FsmId(PlayMakerFSM fsm) {
        var transform = fsm.transform;
        var cloned = transform.parent == null && transform.name.EndsWith("(Clone)", StringComparison.Ordinal);
        var id = (cloned ? EnemySync.PlacedId(transform) : ScenePaths.StableHash(transform)) ^ ScenePaths.Fnv(fsm.FsmName);
        var repeated = 0;
        fsm.GetComponents(SiblingFsms);
        foreach (var other in SiblingFsms) {
            if (other == fsm) {
                break;
            }

            if (other.FsmName == fsm.FsmName) {
                repeated++;
            }
        }

        SiblingFsms.Clear();
        return repeated == 0 ? id : (id ^ (uint) repeated) * 16777619u;
    }

    /// <summary>
    /// La FSM genérica de rompible del juego (recibe "TAKE DAMAGE", tiene "Break" y la variable "Activated"), usada en
    /// objetos que no son componentes rompibles ni guardables: el letrero de Cruces Olvidados, decorados... Se copia su
    /// cadena como la de una palanca. Fuera los enemigos y las piedras de geo (van por su cuenta).
    /// </summary>
    /// <summary>
    /// Máscaras negras que tapan o destapan parte de la sala según dónde está el caballero local (`remasker`,
    /// `remasker_inverse`: cambian al entrar y salir de su zona). Son guardables y tienen "Activated", así que parecían un
    /// objeto que se golpea: se copiaba su cadena y, cuando el compañero entraba en la zona, en este PC se tapaba la vista
    /// del caballero (en la caída de `Deepnest_01b` se quedaba todo negro hasta que el compañero volvía). Son de cada PC.
    /// </summary>
    internal static bool IsViewMask(PlayMakerFSM fsm) =>
        fsm.FsmName.IndexOf("masker", StringComparison.OrdinalIgnoreCase) >= 0 ||
        fsm.gameObject.name.IndexOf("Remasker", StringComparison.OrdinalIgnoreCase) >= 0;

    internal static bool IsBreakableTemplate(PlayMakerFSM fsm) {
        if (fsm.FsmVariables.FindFsmBool("Activated") == null || fsm.GetComponent<GeoRock>() != null ||
            EnemySync.IsEnemyObject(fsm.transform)) {
            return false;
        }

        var takesDamage = false;
        var breaks = false;
        foreach (var state in fsm.FsmStates) {
            breaks |= state.Name == "Break";
            foreach (var transition in state.Transitions) {
                takesDamage |= transition.EventName == "TAKE DAMAGE";
            }
        }

        return takesDamage && breaks;
    }

    // =====================================================================================================
    // Estados
    // =====================================================================================================

    private static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        // Cada cambio de estado, en el momento en que ocurre (también los de menos de un frame)
        On.HutongGames.PlayMaker.Fsm.SwitchState += (orig, self, toState) => {
            var sync = _active;
            if (sync != null && toState != null) {
                sync.TrackDreamDialogue(self, toState.Name);
            }

            if (sync != null && toState != null && sync._byFsm.TryGetValue(self, out var item)) {
                if (sync.HoldSwitch(item, toState)) {
                    // Se anula el cambio pendiente: la FSM sigue en su estado hasta que llegue el siguiente
                    SwitchToStateField.SetValue(self, null);
                    return;
                }

                // Lo retenido era del estado que se deja
                item.HeldTo = null;
                UnmuteSelfStep(item);
                if (_applying == null) {
                    if (item.CopyTransitions) {
                        if (!_executing && !IsTollPress(item, toState.Name) && FollowsRemoteChain(item, self.ActiveStateName)) {
                            MuteSelfStep(item, toState);
                        }

                        sync.OnLocalSwitch(item, self.ActiveStateName, toState.Name);
                    } else {
                        sync.OnControlledSwitch(item, toState.Name);
                    }
                }

                NoteHeroLocks(item, toState);
            }

            orig(self, toState);
            sync?.OnWeaponAttackState(self, toState);
        };

        // Todos los eventos que recibe el objeto (los suyos y las órdenes de palancas y llamadores) pasan por aquí
        On.HutongGames.PlayMaker.Fsm.ProcessEvent += (orig, self, fsmEvent, eventData) => {
            if (DissipateUnstartedXeroSword(self, fsmEvent)) {
                return;
            }

            // Lo que causa la cadena copiada de otro PC no corta la charla del jugador de este PC con un personaje: espera
            // a que acabe (ver LocalConversation)
            if (Features.LocalConversation.Hold(self, fsmEvent, _applying?.Fsm != null ? _applying.Fsm.gameObject : null)) {
                return;
            }

            if (_active != null && !_active.OnEvent(self, ref fsmEvent, eventData)) {
                return;
            }

            orig(self, fsmEvent, eventData);
        };
    }

    /// <summary>
    /// Al morir Xero se emite <c>GHOST DEAD</c> a todas las FSM, y PlayMaker arranca la que aún no arrancó antes de dársela.
    /// En el PC que no mueve a Xero sus espadas (<c>xero_nail</c>) no habían arrancado: su <c>Init</c>, que busca el punto
    /// de vuelta, pasaba a <c>Home</c> con ese punto vacío y fallaba en <c>DistanceFlySmooth</c>. Una espada así se desvanece
    /// directamente, como en su estado <c>Dissipate</c> (sin dibujo ni golpe), sin arrancarla.
    /// </summary>
    private static bool DissipateUnstartedXeroSword(Fsm fsm, FsmEvent fsmEvent) {
        if (fsm.Started || fsmEvent == null || fsmEvent.Name != "GHOST DEAD" || fsm.Name != "xero_nail") {
            return false;
        }

        var owner = fsm.GameObject;
        if (owner == null) {
            return false;
        }

        var renderer = owner.GetComponent<MeshRenderer>();
        if (renderer != null) {
            renderer.enabled = false;
        }

        var collider = owner.GetComponent<PolygonCollider2D>();
        if (collider != null) {
            collider.enabled = false;
        }

        var idle = owner.transform.Find("Idle Pt");
        var particles = idle != null ? idle.GetComponent<ParticleSystem>() : null;
        if (particles != null) {
            particles.Stop();
        }

        return true;
    }

    /// <summary>
    /// Vigila si este jugador está en un diálogo del aguijón onírico (<c>npc_dream_dialogue</c>, p. ej. leyendo la mente
    /// de una larva en su tarro): si otro jugador rompe o apaga su objeto a mitad, esa FSM se para antes de cerrar el
    /// cuadro y devolver el control, y el caballero quedaría congelado y sin poder pausar.
    /// </summary>
    private void TrackDreamDialogue(Fsm fsm, string toState) {
        if (fsm.Name != "npc_dream_dialogue") {
            return;
        }

        if (toState == "Take Control") {
            _activeDreamDialogue = fsm.FsmComponent;
        } else if (toState is "Relinquish Control" or "Idle" && _activeDreamDialogue == fsm.FsmComponent) {
            _activeDreamDialogue = null;
        }
    }

    /// <summary>
    /// Si el objeto del diálogo onírico en curso se apagó o destruyó antes de devolver el control, cierra el cuadro y
    /// devuelve el control y la pausa al caballero.
    /// </summary>
    private void CheckInterruptedDreamDialogue() {
        if (ReferenceEquals(_activeDreamDialogue, null)) {
            return;
        }

        if (_activeDreamDialogue != null && _activeDreamDialogue.isActiveAndEnabled) {
            return;
        }

        _activeDreamDialogue = null;
        var gm = GameManager.instance;
        if (gm == null || gm.IsInSceneTransition) {
            return;
        }

        Log.Info("Diálogo del aguijón onírico interrumpido al apagarse su objeto: se cierra y se devuelve el control");
        var dialogueText = FsmVariables.GlobalVariables.FindFsmGameObject("DialogueText")?.Value;
        var pageControl = dialogueText != null ? PlayMakerFSM.FindFsmOnGameObject(dialogueText, "Dialogue Page Control") : null;
        if (pageControl != null) {
            pageControl.SendEvent("CONVO CANCEL");
        }

        var dialogueManager = FsmVariables.GlobalVariables.FindFsmGameObject("DialogueManager")?.Value;
        var boxOpenDream = dialogueManager != null ? PlayMakerFSM.FindFsmOnGameObject(dialogueManager, "Box Open Dream") : null;
        if (boxOpenDream != null && boxOpenDream.ActiveStateName == "Box Up") {
            boxOpenDream.SendEvent("BOX DOWN DREAM");
        }

        PlayMakerFSM.BroadcastEvent("DREAM AREA DISABLE");
        PlayMakerFSM.BroadcastEvent("DREAM DIALOGUE END");

        var pd = PlayerData.instance;
        if (pd != null) {
            pd.disablePause = false;
        }

        var hero = Knight.Instance;
        if (hero != null) {
            var dreamNail = PlayMakerFSM.FindFsmOnGameObject(hero.gameObject, "Dream Nail");
            var dreamConvo = dreamNail?.FsmVariables.FindFsmBool("Dream Convo");
            if (dreamConvo != null) {
                dreamConvo.Value = false;
            }

            if (_session == null || !Features.PartyState.IsDown(_session.LocalId)) {
                hero.RegainControl();
                hero.StartAnimationControl();
            }
        }
    }

    /// <summary>
    /// Si un cambio de estado se retiene en vez de hacerse (se guarda por si este PC toma el control en ese estado):
    /// <list type="bullet">
    /// <item>Objeto al que se pone un estado de otro PC: lo que encadene por sí mismo, porque el siguiente estado
    /// también llega de allí (si no, cada paso se haría dos veces; p. ej. el ascensor voltearía la palanca dos veces al
    /// llegar).</item>
    /// <item>Copia de un ascensor o reja: no avanza sola, solo pasa por los estados del controlador.</item>
    /// </list>
    /// </summary>
    private bool HoldSwitch(Tracked item, FsmState toState) {
        if (_executing) {
            return false;
        }

        if (_applying == item) {
            if (_requested) {
                _requested = false;
                return false;
            }
        } else if (item.CopyTransitions || !item.Ready || IsController(item)) {
            // Una copia que sigue la cadena de otro PC avanza también sola entre paso y paso (sus esperas acaban aquí antes
            // de que llegue el siguiente): se apunta para no repetir ese paso, con sus acciones, cuando llegue
            if (item.CopyTransitions && _applying != item && Time.unscaledTime < item.RemoteChainUntil) {
                (item.SelfVisited ??= new HashSet<string>()).Add(toState.Name);
            }

            // Coge el orbe falso el PC que ya llevaba su escena: el orbe también se apaga en el suyo
            if (!item.CopyTransitions && item.Fsm.ActiveStateName == item.Fsm.Fsm.StartState) {
                HideTakenOrb(item);
            }

            return false;
        }

        // Lo encendió la lógica de este PC y arranca aquí sin que le haya llegado nada de otro: lo lleva este PC. El
        // orbe falso del Maestro de Almas enciende el caballero falso del que lo coge; si lo controlaba otro PC (que no lo
        // había cogido), aquí se retenía su primer paso y el caballero se quedaba invisible y sin control para siempre
        if (!item.CopyTransitions && !item.GotRemote && string.IsNullOrEmpty(item.LastState) &&
            item.Fsm.ActiveStateName == item.Fsm.Fsm.StartState && _active != null) {
            _active.TakeControl(item, $"se encendió aquí ({item.Fsm.ActiveStateName} → {toState.Name})");
            HideTakenOrb(item);
            return false;
        }

        item.HeldFrom = item.Fsm.ActiveStateName;
        item.HeldTo = toState.Name;
        return true;
    }

    /// <summary>
    /// Pone un estado llegado de otro PC como lo haría la propia FSM: dentro de su ejecución, así una transición que
    /// pidan sus acciones corta las acciones siguientes (igual que en el PC de origen) y se retiene.
    /// </summary>
    private static void ApplyRemoteState(Tracked item, string state) {
        item.GotRemote = true;
        // Sin empezar o apagada: el juego ignora los avisos a una FSM así. Puesto ya, en una apagada sus acciones corrían en
        // un objeto inactivo y al encenderse volvía al principio; en una sin empezar, su Start lo repetía (acciones dos
        // veces). Se pone en cuanto esté en marcha (el último que llegue)
        if (!item.Fsm.Fsm.Started || !item.Fsm.isActiveAndEnabled) {
            item.PendingRemoteState = state;
            WakeCopy(item);
            return;
        }

        // Solo un controlador de batalla, y en un estado de después del desafío: antes cualquier cadena de otro PC (una
        // palanca de la Aldea Mantis) apagaba el cartel sin que hubiera combate, y también la reja de Deepnest al cerrarse
        // cuando alguien entra en la sala o los tronos al pasar el control: tras morir contra los Señores Mantis, al volver
        // nadie podía desafiarlos
        if (item.Battle && AfterChallenge(item, state)) {
            CloseChallengePrompts();
        }

        var fsm = item.Fsm.Fsm;
        item.SelfVisited?.Clear();
        PrepareCopy(item, state);
        _applying = item;
        _requested = true;
        FsmExecutionStack.PushFsm(fsm);
        try {
            ShowSkippedStep(item.Fsm, item.Fsm.ActiveStateName, state);
            fsm.SetState(state);
            fsm.UpdateStateChanges();
        } finally {
            FsmExecutionStack.PopFsm();
            _applying = null;
            _requested = false;
            foreach (var action in DisabledActions) {
                action.Enabled = true;
            }

            DisabledActions.Clear();
        }

        HideTakenOrb(item);
        FollowAbyssRaise(item);
    }

    /// <summary>
    /// Un estado de paso (sale solo con FINISHED hacia el que llega) que esta copia se saltó: lo que hace visible el objeto
    /// (<c>SetMeshRenderer</c>) se hace aquí antes de poner el que llega. Las plataformas de la Radiancia se encienden en
    /// `Appear 1` (dura lo que su animación de aparecer) y se vuelven sólidas en `Appear 2`: llegaba ya `Appear 2` y en el
    /// otro PC quedaban sólidas pero sin dibujarse, y no se veía dónde pisar.
    /// </summary>
    private static void ShowSkippedStep(PlayMakerFSM fsm, string from, string to) {
        HutongGames.PlayMaker.FsmState step = null;
        foreach (var state in fsm.FsmStates) {
            if (state.Transitions.Length != 1 || state.Transitions[0].EventName != "FINISHED" ||
                state.Transitions[0].ToState != to) {
                continue;
            }

            // Más de uno lleva ahí: no se sabe por cuál pasó
            if (step != null) {
                return;
            }

            step = state;
        }

        if (step == null || step.Name == from || step.Name == to) {
            return;
        }

        foreach (var action in step.Actions) {
            if (action is HutongGames.PlayMaker.Actions.SetMeshRenderer && action.Enabled) {
                try {
                    action.Init(step);
                    action.OnEnter();
                } catch (Exception e) {
                    Log.Warn($"{fsm.gameObject.name}/{fsm.FsmName}: no se pudo mostrar el paso {step.Name} ({e.Message})");
                }
            }
        }
    }

    /// <summary>Orbe falso del Maestro de Almas y la escena de quien lo coge (su hermano en la sala).</summary>
    private const string FakeOrbName = "Quake Fake";

    private const string FakeOrbSceneName = "Knight Get Quake Fake";

    /// <summary>
    /// Empezó la escena de quien coge el orbe falso: el orbe se apaga en todos los PCs, también en el suyo. Al cogerlo, lo
    /// que lo esconde (la misma FSM que esconde al caballero que lo coge y le quita el control) solo pasa en el PC de quien
    /// lo cogió: en los demás seguía flotando. Y su otra FSM, la de las ondas, la lleva un solo PC: seguía lanzándolas (y
    /// volvía a lanzarlas en el de quien lo cogió al llegarle su estado).
    /// </summary>
    private static void HideTakenOrb(Tracked item) {
        var scene = item.Fsm.gameObject;
        var parent = scene.transform.parent;
        var orb = scene.name == FakeOrbSceneName && parent != null ? parent.Find(FakeOrbName) : null;
        if (orb != null && orb.gameObject.activeSelf) {
            orb.gameObject.SetActive(false);
        }
    }

    private static readonly System.Reflection.MethodInfo FsmComponentStart =
        typeof(PlayMakerFSM).GetMethod("Start", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>
    /// Llegan pasos de otro PC para un objeto que aquí está apagado: lo encendió la lógica de allí (el orbe falso del
    /// Maestro de Almas enciende el caballero falso del que lo coge). Sin encenderlo, sus pasos esperaban para siempre y
    /// solo ese jugador veía la escena: el caballero falso, el Maestro que vuelve y el cristal que se rompe. Se enciende
    /// y su primer estado se hace como copia (sin tocar al caballero de este PC); lo siguiente lo marcan los pasos que
    /// llegan, y su posición la del objeto de allí.
    /// </summary>
    private static void WakeCopy(Tracked item) {
        var go = item.Fsm.gameObject;
        if (item.CopyTransitions || go.activeSelf || !item.Fsm.enabled || item.Fsm.Fsm.Started ||
            go.transform.parent != null && !go.transform.parent.gameObject.activeInHierarchy) {
            return;
        }

        Log.Info($"{NameOf(item)}: aquí estaba apagado y allí va por {item.PendingRemoteState}; se enciende para seguirlo");
        PrepareCopy(item, item.Fsm.Fsm.StartState);
        _applying = item;
        _requested = true;
        try {
            go.SetActive(true);
            // Es solo para verla: sus choques no tocan nada de este PC. El caballero falso del Maestro de Almas aparece
            // encima del orbe, y el orbe de este PC lo tomaba por su caballero: lo escondía y le quitaba el control
            foreach (var collider in go.GetComponentsInChildren<Collider2D>(true)) {
                collider.enabled = false;
            }

            if (!item.Fsm.Fsm.Started) {
                FsmComponentStart?.Invoke(item.Fsm, null);
            }

            HideTakenOrb(item);
        } catch (Exception e) {
            Log.Warn($"{NameOf(item)}: no se pudo encender ({e.GetType().Name})");
        } finally {
            _applying = null;
            _requested = false;
            foreach (var action in DisabledActions) {
                action.Enabled = true;
            }

            DisabledActions.Clear();
        }
    }

    /// <summary>
    /// Si la FSM solo llega a ese estado después del aviso del desafío (los tronos levantándose, la reja de Deepnest en
    /// "Challenge"). Los estados a los que llega sin él (su reposo, la reja que se cierra al entrar alguien, la jaula) no
    /// son un combate.
    /// </summary>
    private static bool AfterChallenge(Tracked item, string state) {
        var fsm = item.Fsm.Fsm;
        if (item.BeforeChallenge == null) {
            var before = new HashSet<string>();
            var queue = new Queue<string>();
            if (fsm.StartState is { Length: > 0 } start) {
                before.Add(start);
                queue.Enqueue(start);
            }

            void Reach(FsmTransition transition) {
                if (transition.EventName != ChallengeEvent && transition.ToState is { Length: > 0 } to && before.Add(to)) {
                    queue.Enqueue(to);
                }
            }

            foreach (var transition in fsm.GlobalTransitions) {
                Reach(transition);
            }

            while (queue.Count > 0) {
                var current = fsm.GetState(queue.Dequeue());
                if (current == null) {
                    continue;
                }

                foreach (var transition in current.Transitions) {
                    Reach(transition);
                }
            }

            item.BeforeChallenge = before;
        }

        return !item.BeforeChallenge.Contains(state);
    }

    private static readonly List<PlayMakerFSM> ChallengeScratch = new();

    /// <summary>Cartel de este PC cuyo desafío empezó cuando el combate ya había empezado en otro.</summary>
    private static PlayMakerFSM _lateChallenge;

    /// <summary>Si su caballero ya aceptó el desafío (el cartel le quitó el control: "Talking").</summary>
    private static bool IsChallenging(PlayMakerFSM fsm) => fsm.FsmVariables.FindFsmBool("Talking") is { Value: true };

    /// <summary>Si el caballero de este PC aceptó el desafío de algún cartel de la sala.</summary>
    private static bool LocalChallenger() {
        foreach (var fsm in PlayMakerFSM.FsmList) {
            if (fsm != null && fsm.FsmName == ChallengeFsm && IsChallenging(fsm)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Un combate de batalla empezó en otro PC: el cartel para desafiar (Señores Mantis) se apaga también aquí, como
    /// hace el juego en el PC que lo aceptó (le quita la colisión y esconde la flecha). Si no, este jugador podría
    /// desafiar otra vez a mitad del combate y su caballero se quedaría sin control.
    /// </summary>
    private static void CloseChallengePrompts() {
        // Sobre una copia: mandar DOWN o cambiar estados puede encender o apagar FSM, que cambia la lista (PlayMaker
        // también la copia antes de recorrerla) y el bucle fallaba con el estado del combate ya apuntado
        ChallengeScratch.Clear();
        ChallengeScratch.AddRange(PlayMakerFSM.FsmList);
        foreach (var fsm in ChallengeScratch) {
            if (fsm == null || fsm.FsmName != ChallengeFsm) {
                continue;
            }

            var collider = fsm.GetComponent<Collider2D>();
            if (collider == null || !collider.enabled) {
                continue;
            }

            collider.enabled = false;
            var arrow = fsm.FsmVariables.FindFsmGameObject("Prompt")?.Value;
            var arrowFsm = arrow != null ? arrow.GetComponent<PlayMakerFSM>() : null;
            if (arrowFsm != null) {
                arrowFsm.SendEvent("DOWN");
            }

            // Este jugador ya estaba desafiando (a la vez que el otro): su desafío sigue hasta el final, o su caballero se
            // quedaba sin control. Su aviso al acabar ya no cuenta (ver OnEvent): el combate es el que empezó el otro
            if (IsChallenging(fsm)) {
                _lateChallenge = fsm;
                continue;
            }

            // De vuelta al reposo (si el caballero estaba al lado, su FSM esperaba la tecla para desafiar)
            if (fsm.ActiveStateName != ChallengeIdle && Array.Exists(fsm.FsmStates, state => state.Name == ChallengeIdle)) {
                fsm.SetState(ChallengeIdle);
            }

            Log.Info($"{fsm.gameObject.name}: el combate empezó en otro PC, ya no se puede desafiar aquí");
        }
    }

    /// <summary>Acciones que cambian los datos del jugador: en una copia no se hacen (llegan del PC de origen).</summary>
    private static readonly HashSet<string> PlayerDataActions = new() {
        "IncrementPlayerDataInt", "DecrementPlayerDataInt", "SetPlayerDataBool", "SetPlayerDataInt", "SetPlayerDataFloat",
        "SetPlayerDataString", "PlayerDataIntAdd"
    };

    private static readonly List<FsmStateAction> DisabledActions = new();

    /// <summary>
    /// Antes de copiar un estado de otro PC: sus acciones que cambian los datos del jugador no se hacen aquí (contadores
    /// como las larvas se sumarían dos veces; ya llegan por el progreso compartido). Y el tarro de larva se rompe aunque
    /// el caballero local no esté cerca (si no, su comprobación de alcance cortaría la rotura y la larva no saldría).
    /// </summary>
    private static void PrepareCopy(Tracked item, string state) {
        if (item.Fsm.FsmName == "Bottle Control" && state == "Shatter") {
            var heroRange = item.Fsm.FsmVariables.FindFsmBool("Hero Range");
            if (heroRange != null) {
                heroRange.Value = true;
            }
        }

        foreach (var fsmState in item.Fsm.FsmStates) {
            if (fsmState.Name != state) {
                continue;
            }

            // Quien desafió aquí a los Señores Mantis perdió el control como en el PC que lleva la batalla: el trono le
            // devuelve el control (y la pausa) también en la copia. Si dos desafiaban a la vez, el que no se quedaba la
            // batalla seguía quieto hasta que un golpe le devolvía el control
            var forLocalHero = item.Encounter || item.Battle && LocalChallenger();
            foreach (var action in fsmState.Actions) {
                if (action.Enabled && (PlayerDataActions.Contains(action.GetType().Name) && !SetsOwnField(forLocalHero, action) &&
                                       !ReleasesHeroLock(item, action) ||
                                       !forLocalHero && TouchesHero(action, item.Fsm.Fsm))) {
                    action.Enabled = false;
                    DisabledActions.Add(action);
                }
            }
        }
    }

    /// <summary>Datos de cada jugador que una escena pone al empezar y quita al acabar.</summary>
    private static readonly HashSet<string> HeroLockFields = new() { "disablePause", "isInvincible" };

    /// <summary>
    /// Apunta los bloqueos que este estado pone (o quita) de verdad a este jugador. La entrada de la Radiancia Absoluta
    /// apaga la pausa en cada PC al llegar; si después pasaba a llevarla otro, el estado que la enciende llegaba como copia,
    /// sin sus cambios de datos del jugador, y aquí no se podía abrir la pausa en todo el combate.
    /// </summary>
    private static void NoteHeroLocks(Tracked item, FsmState state) {
        foreach (var action in state.Actions) {
            // (las de una copia que no se hacen aquí ya están apagadas: ver PrepareCopy)
            if (action is not HutongGames.PlayMaker.Actions.SetPlayerDataBool { Enabled: true, value: not null } set ||
                set.boolName?.Value is not { } field || !HeroLockFields.Contains(field)) {
                continue;
            }

            if (!set.value.Value) {
                item.HeroLocks?.Remove(field);
            } else if (item.HeroLocks?.Contains(field) != true) {
                (item.HeroLocks ??= new List<string>()).Add(field);
            }
        }
    }

    /// <summary>Si quita un bloqueo que la lógica de este mismo objeto puso en este PC: se hace también en la copia.</summary>
    private static bool ReleasesHeroLock(Tracked item, FsmStateAction action) =>
        item.HeroLocks is { Count: > 0 } locks &&
        action is HutongGames.PlayMaker.Actions.SetPlayerDataBool { value: { Value: false } } set &&
        locks.Contains(set.boolName?.Value);

    /// <summary>
    /// En un encuentro con diálogo, lo que pone un dato propio de cada jugador (no llega por el progreso compartido) se
    /// hace también en la copia: "metGrimm" al conocer a Grimm, el amuleto que da, o la invulnerabilidad y la pausa
    /// desactivada durante la presentación. Si no, quien lo veía desde la copia seguía sin haberlo conocido y la
    /// siguiente vez su Grimm empezaba por el primer encuentro mientras el del otro empezaba el combate.
    /// <para>También las recompensas que suman a un dato propio: la esencia (<c>dreamOrbs</c>) de un guerrero soñador
    /// vencido (estado "Get" de su "Conversation Control"). Antes solo la recibía el PC que llevaba el encuentro y los
    /// demás, que lo habían vencido con él, se quedaban sin ella. Restar no: no hay encuentros que cobren y, si lo
    /// hubiera, pagaría quien lo usa. Un dato del mundo nunca se suma aquí: llega por el progreso compartido y se
    /// sumaría dos veces.</para>
    /// </summary>
    private static bool SetsOwnField(bool forLocalHero, FsmStateAction action) {
        if (!forLocalHero) {
            return false;
        }

        var field = action switch {
            HutongGames.PlayMaker.Actions.SetPlayerDataBool set => set.boolName?.Value,
            HutongGames.PlayMaker.Actions.SetPlayerDataInt set => set.intName?.Value,
            HutongGames.PlayMaker.Actions.SetPlayerDataFloat set => set.floatName?.Value,
            HutongGames.PlayMaker.Actions.SetPlayerDataString set => set.stringName?.Value,
            HutongGames.PlayMaker.Actions.PlayerDataIntAdd add when add.amount != null && add.amount.Value > 0 => add.intName?.Value,
            HutongGames.PlayMaker.Actions.IncrementPlayerDataInt increment => increment.intName?.Value,
            _ => null
        };
        return !string.IsNullOrEmpty(field) && World.CharacterData.IsCharacterField(field);
    }

    /// <summary>
    /// Llamadas al caballero (devolverle el control, girarlo): en el PC de origen son para quien aceptó el desafío; aquí
    /// el caballero no lo había perdido.
    /// </summary>
    /// <param name="fsm">La FSM de la acción: en una que aún no arrancó, <c>action.Fsm</c> sigue sin poner (el caballero falso
    /// del Maestro de Almas, encendido como copia, fallaba aquí y la escena no se veía en los demás PCs).</param>
    private static bool TouchesHero(FsmStateAction action, Fsm fsm) {
        var hero = Knight.Instance;
        if (hero == null) {
            return false;
        }

        // El punto de reaparición tras los pinchos (el Coliseo lo pone en una plataforma antes de sacarlos) es para el
        // caballero de cada PC: si no, el de la copia reaparecía en la entrada de la sala
        if (action is HutongGames.PlayMaker.Actions.CallMethodProper { methodName.Value: "SetHazardRespawn" }) {
            return false;
        }

        var target = action switch {
            HutongGames.PlayMaker.Actions.CallMethodProper call => fsm.GetOwnerDefaultTarget(call.gameObject),
            HutongGames.PlayMaker.Actions.SendMessage message => fsm.GetOwnerDefaultTarget(message.gameObject),
            _ => null
        };
        if (target != null && target == hero.gameObject) {
            return true;
        }

        // Cualquier otra acción sobre el caballero (moverlo, girarlo, animarlo: la máquina de peaje lo lleva delante de
        // ella con SetVelocity2d, SetScale y Tk2dPlayAnimation sobre {Hero}), el cuadro de diálogo (BOX UP YN,
        // StartConversation) y el cartel de "Inspeccionar" (Prompt Control): eran para quien la usó. Antes, cuando el
        // compañero pagaba un peaje, a este jugador se le movía el caballero y le salía la caja de sí/no con el precio
        return TargetsHeroOrDialogue(action, fsm, hero.gameObject);
    }

    /// <summary>
    /// Si la copia va a mitad de la cadena de un golpe de otro PC (no es un golpe de este jugador desde el reposo, con el
    /// mismo criterio que <see cref="OnLocalSwitch"/>).
    /// </summary>
    private static bool FollowsRemoteChain(Tracked item, string from) =>
        Time.unscaledTime < item.RemoteChainUntil && !item.LocalChain && (from == null || from != item.RestState);

    /// <summary>
    /// La copia entra sola en un estado entre dos pasos de la cadena de otro PC (sus esperas acaban aquí antes de que llegue
    /// el siguiente): lo que ese estado hace al caballero o al cuadro de diálogo era para quien lo usa allí, igual que en
    /// <see cref="PrepareCopy"/>. Queda apagado mientras siga en el estado (las acciones de cada frame también). Antes,
    /// cuando el compañero pagaba el banco de peaje del Abismo Antiguo, la copia llegaba sola a "Box Up" y a este jugador le
    /// salía el marco del sí/no; el paso "Send Text" llegaba después filtrado (sin texto) y el "Yes" también (sin BOX DOWN
    /// YN), así que el marco vacío se quedaba en pantalla.
    /// </summary>
    private static void MuteSelfStep(Tracked item, FsmState state) {
        foreach (var action in state.Actions) {
            if (action.Enabled && TouchesHero(action, item.Fsm.Fsm)) {
                action.Enabled = false;
                (item.SelfMuted ??= new List<FsmStateAction>()).Add(action);
            }
        }

        if (item.SelfMuted is { Count: > 0 } muted) {
            Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: paso propio en la cadena de otro PC ({state.Name}), " +
                     $"sin {muted.Count} acciones del caballero o del diálogo");
        }
    }

    private static void UnmuteSelfStep(Tracked item) {
        if (item.SelfMuted == null) {
            return;
        }

        foreach (var action in item.SelfMuted) {
            if (action != null) {
                action.Enabled = true;
            }
        }

        item.SelfMuted.Clear();
    }

    /// <summary>
    /// El cuadro de diálogo del HUD (`DialogueManager` y sus cajas, como `Text YN`): poner el precio o quién pregunta en él
    /// es de quien usa el objeto. Si este jugador estaba en otra conversación de sí/no, le cambiaba a quién responde.
    /// </summary>
    private static bool IsDialogueBox(GameObject target) {
        for (var t = target.transform; t != null; t = t.parent) {
            if (t.name == "DialogueManager" || t.name.StartsWith("Text YN", StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    private static bool TargetsHeroOrDialogue(FsmStateAction action, Fsm fsm, GameObject hero) {
        if (action is HutongGames.PlayMaker.Actions.CallMethodProper { methodName.Value: "StartConversation" }) {
            return true;
        }

        if (action is HutongGames.PlayMaker.Actions.SendEventByName send) {
            var eventName = send.sendEvent?.Value ?? string.Empty;
            if (eventName.StartsWith("BOX ", StringComparison.Ordinal)) {
                return true;
            }

            var receiver = send.eventTarget.target is FsmEventTarget.EventTarget.GameObject or FsmEventTarget.EventTarget.GameObjectFSM
                ? fsm.GetOwnerDefaultTarget(send.eventTarget.gameObject)
                : null;
            if (receiver != null && (receiver == hero || PlayMakerFSM.FindFsmOnGameObject(receiver, "Prompt Control") != null)) {
                return true;
            }
        }

        foreach (var field in action.GetType().GetFields(System.Reflection.BindingFlags.Public |
                                                         System.Reflection.BindingFlags.Instance)) {
            var target = field.GetValue(action) switch {
                FsmOwnerDefault owner => fsm.GetOwnerDefaultTarget(owner),
                FsmGameObject gameObject => gameObject.Value,
                _ => null
            };
            if (target != null && (target == hero || IsDialogueBox(target))) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Evento que va a procesar la FSM de un objeto seguido. Devuelve false si no debe aplicarse: las órdenes que
    /// manda a un ascensor o reja otro objeto copiado de otro PC (ya lo mueve quien lo hizo). Las de este jugador hacen
    /// que pase a controlarlo (o las ejecuta quien va subido).
    /// </summary>
    private bool OnEvent(Fsm fsm, ref FsmEvent fsmEvent, FsmEventData eventData) {
        if (fsmEvent == null || _session == null || !_byFsm.TryGetValue(fsm, out var item)) {
            return true;
        }

        if (!_executing && _applying == null && WaitForEveryone(item, fsm, fsmEvent, eventData)) {
            return false;
        }

        if (fsmEvent.Name == CallEvent && fsm.Name == LiftFsm) {
            var caller = eventData != null ? eventData.SentByFsm : Fsm.EventData?.SentByFsm;
            Log.Info($"{item.Fsm.gameObject.name}: llamada de {caller?.GameObjectName ?? "?"} en {fsm.ActiveStateName} " +
                     $"(controla {(IsController(item) ? "este PC" : item.Controller.ToString())}, subido={(item.LocalAboard ? "sí" : "no")}, " +
                     $"otros=[{string.Join(",", item.RemoteRiders)}], copiando={_applying?.Fsm.gameObject.name ?? "-"}, " +
                     $"ejecutando={(_executing ? "sí" : "no")})");
        }

        if (item.CopyTransitions) {
            return true;
        }

        if (_executing) {
            fsmEvent = CheckLiftDirection(item, fsmEvent, null);
            return true;
        }

        // Con eventData, su remitente aunque sea nulo: el estático queda viejo con PlayMakerFSM.BroadcastEvent desde C#
        var sender = eventData != null ? eventData.SentByFsm : Fsm.EventData?.SentByFsm;

        // El desafío de este jugador acabó cuando el combate ya lo llevaba otro PC (desafiaron a la vez): no lo empieza
        // otra vez ni le quita el control a quien lo lleva
        if (sender != null && _lateChallenge != null && sender == _lateChallenge.Fsm && fsmEvent.Name == ChallengeEvent) {
            return false;
        }

        // Mientras se aplica aquí la cadena de otro objeto, lo que este manda a los demás ya lo mandó en su PC. Salvo lo
        // que mande un enemigo que mueve este PC (su lógica solo va aquí): la arena del Campeón Fallido, copiada de otro
        // PC, despierta al jefe de este PC y su DREAM GATE CLOSE no cerraba las puertas en ningún PC
        if (_applying != null && (_applying == item || sender == null || !EnemySync.IsRealEnemyFsm(sender))) {
            // Salvo la apertura de una reja que lleva este PC: allí la reja es copia y puede no atenderla (la que se puso
            // al día en "Close 1" solo abre desde "Close 2"). Si el jefe del Señor Desleal moría en el PC de quien llegó
            // tarde, su arena acababa allí, aquí solo se copiaba y la reja no se abría en ningún PC
            if (_applying != item && item.Gate != null && IsController(item) &&
                fsmEvent.Name.IndexOf("OPEN", StringComparison.Ordinal) >= 0 && Handles(fsm, fsmEvent.Name)) {
                Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: {fsmEvent.Name} de la cadena copiada de " +
                         $"{_applying.Fsm.gameObject.name}; la abre este PC, que la lleva");
                return true;
            }

            return _applying == item;
        }

        // El arma de un enemigo que mueve otro PC: lo que le manden aquí no es usarla (allí ya pasó)
        if (item.FollowsEnemy != null && sender != null && sender != fsm && fsmEvent.Name != "FINISHED" &&
            EnemySync.MovesHere(item.FollowsEnemy) == false) {
            return false;
        }

        if (item.Encounter) {
            if (fsmEvent.Name == ConvoFinish) {
                return OnConvoFinish(item);
            }

            // Lo que le manda el propio caballero de este PC (el foco que absorbe el cuerpo del Hollow Knight): lo usa este
            // jugador, así que lo lleva este PC
            var localHero = Knight.Instance;
            if (sender?.GameObject != null && localHero != null && sender.GameObject.transform.IsChildOf(localHero.transform) &&
                Handles(fsm, fsmEvent.Name) && !IsController(item)) {
                TakeControl(item, $"{fsmEvent.Name}: lo usa su caballero");
                return true;
            }

            // Las partes del propio objeto que solo reaccionan al caballero de este PC: el cartel de hablar (npc_control,
            // al pulsar arriba a su lado) y el golpe del aguijón onírico (ghost_npc_dreamnail, que solo lo dispara el
            // aguijón onírico local). Lo usa este jugador, así que lo lleva este PC. Antes, en el PC que no llevaba el
            // encuentro de un guerrero soñador, el aviso se perdía: al escuchar al fantasma el caballero se quedaba sin
            // control (npc_control se lo quita hasta que acabe la charla), y con el aguijón onírico no empezaba el
            // combate ni se absorbía al fantasma vencido
            if (sender?.GameObject != null && LocalUseFsms.Contains(sender.Name) &&
                sender.GameObject.transform.IsChildOf(fsm.GameObject.transform) && Handles(fsm, fsmEvent.Name) &&
                !IsController(item)) {
                TakeControl(item, $"{fsmEvent.Name}: lo usa su caballero ({sender.GameObjectName}/{sender.Name})");
                return true;
            }

            // Su caballero entró en la zona del encuentro (el aviso de la zona no lleva remitente): lo empieza este PC
            if ((sender == null || sender == fsm) && fsmEvent.Name != "FINISHED" && Handles(fsm, fsmEvent.Name) &&
                !IsController(item) && (!IsZoneOnly(fsm) || FromZone(fsm, fsmEvent.Name))) {
                TakeControl(item, $"{fsmEvent.Name}: su caballero empieza el encuentro");
                return true;
            }

            // Ya empezado en otro PC, lo que le manden aquí otros objetos (el Grimmchild de este jugador que llega a
            // Grimm con ABSORB END) no lo hace avanzar ni le quita el control a quien lo lleva: su siguiente estado llega
            // de allí. Si no, cuando el Grimmchild de la copia llegaba antes, los dos PCs se quitaban el control a la vez
            // y el encuentro se quedaba en "Call Child" en los dos
            if (sender != null && sender != fsm && fsmEvent.Name != "FINISHED" && !IsController(item)) {
                return false;
            }
        }

        // Un ascensor que arranca al pisarlo (el de Bocasucia a la Cumbre de Cristal): el choque lo nota la FSM con el
        // caballero de este PC, que va encima. Lo mueve este PC; si no, la copia retenía el arranque y no se movía
        if ((sender == null || sender == fsm) && fsm.Name == LiftFsm && item.LocalAboard && !IsController(item) &&
            SentByContact(fsm, fsmEvent.Name)) {
            TakeControl(item, $"{fsmEvent.Name}: su caballero se subió");
            return true;
        }

        // El ascensor de la Ciudad que baja sobre el caballero de este PC: su detector de debajo lo nota (BONK) y en el juego
        // da la vuelta. En una copia se retenía y seguía al controlador, en cuyo PC debajo solo hay un avatar: el ascensor
        // aplastaba al caballero contra el suelo y lo hundía (issue #35). Aquí se para y le da la vuelta quien lo controla
        if ((sender == null || sender == fsm) && fsmEvent.Name == BonkEvent && fsm.Name == LiftFsm && !IsController(item) &&
            LocalHeroUnder(item)) {
            HoldLiftOverHero(item);
            return true;
        }

        // Los propios del objeto (llegadas, esperas...): si es una copia, el cambio de estado que pidan se retiene
        if (sender == null || sender == fsm || fsmEvent.Name == "FINISHED") {
            return true;
        }

        // Los avisos a todos que no le hacen nada (el título de la zona, la curación del caballero...) no son usarlo
        if (!Handles(fsm, fsmEvent.Name)) {
            return true;
        }

        // (salvo si aquí la cadena también es propia: en una arena cada PC cuenta las muertes de sus enemigos y los dos
        // acaban el combate a la vez; cada uno veía la cadena del otro, ignoraba su propio BG OPEN y las rejas de la
        // arena de los Ogros Hongo no se abrían en ninguno)
        if (_byFsm.TryGetValue(sender, out var source) && source.CopyTransitions &&
            Time.unscaledTime < source.RemoteChainUntil && !source.LocalChain) {
            return false;
        }

        // Aviso de una copia que sigue los estados de otro PC (p. ej. el SPAWN con retraso que la batalla del Coliseo
        // manda a sus jaulas, que llega fuera de la aplicación del estado): el controlador ya lo manda allí. Si se
        // tomara el control aquí, los dos PCs se quitaban las jaulas y alguna no soltaba su enemigo (la oleada no acababa)
        if (source != null && !source.CopyTransitions && !IsController(source)) {
            return false;
        }

        fsmEvent = CheckLiftDirection(item, fsmEvent, sender);

        // El caballero de este jugador no va subido pero el de otro sí: lo mueve el PC de quien va encima (aquí el
        // ascensor iría vacío y saltaría directamente al piso, dejándolo atrás)
        if (!item.LocalAboard && item.RemoteRiders.Count > 0 && _session.CanSend) {
            var writer = _session.Begin(Order);
            writer.WriteUShort(_sceneHash);
            writer.WriteUInt(item.Id);
            writer.WriteUShort(item.RemoteRiders[0]);
            writer.WriteString(fsmEvent.Name);
            // La palanca de llamada pone el piso al que ir en el ascensor de este PC antes de mandar CALL. Sin él, el de
            // quien va encima iba al piso que tenía apuntado (donde ya estaba) y no se movía: el ascensor del Santuario de
            // Almas no bajaba con un compañero encima arriba (issue #36)
            writer.WriteShort(OrderCallStop(item, fsmEvent.Name));
            _session.End();
            return false;
        }

        TakeControl(item, $"{fsmEvent.Name} de {sender.GameObjectName}/{sender.Name}");
        return true;
    }

    /// <summary>Si en el estado actual ese evento lo manda un choque o una zona (el caballero que lo toca).</summary>
    private static bool SentByContact(Fsm fsm, string eventName) {
        var state = fsm.ActiveState;
        if (state == null) {
            return false;
        }

        foreach (var action in state.Actions) {
            var sent = action switch {
                HutongGames.PlayMaker.Actions.Collision2dEvent collision => collision.sendEvent,
                HutongGames.PlayMaker.Actions.Trigger2dEvent trigger => trigger.sendEvent,
                _ => null
            };
            if (sent != null && sent.Name == eventName) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Si el evento cambia el estado de la FSM desde donde está (transición del estado o global).</summary>
    private static bool Handles(Fsm fsm, string eventName) {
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

    /// <summary>
    /// Este jugador cerró el diálogo de un encuentro. El que lo controla solo sigue cuando todos los de la sala lo
    /// cerraron; una copia avisa al controlador y espera a que llegue el siguiente estado.
    /// </summary>
    private bool OnConvoFinish(Tracked item) {
        if (!IsController(item)) {
            item.ConvoClosedIn = item.Fsm.ActiveStateName;
            if (_session.CanSend) {
                var writer = _session.Begin(ConvoDone);
                writer.WriteUShort(_sceneHash);
                writer.WriteUInt(item.Id);
                writer.WriteString(item.Fsm.ActiveStateName);
                _session.End();
            }

            return false;
        }

        item.LocalConvoDone = true;
        if (AllConvoDone(item)) {
            ResetConvo(item);
            return true;
        }

        item.WaitingConvo = true;
        item.WaitingSince = Time.unscaledTime;
        Log.Info($"{item.Fsm.gameObject.name}: se espera a que los demás terminen de leer");
        return false;
    }

    private void OnConvoDone(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var state = reader.ReadName(128);
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var item) || item.Fsm == null || !item.Encounter ||
            item.Fsm.ActiveStateName != state) {
            return;
        }

        item.ConvoDone.Add(from.Id);
        if (item.WaitingConvo && IsController(item) && AllConvoDone(item)) {
            ReleaseConvo(item);
        }
    }

    /// <summary>Si este jugador y todos los demás de la sala terminaron de leer.</summary>
    private bool AllConvoDone(Tracked item) {
        if (!item.LocalConvoDone) {
            return false;
        }

        foreach (var player in _session.Players) {
            // Un caído no lee el diálogo: no se le espera
            if (!player.IsLocal && player.Scene == _scene && !item.ConvoDone.Contains(player.Id) &&
                !Features.PartyState.IsDown(player.Id)) {
                return false;
            }
        }

        return true;
    }

    private static void ResetConvo(Tracked item) {
        item.LocalConvoDone = false;
        item.ConvoDone.Clear();
        item.WaitingConvo = false;
    }

    /// <summary>Todos terminaron de leer (o se acabó la espera): el encuentro sigue.</summary>
    private static void ReleaseConvo(Tracked item) {
        ResetConvo(item);
        _executing = true;
        try {
            item.Fsm.SendEvent(ConvoFinish);
        } finally {
            _executing = false;
        }
    }

    /// <summary>
    /// La zona que empieza el combate de un jefe (la que cierra la arena o empieza el diálogo) avisa de que entró el
    /// caballero de este PC: si algún otro jugador de la sala no está dentro, no empieza; se espera a que entren todos.
    /// Solo con un jefe en la sala (las arenas normales empiezan como siempre).
    /// </summary>
    private bool WaitForEveryone(Tracked item, Fsm fsm, FsmEvent fsmEvent, FsmEventData eventData) {
        // Ya esperando: las zonas que avisan mientras el caballero sigue dentro tampoco lo empiezan
        if (item.PendingStart != null) {
            return fsmEvent.Name == item.PendingStart;
        }

        // La batalla de la Nosk alada: el ENTER lo manda la zona de su disfraz (la FSM «detect» de `Nosk Transform`, a su
        // padre) y su paso `Arena` quita la plataforma de la entrada. Compartida, el ENTER del primero que entraba la quitaba
        // también en los demás PCs, con su caballero aún encima: caía fuera de la arena y la cámara del combate ya no lo
        // veía. Espera a que estén todos dentro de esa zona, como los demás combates
        if (IsNoskBattle(item.Fsm)) {
            if (fsmEvent.Name != "ENTER" || item.Fsm.ActiveStateName != "Idle") {
                return false;
            }

            item.Zone ??= item.Fsm.transform.Find(NoskDisguise)?.GetComponent<Collider2D>();
            if (item.Zone == null || EveryoneInside(item)) {
                return false;
            }

            item.PendingStart = fsmEvent.Name;
            item.PendingFrom = item.Fsm.ActiveStateName;
            Log.Info($"{item.Fsm.gameObject.name}: el combate espera a que entren todos");
            return true;
        }

        // El tarro del Grub Mimic se rompe con un golpe, no es una zona: no espera a nadie
        if (fsmEvent.Name == "FINISHED" || fsmEvent.Name == ConvoFinish || IsMimicBottle(item.Fsm) ||
            !(item.Encounter || item.CopyTransitions && item.Fsm.FsmVariables.FindFsmBool("Activated") != null)) {
            return false;
        }

        // El aviso de una zona no lleva remitente; y solo cuenta si empieza algo desde su reposo
        // Con eventData, su remitente aunque sea nulo: el estático queda viejo con PlayMakerFSM.BroadcastEvent desde C#
        var sender = eventData != null ? eventData.SentByFsm : Fsm.EventData?.SentByFsm;
        if (sender != null && sender != fsm || !Handles(fsm, fsmEvent.Name) || !FromZone(fsm, fsmEvent.Name) ||
            !EnemySync.BossInRoom) {
            return false;
        }

        item.Zone ??= item.Fsm.GetComponent<Collider2D>();
        if (item.Zone == null) {
            return false;
        }

        item.ZoneSide = ArenaSide(item.Zone);
        if (EveryoneInside(item)) {
            return false;
        }

        item.PendingStart = fsmEvent.Name;
        item.PendingFrom = item.Fsm.ActiveStateName;
        Log.Info($"{item.Fsm.gameObject.name}: el combate espera a que entren todos");
        return true;
    }

    /// <summary>
    /// Si el aviso es el de la zona (un Trigger2dEvent del estado de ahora lo manda al entrar el caballero). Los demás
    /// avisos propios ya empezado el encuentro no se retienen: el LAND con el que Grimm sigue cuando el caballero toca el
    /// suelo se retenía si el otro aún no estaba del todo dentro, con los dos caballeros ya quietos, y no seguía nunca.
    /// </summary>
    private static bool FromZone(Fsm fsm, string eventName) {
        var state = fsm.ActiveState;
        if (state == null) {
            return false;
        }

        foreach (var action in state.Actions) {
            if (action is HutongGames.PlayMaker.Actions.Trigger2dEvent trigger && trigger.sendEvent?.Name == eventName &&
                EnteredByKnight(trigger)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Si el aviso es de que entró un caballero (sin etiqueta, `Player` o `HeroBox`) y no de un golpe: el frasco de una
    /// larva se rompe con un `Trigger2dEvent` de `Nail Attack`, y en una sala con un enemigo grande (el «Shell» de 9999
    /// de vida de Fungus1_13) se tomaba por la zona de un combate y el golpe esperaba a que todos entraran en el frasco:
    /// no se podía romper (issue #11). Tampoco cuentan el aguijón onírico, los hechizos ni lo que rompe paredes.
    /// </summary>
    private static bool EnteredByKnight(HutongGames.PlayMaker.Actions.Trigger2dEvent trigger) {
        var tag = trigger.collideTag?.Value;
        return string.IsNullOrEmpty(tag) || tag == "Untagged" || tag == "Player" || tag == "HeroBox";
    }

    /// <summary>Si los caballeros de todos los jugadores de la sala están dentro de la zona del combate.</summary>
    private bool EveryoneInside(Tracked item) {
        var hero = Knight.Instance;
        if (hero == null) {
            return false;
        }

        // Zona fina: si todos están ya al mismo lado de la línea, ese es el de la arena. El lado apuntado al cruzarla sale
        // de hacia dónde iba el caballero, y quien entra quieto o mirando atrás (un retroceso, un dash al revés) lo dejaba al
        // revés: los dos dentro de la arena y el combate sin empezar nunca
        var side = SameSideOfLine(item, hero.transform.position);
        if (side != 0) {
            foreach (var player in _session.Players) {
                if (player.IsLocal || player.Scene != _scene || Features.PartyState.IsDown(player.Id)) {
                    continue;
                }

                if (!_players.TryGetAvatarObject(player.Id, out var avatar) ||
                    SameSideOfLine(item, avatar.transform.position) != side) {
                    side = 0;
                    break;
                }
            }

            if (side != 0) {
                item.ZoneSide = side;
                return true;
            }
        }

        if (!InsideZone(item, hero.transform.position, 0.5f)) {
            return false;
        }

        foreach (var player in _session.Players) {
            // Un caído no bloquea la espera
            if (player.IsLocal || player.Scene != _scene || Features.PartyState.IsDown(player.Id)) {
                continue;
            }

            if (!_players.TryGetAvatarObject(player.Id, out var avatar) || !InsideZone(item, avatar.transform.position, 0.5f)) {
                return false;
            }
        }

        return true;
    }

    /// <summary>Por debajo de este grosor, la zona del combate es una línea que se cruza (no un sitio donde estar).</summary>
    private const float ThinZone = 2f;

    /// <summary>
    /// Si un caballero está dentro de la zona del combate. En una zona fina (la del Campeón Fallido es una línea de 1 de
    /// ancho a la entrada de la arena) cuenta también estar ya al otro lado, en el de la arena: si no, el primero en
    /// cruzarla salía de ella enseguida, la espera se olvidaba y el combate no empezaba nunca (la zona solo avisa al
    /// entrar).
    /// </summary>
    private static bool InsideZone(Tracked item, Vector3 position, float margin) {
        var bounds = item.Zone.bounds;
        var size = bounds.size;
        if (item.ZoneSide == 0 || Mathf.Min(size.x, size.y) >= ThinZone) {
            bounds.Expand(new Vector3(margin, margin, 1000f));
            return bounds.Contains(position);
        }

        var vertical = size.x < size.y;
        var across = vertical ? position.y : position.x;
        var min = vertical ? bounds.min.y : bounds.min.x;
        var max = vertical ? bounds.max.y : bounds.max.x;
        if (across < min - margin || across > max + margin) {
            return false;
        }

        var along = vertical ? position.x - bounds.center.x : position.y - bounds.center.y;
        var half = (vertical ? size.x : size.y) * 0.5f + margin;
        return Mathf.Abs(along) <= half || (along > 0f ? 1 : -1) == item.ZoneSide;
    }

    /// <summary>
    /// En una zona fina, a qué lado de la línea está un caballero que ya la dejó atrás (1 o -1), dentro de su largo; 0 si
    /// la zona no es fina, si está sobre la línea o fuera de su largo.
    /// </summary>
    private static sbyte SameSideOfLine(Tracked item, Vector3 position) {
        if (item.Zone == null) {
            return 0;
        }

        var bounds = item.Zone.bounds;
        var size = bounds.size;
        if (Mathf.Min(size.x, size.y) >= ThinZone) {
            return 0;
        }

        var vertical = size.x < size.y;
        var across = vertical ? position.y : position.x;
        var min = vertical ? bounds.min.y : bounds.min.x;
        var max = vertical ? bounds.max.y : bounds.max.x;
        if (across < min - 0.5f || across > max + 0.5f) {
            return 0;
        }

        var along = vertical ? position.x - bounds.center.x : position.y - bounds.center.y;
        var half = (vertical ? size.x : size.y) * 0.5f + 0.5f;
        return Mathf.Abs(along) <= half ? (sbyte) 0 : (sbyte) (along > 0f ? 1 : -1);
    }

    /// <summary>Lado de la arena de una zona fina: hacia donde va el caballero que acaba de entrar en ella (0 si no es fina).</summary>
    private static sbyte ArenaSide(Collider2D zone) {
        var size = zone.bounds.size;
        var hero = Knight.Instance;
        if (hero == null || Mathf.Min(size.x, size.y) >= ThinZone) {
            return 0;
        }

        var vertical = size.x < size.y;
        var body = hero.GetComponent<Rigidbody2D>();
        var speed = body == null ? 0f : vertical ? body.velocity.x : body.velocity.y;
        if (Mathf.Abs(speed) > 0.1f) {
            return (sbyte) (speed > 0f ? 1 : -1);
        }

        return (sbyte) (vertical ? hero.cState.facingRight ? 1 : -1 : 0);
    }

    /// <summary>Principio del aviso de espera (para quitarlo en cuanto empieza el combate).</summary>
    private static string WaitNotice => Lang.T("Esperando a ", "Waiting for ");

    /// <summary>Combate retenido: empieza cuando están todos dentro; si este caballero sale, se olvida (al volver a
    /// entrar la zona avisa otra vez).</summary>
    private void UpdatePendingStart(Tracked item, float now) {
        if (item.PendingStart == null || item.Zone == null) {
            return;
        }

        var hero = Knight.Instance;
        if (hero == null || !InsideZone(item, hero.transform.position, 1.5f)) {
            item.PendingStart = null;
            HKMultiplayer.UI.Notice.Hide(WaitNotice);
            return;
        }

        // El combate ya empezó por otro lado (la cadena copiada del PC de otro jugador que también lo esperaba): aquí
        // ya no hay nada que esperar. Si no, el aviso seguía saliendo durante el combate
        if (item.Fsm.ActiveStateName != item.PendingFrom) {
            item.PendingStart = null;
            HKMultiplayer.UI.Notice.Hide(WaitNotice);
            return;
        }

        if (!EveryoneInside(item)) {
            if (now >= item.NextWaitNotice) {
                item.NextWaitNotice = now + 4f;
                HKMultiplayer.UI.Notice.Show(Lang.F("{0}{1} para empezar el combate", "{0}{1} to start the fight", WaitNotice, MissingNames(item)), 3.5f);
            }

            return;
        }

        HKMultiplayer.UI.Notice.Hide(WaitNotice);
        var start = item.PendingStart;
        item.PendingStart = null;
        _executing = true;
        try {
            item.Fsm.SendEvent(start);
        } finally {
            _executing = false;
        }
    }

    private string MissingNames(Tracked item) {
        var names = new List<string>();
        foreach (var player in _session.Players) {
            if (!player.IsLocal && player.Scene == _scene && !Features.PartyState.IsDown(player.Id) &&
                (!_players.TryGetAvatarObject(player.Id, out var avatar) || !InsideZone(item, avatar.transform.position, 0.5f))) {
                names.Add(player.Name);
            }
        }

        return names.Count > 0 ? string.Join(", ", names) : Lang.T("los demás", "the others");
    }

    /// <summary>Hace el cambio de estado retenido si el objeto sigue en el estado desde el que se pidió.</summary>
    private static void ReplayHeld(Tracked item) {
        var to = item.HeldTo;
        if (to == null) {
            return;
        }

        item.HeldTo = null;
        if (item.Fsm.ActiveStateName != item.HeldFrom) {
            return;
        }

        var fsm = item.Fsm.Fsm;
        _executing = true;
        FsmExecutionStack.PushFsm(fsm);
        try {
            fsm.SetState(to);
            fsm.UpdateStateChanges();
        } finally {
            FsmExecutionStack.PopFsm();
            _executing = false;
        }
    }

    /// <summary>
    /// Bajar suma un piso y subir lo resta. Fuera del recorrido el juego lo convierte en el piso 1 y el ascensor
    /// aparece allí de golpe, así que en un extremo la orden se da la vuelta y la palanca queda apuntando hacia donde va.
    /// </summary>
    private static FsmEvent CheckLiftDirection(Tracked item, FsmEvent fsmEvent, Fsm sender) {
        if (item.Lift == null || item.CurrentPosition == null || item.Lift.stopPositions == null) {
            return fsmEvent;
        }

        var down = fsmEvent.Name == "CONTROL DOWN";
        if (!down && fsmEvent.Name != "CONTROL UP") {
            return fsmEvent;
        }

        var current = item.CurrentPosition.Value;
        if (down ? current < item.Lift.stopPositions.Length : current > 1) {
            return fsmEvent;
        }

        Log.Warn($"{item.Fsm.gameObject.name}: {fsmEvent.Name} en el piso {current}, se da la vuelta");
        var leverGoingDown = sender?.Variables.FindFsmBool("Going Down");
        if (leverGoingDown != null) {
            leverGoingDown.Value = !down;
        }

        return FsmEvent.GetFsmEvent(down ? "CONTROL UP" : "CONTROL DOWN");
    }

    private void OnOrderMessage(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var target = reader.ReadUShort();
        var name = reader.ReadName(128);
        var callStop = reader.ReadShort();
        if (target != _session.LocalId || sceneHash != _sceneHash || !_byId.TryGetValue(id, out var item) ||
            item.Fsm == null) {
            return;
        }

        // La ejecuta este PC, con su caballero encima, y pasa a controlarlo
        TakeControl(item, "orden de quien no va subido");
        if (name == BonkEvent) {
            Log.Info($"{item.Fsm.gameObject.name}: baja sobre el caballero de {from.Id}; da la vuelta (en {item.Fsm.ActiveStateName})");
        }

        // El piso al que lo llamaron en el otro PC (solo con CALL, y dentro del recorrido)
        if (callStop > 0 && item.Fsm.FsmVariables.FindFsmInt(CallStopVariable) is { } stop &&
            (item.Lift?.stopPositions == null || callStop <= item.Lift.stopPositions.Length)) {
            stop.Value = callStop;
            Log.Info($"{item.Fsm.gameObject.name}: {from.Id} lo llama al piso {callStop} (en {item.Fsm.ActiveStateName})");
        }

        _executing = true;
        try {
            item.Fsm.SendEvent(name);
        } finally {
            _executing = false;
        }
    }

    /// <summary>Colisionador sólido más ancho del ascensor (su plataforma).</summary>
    private static Collider2D FindPlatform(PlayMakerFSM fsm) {
        Collider2D best = null;
        foreach (var collider in fsm.GetComponentsInChildren<Collider2D>(true)) {
            if (!collider.isTrigger && (best == null || collider.bounds.size.x > best.bounds.size.x)) {
                best = collider;
            }
        }

        return best;
    }

    /// <summary>Si el caballero de este PC está en el detector de debajo del ascensor (el que lo hace dar la vuelta).</summary>
    private static bool LocalHeroUnder(Tracked item) {
        if (!item.BonkSearched) {
            item.BonkSearched = true;
            var detector = item.Fsm.transform.Find(BonkDetectorName);
            item.BonkDetector = detector != null ? detector.GetComponent<Collider2D>() : null;
        }

        var hero = Knight.Instance;
        var heroCollider = hero != null ? hero.GetComponent<Collider2D>() : null;
        if (item.BonkDetector == null || !item.BonkDetector.isActiveAndEnabled || heroCollider == null) {
            return false;
        }

        // Solo en x e y: Bounds.Intersects mira también la z, y el caballero no está en la del ascensor
        var a = item.BonkDetector.bounds;
        var b = heroCollider.bounds;
        return a.min.x <= b.max.x && b.min.x <= a.max.x && a.min.y <= b.max.y && b.min.y <= a.max.y;
    }

    /// <summary>
    /// La copia del ascensor no baja más mientras el caballero de este PC siga debajo, y se le pide a quien lo controla que
    /// dé la vuelta como en el juego (BONK). Si allí ya había llegado al piso, se queda encima hasta que el caballero salga.
    /// </summary>
    private void HoldLiftOverHero(Tracked item) {
        var now = Time.unscaledTime;
        var target = item.Controller != 0 ? item.Controller : _session.OwnerOf(_scene);
        if (item.BonkHoldY == null) {
            item.BonkHoldY = item.Fsm.transform.position.y;
            Log.Info($"{item.Fsm.gameObject.name}: baja sobre el caballero de este PC; se para aquí y se le pide a {target} " +
                     "que dé la vuelta");
        }

        if (now - item.BonkOrderAt < 1f || !_session.CanSend || target == 0 || target == _session.LocalId) {
            return;
        }

        item.BonkOrderAt = now;
        var writer = _session.Begin(Order);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteUShort(target);
        writer.WriteString(BonkEvent);
        writer.WriteShort(-1);
        _session.End();
    }

    /// <summary>Con CALL, el piso al que lo llamaron en este PC (su `Call Stop`); si no, -1.</summary>
    private static short OrderCallStop(Tracked item, string eventName) {
        if (eventName != CallEvent || item.Fsm.FsmVariables.FindFsmInt(CallStopVariable) is not { } stop) {
            return -1;
        }

        return (short) Mathf.Clamp(stop.Value, -1, short.MaxValue);
    }

    /// <summary>
    /// Reja de batalla o de jefe cerrada por otro jugador (aquí es copia): se queda del lado de dentro el que tenía ese
    /// jugador al cerrarse. Si el caballero local está fuera, la reja no le frena (puede entrar a ayudar); en cuanto cruza
    /// del todo, vuelve a ser sólida y ya no puede salir hasta que se abra. Para quien la cerró, normal.
    /// </summary>
    private void UpdateGatePassage(Tracked item) {
        var closed = item.Fsm.ActiveStateName.IndexOf("Close", StringComparison.Ordinal) >= 0;
        if (!closed) {
            // Al abrirse, la FSM ya la deja sin colisión; pero si este caballero la estaba cruzando, vuelve a su capa. Antes
            // se quedaba para siempre en la de cruzar, que choca distinto con cadáveres y piezas sueltas: tras un combate
            // cada PC tenía la sala distinta (la lanza del Centinela de Ruins2_03, las hojas de las Gulkas de Fungus1_29)
            RemoveEnemyBlocker(item);
            CloseOuterWall(item);
            item.GateWasOpen |= item.Ready;
            item.InsideSign = 0;
            item.Passing = false;
            item.ClosedSeenAt = -1f;
            return;
        }

        if (item.ClosedSeenAt < 0f) {
            item.ClosedSeenAt = Time.unscaledTime;
        }

        // Una reja cerrada desde que se cargó la sala (p. ej. la derecha de Mamá Gruz) no es de una batalla: sólida
        var hero = Knight.Instance;
        if (!item.GateWasOpen || hero == null) {
            RestoreGate(item);
            return;
        }

        var gate = item.Gate;
        GateExtent(gate, out var width, out var height);
        var vertical = height >= width;
        var center = gate.transform.TransformPoint(gate.offset);
        if (IsController(item)) {
            // La lleva este PC, pero puede que su caballero se quedara fuera: el jefe despierta con todos a 25 de él, y
            // eso incluye al que espera al otro lado de la reja. Antes la reja le quedaba sólida y no podía entrar a
            // ayudar (issue #7). El lado de dentro aquí no es el de su caballero, sino el del centro de la arena
            if (item.InsideSign == 0) {
                if (Time.unscaledTime < item.ArenaRetryAt) {
                    return;
                }

                item.ArenaRetryAt = Time.unscaledTime + 1f;
                if (ArenaCenter(item, center, out _) is not { } arena || (item.InsideSign = Side(arena, center, vertical)) == 0) {
                    RestoreGate(item);
                    return;
                }

                Log.Info($"Reja {item.Fsm.gameObject.name} cerrada en este PC: la arena queda hacia " +
                         $"{(vertical ? item.InsideSign > 0 ? "la derecha" : "la izquierda" : item.InsideSign > 0 ? "arriba" : "abajo")}");
            }
        } else if (item.InsideSign == 0) {
            // El lado de la arena, como en el PC que la lleva. Antes se tomaba de dónde estaba en este PC el avatar de
            // quien la cerró, y la reja del Coliseo se cierra justo cuando entra: su avatar llegaba aquí con retraso,
            // aún fuera, y la arena quedaba al revés. El jugador de este PC podía salir de la arena y no volver a entrar
            if (Time.unscaledTime < item.ArenaRetryAt) {
                return;
            }

            var found = ArenaCenter(item, center, out var waiting);
            if (found is { } arena && Side(arena, center, vertical) is var arenaSide and not 0) {
                item.InsideSign = arenaSide;
            } else if (waiting) {
                // El jefe aún no ha aparecido: sólida hasta saber de qué lado queda la arena
                item.ArenaRetryAt = Time.unscaledTime + 0.5f;
                RestoreGate(item);
                return;
            } else {
                // Sin arena reconocible: el lado de quien la cerró (su controlador o, si aún no se sabe, el dueño de la sala)
                var closerId = item.Controller != 0 ? item.Controller : _session.OwnerOf(_scene);
                if (!_players.TryGetAvatarPosition(closerId, out var closer)) {
                    return;
                }

                item.InsideSign = Side(closer, center, vertical);
                if (item.InsideSign == 0) {
                    return;
                }
            }

            Log.Info($"Reja {item.Fsm.gameObject.name} cerrada por otro PC: la arena queda hacia " +
                     $"{(vertical ? item.InsideSign > 0 ? "la derecha" : "la izquierda" : item.InsideSign > 0 ? "arriba" : "abajo")}");
        }

        var heroPosition = hero.transform.position;
        var along = vertical ? heroPosition.x - center.x : heroPosition.y - center.y;
        var halfThickness = (vertical ? width : height) * 0.5f;
        if (along * item.InsideSign > halfThickness + GateClearance) {
            // Ya dentro del todo: sólida
            RestoreGate(item);
        } else if (along * item.InsideSign < 0f || item.Passing) {
            // Fuera (o cruzándola): no frena a este caballero (se apaga, como siempre), pero sigue siendo pared para los
            // enemigos: en su sitio, una copia de su caja en una capa que choca con los enemigos y no con el caballero (ver
            // EnemyOnlyLayer). Antes, mientras el caballero de este PC estaba fuera, los enemigos que movía salían tras él.
            // Ignorar el choque no basta (el caballero se para con rayos contra el terreno), y pasar la reja entera a esa
            // capa hacía que las piezas sueltas (la lanza del Centinela de Ruins2_03) la atravesaran solo en ese PC
            // La ranura se tapa en cuanto se puede medir (si el caballero está a la altura de la reja)
            if (vertical && item.SlotPlug == null && Time.unscaledTime >= item.PlugRetryAt) {
                item.PlugRetryAt = Time.unscaledTime + 0.5f;
                AddSlotPlug(item, gate, hero.gameObject, center, width, height);
            }

            if (!item.Passing) {
                gate.enabled = false;
                AddEnemyBlocker(item, gate, hero.gameObject.layer);
            }

            item.Passing = true;
            if (item.OuterWall == null && Time.unscaledTime >= item.OuterWallRetryAt) {
                item.OuterWallRetryAt = Time.unscaledTime + 0.25f;
                OpenOuterWall(item, center, vertical);
            }
        }
    }

    /// <summary>
    /// Si el colisionador es de un objeto compartido que se mueve y no es una reja (plataformas del Coliseo y de la
    /// Radiancia, ascensores): no es una pared entre un enemigo y un caballero (ver <c>EnemySync.HiddenFrom</c>).
    /// </summary>
    public static bool IsMovingPlatform(Collider2D collider) {
        var sync = _active;
        if (sync == null || collider == null) {
            return false;
        }

        foreach (var item in sync._tracked) {
            if (item.Fsm == null || item.CopyTransitions || item.Gate != null || !IsPlatformFsm(item.Fsm)) {
                continue;
            }

            if (collider.transform == item.Fsm.transform || collider.transform.IsChildOf(item.Fsm.transform)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Plataformas y ascensores entre los objetos con controlador (no los controladores de batalla, que contienen la arena).</summary>
    private static bool IsPlatformFsm(PlayMakerFSM fsm) =>
        fsm.FsmName == LiftFsm || fsm.gameObject.name.StartsWith("Colosseum Platform", StringComparison.Ordinal) ||
        fsm.gameObject.name.StartsWith("Radiant Plat", StringComparison.Ordinal) ||
        fsm.gameObject.name.StartsWith("White Palace Lift", StringComparison.Ordinal);

    /// <summary>
    /// Si hay una reja de batalla cerrada y el caballero no está fuera de ella. No cuentan las que la sala trae cerradas de
    /// fábrica (<c>Start Closed</c>): lo están sin pelea alguna.
    /// </summary>
    public static bool InsideClosedArena() {
        var sync = _active;
        if (sync == null || HeroOutsideClosedArena()) {
            return false;
        }

        foreach (var item in sync._tracked) {
            if (item.Gate != null && item.Fsm != null && item.Fsm.isActiveAndEnabled &&
                item.Fsm.ActiveStateName.IndexOf("Close", StringComparison.Ordinal) >= 0 &&
                item.Fsm.FsmVariables.FindFsmBool("Start Closed") is not { Value: true }) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Si el caballero de este PC está fuera de una arena cerrada en la sala (al otro lado de una reja de batalla o de
    /// jefe cerrada, del lado contrario a la arena). Solo entonces una zona de cámara puede dejarlo fuera de la vista
    /// (<see cref="Features.ArenaCamera"/>); en el resto de la sala manda el juego.
    /// </summary>
    public static bool HeroOutsideClosedArena() {
        var sync = _active;
        var hero = Knight.Instance;
        if (sync == null || hero == null) {
            return false;
        }

        var position = hero.transform.position;
        foreach (var item in sync._tracked) {
            if (item.Gate == null || item.Fsm == null || item.InsideSign == 0 ||
                item.Fsm.ActiveStateName.IndexOf("Close", StringComparison.Ordinal) < 0) {
                continue;
            }

            var gate = item.Gate;
            GateExtent(gate, out var width, out var height);
            var vertical = height >= width;
            var center = gate.transform.TransformPoint(gate.offset);
            var along = vertical ? position.x - center.x : position.y - center.y;
            if (along * item.InsideSign < 0f) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Ancho y alto de la caja de la reja en el mundo, con su giro (sirve también con la colisión apagada, cuando sus
    /// límites quedan en cero). Las trampillas del suelo son la misma reja girada 90° (la entrada de la arena del Señor
    /// Desleal): solo con su escala se tomaban por verticales, el caballero de dentro contaba como de fuera y la trampilla
    /// le dejaba de frenar, así que se veía cerrada y se podía salir por ella.
    /// </summary>
    internal static void GateExtent(BoxCollider2D gate, out float width, out float height) {
        var across = gate.transform.TransformVector(new Vector3(gate.size.x, 0f, 0f));
        var up = gate.transform.TransformVector(new Vector3(0f, gate.size.y, 0f));
        width = Mathf.Abs(across.x) + Mathf.Abs(up.x);
        height = Mathf.Abs(across.y) + Mathf.Abs(up.y);
    }

    /// <summary>
    /// Dónde queda la arena de una reja: entre las rejas cerradas con su misma orientación si las hay a los dos lados
    /// (izquierda y derecha, o arriba y abajo); si no, donde está el jefe más cercano a ella; y si tampoco, entre todas
    /// las cerradas de la sala. Null si no se sabe. Antes se miraban primero todas juntas: en el sueño del Tirano de
    /// Almas, las cuatro de la segunda fase (un techo sobre la arena de abajo) con la de la primera, aún cerrada y más
    /// alta, daban la arena hacia arriba, y quien se quedaba encima no podía bajar a ayudar ni a revivir.
    /// Solo cuentan los jefes que se ven: los que esperan ocultos están en cualquier parte. En el mismo sueño, la reja de
    /// la primera fase se cierra antes de que el Tirano se teletransporte a la sala, y el más cercano era el de la segunda
    /// fase, oculto abajo a la derecha: la arena quedaba fuera, el de dentro podía salir y el de fuera no podía entrar. Si
    /// todos los cercanos siguen ocultos, <paramref name="waiting"/> pide esperar a que aparezca uno (como mucho
    /// <see cref="HiddenBossGrace"/> segundos desde que se cerró; después valen también los ocultos).
    /// </summary>
    private Vector3? ArenaCenter(Tracked item, Vector3 gateCenter, out bool waiting) {
        waiting = false;
        GateExtent(item.Gate, out var width, out var height);
        var vertical = height >= width;
        if (ClosedGatesAround(gateCenter, vertical, true) is { } between) {
            return between;
        }

        Vector3? boss = null, hiddenBoss = null;
        float best = 40f, hiddenBest = 40f;
        foreach (var health in HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) {
            if (health == null || health.isDead || health.hp < 150 || !health.gameObject.activeInHierarchy) {
                continue;
            }

            var distance = Vector2.Distance(health.transform.position, gateCenter);
            if (health.GetComponent<Renderer>() is { enabled: false }) {
                if (distance < hiddenBest) {
                    hiddenBest = distance;
                    hiddenBoss = health.transform.position;
                }
            } else if (distance < best) {
                best = distance;
                boss = health.transform.position;
            }
        }

        if (boss == null && hiddenBoss != null) {
            if (item.ClosedSeenAt >= 0f && Time.unscaledTime - item.ClosedSeenAt < HiddenBossGrace) {
                waiting = true;
                return null;
            }

            boss = hiddenBoss;
        }

        return boss ?? ClosedGatesAround(gateCenter, vertical, false);
    }

    /// <summary>Cuánto se espera, desde que se cierra una reja, a que aparezca el jefe que da el lado de su arena.</summary>
    private const float HiddenBossGrace = 5f;

    /// <summary>
    /// El punto medio de las rejas de esta batalla cerradas, si están separadas: con <paramref name="sameOrientation"/>,
    /// solo las de la orientación de esta y separadas de lado a lado (en x si son verticales, en y si son horizontales);
    /// sin él, todas, separadas en cualquier dirección. Null si no hay al menos dos así.
    /// </summary>
    private Vector3? ClosedGatesAround(Vector3 gateCenter, bool vertical, bool sameOrientation) {
        var sum = Vector3.zero;
        var count = 0;
        var spread = 0f;
        foreach (var other in _tracked) {
            // Solo las de esta batalla: las cerradas desde que se cargó la sala están en otra parte
            if (other.Gate == null || other.Fsm == null || !other.GateWasOpen ||
                other.Fsm.ActiveStateName.IndexOf("Close", StringComparison.Ordinal) < 0) {
                continue;
            }

            if (sameOrientation) {
                GateExtent(other.Gate, out var width, out var height);
                if (height >= width != vertical) {
                    continue;
                }
            }

            var otherCenter = other.Gate.transform.TransformPoint(other.Gate.offset);
            var apart = !sameOrientation ? Vector2.Distance(otherCenter, gateCenter)
                : vertical ? Mathf.Abs(otherCenter.x - gateCenter.x) : Mathf.Abs(otherCenter.y - gateCenter.y);
            spread = Mathf.Max(spread, apart);
            sum += otherCenter;
            count++;
        }

        return count >= 2 && spread > 4f ? sum / count : null;
    }

    private static int _enemyOnlyLayer = -2;

    /// <summary>
    /// Una capa con nombre que choca con los enemigos y no con el caballero (ni con la del terreno, la de sus rayos): la
    /// de la pared para los enemigos mientras el caballero de este PC cruza la reja. -1 si el juego no tiene ninguna.
    /// </summary>
    internal static int EnemyOnlyLayer(int heroLayer) {
        if (_enemyOnlyLayer != -2) {
            return _enemyOnlyLayer;
        }

        _enemyOnlyLayer = -1;
        var enemies = LayerMask.NameToLayer("Enemies");
        var terrain = LayerMask.NameToLayer("Terrain");
        for (var layer = 0; layer < 32 && enemies >= 0; layer++) {
            if (layer == terrain || layer == heroLayer || string.IsNullOrEmpty(LayerMask.LayerToName(layer)) ||
                Physics2D.GetIgnoreLayerCollision(layer, enemies) || !Physics2D.GetIgnoreLayerCollision(layer, heroLayer)) {
                continue;
            }

            _enemyOnlyLayer = layer;
            break;
        }

        Log.Info(_enemyOnlyLayer >= 0
            ? $"Rejas: se cruzan con la capa {LayerMask.LayerToName(_enemyOnlyLayer)} ({_enemyOnlyLayer}), que frena a los enemigos"
            : "Rejas: el juego no tiene una capa que frene a los enemigos y no al caballero; al cruzarlas no los frenan");
        return _enemyOnlyLayer;
    }

    private static void AddEnemyBlocker(Tracked item, BoxCollider2D gate, int heroLayer) {
        var layer = EnemyOnlyLayer(heroLayer);
        if (layer < 0 || item.EnemyBlocker != null) {
            return;
        }

        item.EnemyBlocker = CopyForEnemies(gate, layer);
    }

    /// <summary>Una caja igual que <paramref name="source"/>, colgada de ella, en la capa que solo frena a los enemigos.</summary>
    internal static GameObject CopyForEnemies(BoxCollider2D source, int layer) {
        var blocker = new GameObject("HKMP Gate Enemy Blocker") { layer = layer };
        blocker.transform.SetParent(source.transform, false);
        var box = blocker.AddComponent<BoxCollider2D>();
        box.size = source.size;
        box.offset = source.offset;
        return blocker;
    }

    /// <summary>Las paredes invisibles de la sala que una batalla enciende junto a una reja (ver <c>WatchBattleWalls</c>).</summary>
    private readonly List<BattleWall> _battleWalls = new();

    /// <summary>
    /// Apaga para el caballero de este PC la pared invisible que algunas batallas activan por fuera de su reja. La segunda
    /// Hornet (Deepnest_East_Hornet) rellena así el pozo de entrada, de la reja al techo: en el juego nadie puede estar ahí,
    /// pero quien esperaba fuera se quedaba de pie en el aire y no podía bajar a ayudar ni a revivir. Solo cuenta una caja
    /// de terreno sin dibujo, activada por la FSM de la batalla, que toca la reja y queda hacia fuera de la arena. Los
    /// enemigos siguen chocando con una copia suya.
    /// </summary>
    private void OpenOuterWall(Tracked item, Vector3 center, bool vertical) {
        foreach (var wall in _battleWalls) {
            if (wall == null || !wall.isActiveAndEnabled || !BesideGate(wall.Box, item.Gate)) {
                continue;
            }

            var middle = wall.transform.TransformPoint(wall.Box.offset);
            var outside = vertical ? middle.x - center.x : middle.y - center.y;
            if (outside * item.InsideSign >= 0f) {
                continue;
            }

            Log.Info($"Reja {item.Fsm.gameObject.name}: la pared invisible de fuera ({wall.Describe()}) no frena a este caballero");
            item.OuterWall = wall;
            wall.OpenForGate(true);
            return;
        }
    }

    /// <summary>
    /// Vigila desde que se carga la sala las paredes invisibles de <see cref="OpenOuterWall"/>. La batalla las enciende al
    /// despertar el jefe, y en el PC que no lo mueve la reja se cierra un momento después: hasta entonces nadie las abría, y
    /// a quien bajaba por el pozo de la segunda Hornet lo echaban bajo el suelo, de donde no podía salir.
    /// </summary>
    private void WatchBattleWalls() {
        if (!_tracked.Exists(item => item.Gate != null)) {
            return;
        }

        var terrain = LayerMask.NameToLayer("Terrain");
        foreach (var wall in HKMultiplayer.Util.Compat.FindObjectsByType<BoxCollider2D>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None)) {
            if (wall.gameObject.layer != terrain || wall.isTrigger || wall.gameObject.scene.buildIndex < 0 ||
                wall.GetComponent<Renderer>() != null || _battleWalls.Exists(known => known != null && known.Box == wall) ||
                !_tracked.Exists(item => item.Gate != null && item.Gate != wall && BesideGate(wall, item.Gate)) ||
                !IsActivatedByBattle(wall.transform)) {
                continue;
            }

            var watched = BattleWall.On(wall);
            _battleWalls.Add(watched);
            Log.Info($"Pared invisible de la batalla junto a una reja ({watched.Describe()}): no frena a este caballero si lo pilla dentro");
        }
    }

    /// <summary>
    /// Si la pared toca la reja (o casi) y queda a su lado: el suelo o el techo que la batalla enciende a la vez no cuentan (la
    /// segunda Hornet rellena también el hueco de debajo de la arena). Con sus formas: apagada, <c>bounds</c> queda en cero.
    /// </summary>
    private static bool BesideGate(BoxCollider2D wall, BoxCollider2D gate) {
        GateExtent(wall, out var wallWidth, out var wallHeight);
        GateExtent(gate, out var width, out var height);
        var apart = wall.transform.TransformPoint(wall.offset) - gate.transform.TransformPoint(gate.offset);
        var (along, across) = height >= width ? (Mathf.Abs(apart.y), Mathf.Abs(apart.x)) : (Mathf.Abs(apart.x), Mathf.Abs(apart.y));
        return height >= width
            ? along < wallHeight * 0.5f && across <= (wallWidth + width + 0.5f) * 0.5f
            : along < wallWidth * 0.5f && across <= (wallHeight + height + 0.5f) * 0.5f;
    }

    /// <summary>Si el objeto es hijo de uno cuya FSM activa a todos sus hijos (`ActivateAllChildren`) al empezar la batalla.</summary>
    private static bool IsActivatedByBattle(Transform child) {
        if (child.parent == null) {
            return false;
        }

        foreach (var fsm in child.parent.GetComponents<PlayMakerFSM>()) {
            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    if (action is HutongGames.PlayMaker.Actions.ActivateAllChildren { activate: true }) {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>La pared de fuera vuelve a ser sólida (si no lo tiene dentro): este caballero ya entró o la reja se abrió.</summary>
    private static void CloseOuterWall(Tracked item) {
        if (item.OuterWall != null) {
            item.OuterWall.OpenForGate(false);
        }

        item.OuterWall = null;
    }

    private static void RemoveEnemyBlocker(Tracked item) {
        if (item.EnemyBlocker != null) {
            UnityEngine.Object.Destroy(item.EnemyBlocker);
        }

        item.EnemyBlocker = null;
        if (item.SlotPlug != null) {
            UnityEngine.Object.Destroy(item.SlotPlug);
        }

        item.SlotPlug = null;
    }

    private static int _terrainMask = -1;

    /// <summary>Distancias al borde de la reja a las que se busca el suelo de cada lado (ver <c>AddSlotPlug</c>).</summary>
    private static readonly float[] PlugProbeSteps = { 0.1f, 0.35f, 0.7f, 1.1f };

    /// <summary>
    /// Tapa la ranura del suelo en la que encaja una reja vertical cerrada antes de apagarla para que la cruce el caballero
    /// de este PC: una caja sólida del ancho de la reja, desde su pie hasta el suelo de los lados (el más bajo de los dos,
    /// medido con un rayo hacia abajo desde la altura del caballero). La reja de entrada de la Madre Gruz baja más que el
    /// suelo: apagada, el caballero caía en la ranura, quedaba bajo la arena y desde ahí cruzaba las rejas en los dos
    /// sentidos (entraba y volvía a salir).
    /// </summary>
    private static void AddSlotPlug(Tracked item, BoxCollider2D gate, GameObject hero, Vector3 center, float width, float height) {
        if (_terrainMask < 0) {
            _terrainMask = LayerMask.GetMask("Terrain");
        }

        // De su forma y no de `bounds`, que con la colisión apagada queda en cero
        var bounds = new Bounds(center, new Vector3(width, height, 0f));
        var heroCollider = hero.GetComponent<Collider2D>();
        var fromY = heroCollider != null ? heroCollider.bounds.center.y : hero.transform.position.y;
        if (fromY <= bounds.min.y || fromY >= bounds.max.y) {
            return;
        }

        // A cada lado, el primer suelo desde el borde de la reja hacia fuera (la ranura puede ser más ancha que ella)
        var floor = float.MaxValue;
        var left = bounds.min.x;
        var right = bounds.max.x;
        var found = 0;
        for (var side = -1; side <= 1; side += 2) {
            foreach (var step in PlugProbeSteps) {
                var x = side < 0 ? bounds.min.x - step : bounds.max.x + step;
                var hit = Physics2D.Raycast(new Vector2(x, fromY), Vector2.down, fromY - bounds.min.y + 0.5f, _terrainMask);
                if (hit.collider == null || hit.collider == gate || hit.point.y <= bounds.min.y + 0.05f) {
                    continue;
                }

                floor = Mathf.Min(floor, hit.point.y);
                if (side < 0) {
                    left = x;
                } else {
                    right = x;
                }

                found++;
                break;
            }
        }

        if (found == 0) {
            if (!item.PlugFailLogged) {
                item.PlugFailLogged = true;
                Log.Info($"Reja {item.Fsm.gameObject.name}: no se encontró suelo a sus lados (y {bounds.min.y:0.00}..{fromY:0.00}); " +
                         "su ranura queda sin tapar");
            }

            return;
        }

        var plug = new GameObject("HKMP Gate Slot Plug") { layer = gate.gameObject.layer };
        plug.transform.position = new Vector3((left + right) * 0.5f, (bounds.min.y + floor) * 0.5f, gate.transform.position.z);
        plug.AddComponent<BoxCollider2D>().size = new Vector2(right - left, floor - bounds.min.y);
        item.SlotPlug = plug;
        Log.Info($"Reja {item.Fsm.gameObject.name}: se tapa su ranura del suelo (x {left:0.00}..{right:0.00}) hasta y={floor:0.00} " +
                 "mientras se cruza");
    }

    private static void RestoreGate(Tracked item) {
        if (item.Passing) {
            item.Passing = false;
            if (item.Gate != null) {
                item.Gate.enabled = true;
            }

            RemoveEnemyBlocker(item);
            CloseOuterWall(item);
        }
    }

    private static void PrepareColosseumWall(Tracked item) {
        item.WallBox = item.Body.GetComponent<BoxCollider2D>();
        var name = item.Fsm.gameObject.name;
        item.WallInside = name.EndsWith(" L", StringComparison.Ordinal) ? 1 : name.EndsWith(" R", StringComparison.Ordinal) ? -1 : 0;
        var walls = item.Fsm.transform.parent;
        if (walls != null && walls.parent != null) {
            item.Trial = Array.Find(walls.parent.GetComponents<PlayMakerFSM>(), f => f.FsmName == "Manager");
        }
    }

    /// <summary>
    /// Las paredes y el techo del Coliseo vienen apagados y el juego los enciende una sola vez, al empezar la prueba («Init
    /// Cheer»). Quien entraba o volvía con ella empezada los tenía apagados: no los veía y los atravesaba. Aquí se encienden
    /// también en su PC en cuanto la prueba está en marcha.
    /// <para>
    /// Y como la reja (ver <see cref="UpdateGatePassage"/>), las de los lados dejan pasar hacia dentro al caballero que está
    /// fuera: si no, quien entra con ellas cerradas se quedaba entre la reja y la pared, sin poder ayudar ni levantar al otro.
    /// </para>
    /// </summary>
    private void UpdateColosseumWall(Tracked item) {
        var wall = item.Fsm.gameObject;
        if (!wall.activeSelf && item.Trial != null &&
            item.Trial.ActiveStateName is "Start Pause" or "Extra Title Pause" or "Waves Start") {
            wall.SetActive(true);
            Log.Info($"{wall.name}: encendida (la prueba ya había empezado al entrar en la sala)");
        }

        var hero = Knight.Instance;
        if (item.WallInside == 0 || item.WallBox == null || hero == null || !wall.activeInHierarchy) {
            return;
        }

        // De su forma y no de `bounds`, que con la colisión apagada queda en cero
        GateExtent(item.WallBox, out var width, out _);
        var center = item.WallBox.transform.TransformPoint(item.WallBox.offset);
        var along = (hero.transform.position.x - center.x) * item.WallInside;
        if (along > width * 0.5f + GateClearance) {
            RestoreWall(item);
        } else if (along < 0f && !item.Passing) {
            item.Passing = true;
            item.WallBox.enabled = false;
            AddEnemyBlocker(item, item.WallBox, hero.gameObject.layer);
        }
    }

    private static void RestoreWall(Tracked item) {
        if (item.Passing) {
            item.Passing = false;
            item.WallBox.enabled = true;
            RemoveEnemyBlocker(item);
        }
    }

    private static int Side(Vector3 position, Vector3 center, bool vertical) {
        var along = vertical ? position.x - center.x : position.y - center.y;
        return along > 0.05f ? 1 : along < -0.05f ? -1 : 0;
    }

    /// <summary>Si el caballero local va encima de la plataforma; cuando cambia, se avisa a los demás.</summary>
    private void UpdateAboard(Tracked item) {
        var hero = Knight.Instance;
        var aboard = false;
        if (hero != null && item.Platform != null) {
            var bounds = item.Platform.bounds;
            var position = hero.transform.position;
            aboard = position.x >= bounds.min.x - 0.3f && position.x <= bounds.max.x + 0.3f &&
                     position.y >= bounds.max.y - 1f && position.y <= bounds.max.y + 3.5f;
        }

        // Los que se fueron de la sala ya no van subidos
        for (var i = item.RemoteRiders.Count - 1; i >= 0; i--) {
            if (!InScene(item.RemoteRiders[i])) {
                item.RemoteRiders.RemoveAt(i);
            }
        }

        if (aboard == item.LocalAboard) {
            return;
        }

        item.LocalAboard = aboard;
        if (_session.CanSend) {
            var writer = _session.Begin(Aboard);
            writer.WriteUShort(_sceneHash);
            writer.WriteUInt(item.Id);
            writer.WriteBool(aboard);
            _session.End();
        }
    }

    private bool InScene(ushort playerId) {
        foreach (var player in _session.Players) {
            if (player.Id == playerId) {
                return player.Scene == _scene;
            }
        }

        return false;
    }

    private void OnAboard(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var aboard = reader.ReadBool();
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var item)) {
            return;
        }

        item.RemoteRiders.Remove(from.Id);
        if (aboard) {
            item.RemoteRiders.Add(from.Id);
        }
    }

    /// <summary>Cada estado del objeto que controla este PC, en el momento en que ocurre, a los demás.</summary>
    private void OnControlledSwitch(Tracked item, string state) {
        item.LastState = state;
        item.LastStateTime = Time.unscaledTime;
        if (!_session.CanSend || !IsController(item)) {
            return;
        }

        var writer = _session.Begin(ControllerState);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteString(state);
        _session.End();
    }

    /// <summary>
    /// El controlador envía las variables de su FSM cuando cambian (después del estado, en orden): así quien tome el
    /// control parte del piso real y no de uno viejo, que haría saltar el ascensor.
    /// </summary>
    private void SendVarsIfChanged(Tracked item) => SendVars(item, false);

    /// <summary>
    /// Las variables de una batalla antes de un paso de su cadena: solo para quien entre en ella desde otro estado (ver
    /// <see cref="TakeChainVars"/>). No se aplican al llegar: son las de antes del paso y pueden venir de quien la empieza
    /// tarde. Aplicadas, el contador de enemigos a 0 de quien entraba en la arena con la batalla en marcha terminaba la
    /// oleada de los demás con su enemigo vivo y sacaba la siguiente encima (issue #36, Centinela pesado de la Ciudad).
    /// </summary>
    private void SendChainVars(Tracked item) => SendVars(item, true);

    private void SendVars(Tracked item, bool chainOnly) {
        if (!_session.CanSend) {
            return;
        }

        var ints = item.Fsm.FsmVariables.IntVariables;
        var bools = item.Fsm.FsmVariables.BoolVariables;
        var changed = !item.VarsSent || chainOnly;
        for (var i = 0; i < ints.Length && i < MaxVars && !changed; i++) {
            changed = ints[i].Value != item.SentInts[i];
        }

        for (var i = 0; i < bools.Length && i < MaxVars && !changed; i++) {
            changed = bools[i].Value != item.SentBools[i];
        }

        if (!changed) {
            return;
        }

        // Las de la cadena no cuentan como enviadas: las del controlador siguen saliendo cuando cambian, como antes
        if (!chainOnly) {
            item.VarsSent = true;
        }

        var writer = _session.Begin(Vars);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteByte((byte) Math.Min(ints.Length, MaxVars));
        for (var i = 0; i < ints.Length && i < MaxVars; i++) {
            if (!chainOnly) {
                item.SentInts[i] = ints[i].Value;
            }

            writer.WriteInt(ints[i].Value);
        }

        writer.WriteByte((byte) Math.Min(bools.Length, MaxVars));
        for (var i = 0; i < bools.Length && i < MaxVars; i++) {
            if (!chainOnly) {
                item.SentBools[i] = bools[i].Value;
            }

            writer.WriteBool(bools[i].Value);
        }

        writer.WriteBool(chainOnly);
        _session.End();
    }

    private void OnVars(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        _byId.TryGetValue(id, out var item);
        if (sceneHash != _sceneHash || item?.Fsm == null) {
            item = null;
        }

        var intCount = Math.Min((int) reader.ReadByte(), MaxVars);
        for (var i = 0; i < intCount; i++) {
            ReadInts[i] = reader.ReadInt();
        }

        var boolCount = Math.Min((int) reader.ReadByte(), MaxVars);
        for (var i = 0; i < boolCount; i++) {
            ReadBools[i] = reader.ReadBool();
        }

        var chainOnly = reader.ReadBool();

        // Las de una batalla se guardan siempre, para el próximo paso de su cadena (ver OnTransition); las que van antes
        // de un paso, solo para eso (ver SendChainVars)
        var chain = item != null && SharesBattleVars(item) ? item : null;
        if (item != null && (chainOnly || !AcceptFrom(item, from))) {
            item = null;
        }

        var ints = item?.Fsm.FsmVariables.IntVariables;
        var bools = item?.Fsm.FsmVariables.BoolVariables;
        for (var i = 0; i < intCount; i++) {
            if (ints != null && i < ints.Length) {
                ints[i].Value = ReadInts[i];
            }

            if (chain != null) {
                chain.ChainInts[i] = ReadInts[i];
            }
        }

        for (var i = 0; i < boolCount; i++) {
            if (bools != null && i < bools.Length) {
                bools[i].Value = ReadBools[i];
            }

            if (chain != null) {
                chain.ChainBools[i] = ReadBools[i];
            }
        }

        if (chain != null) {
            chain.ChainIntCount = Math.Min((int) intCount, MaxVars);
            chain.ChainBoolCount = Math.Min((int) boolCount, MaxVars);
            chain.ChainVarsFrom = from.Id;
        }

        // Si este PC toma el control más tarde, ya parte de estos valores; al dejar de ser copia se reenvían
        if (item != null) {
            item.VarsSent = false;
        }
    }

    private void OnControllerState(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var state = reader.ReadName(128);
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var item) || item.Fsm == null ||
            !AcceptFrom(item, from) || !item.Ready || item.Fsm.ActiveStateName == state) {
            return;
        }

        // Se pone el mismo estado en la copia (luces, cadenas, sonido); su posición la pone el flujo del controlador
        item.LastState = state;
        item.LastStateTime = Time.unscaledTime;
        ApplyRemoteState(item, state);
    }

    /// <summary>
    /// Un golpe local (salida del reposo) y toda su cadena hasta volver al reposo se copian, también las decisiones (p.
    /// ej. si el héroe estaba al alcance): el otro PC sigue la cadena paso a paso.
    /// </summary>
    private void OnLocalSwitch(Tracked item, string from, string state) {
        var now = Time.unscaledTime;
        item.LastState = state;
        item.LastStateTime = now;
        var send = false;
        if (ApplyingSavedState) {
            // Puesto como ya activado por lo que llegó de otro PC: no es un golpe de aquí
            item.LocalChain = false;
        } else if (!_executing && IsTollPress(item, state)) {
            // Pulsado por el caballero de aquí, aunque el compañero acabara de contestar que no: sin esto la pulsación no
            // hacía nada durante unos segundos (la copia comprobaba al caballero con sus acciones apagadas)
            item.RemoteChainUntil = 0f;
            item.LocalChain = true;
            send = true;
            Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: lo usa este jugador ({from} → {state}), se copia la cadena");
        } else if (now < item.RemoteChainUntil && (_executing || from == null || from != item.RestState)) {
            // Cadena que llegó de otro PC: no se devuelve. Un golpe de este jugador desde el reposo sí cuenta aunque acabe
            // de llegar la cadena de otro: el farol de la Compañía se enciende con golpes seguidos de los dos
        } else if (from != null && from == item.RestState) {
            item.LocalChain = true;
            send = true;
            if (!IsQuakeFloorToggle(item, from, state)) {
                Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: golpe en este PC ({from} → {state}), se copia la cadena");
            }
        } else if (item.LocalChain) {
            send = true;
        }

        if (state == item.RestState) {
            item.LocalChain = false;
        }

        if (IsTollMachine(item)) {
            item.TollInUse = Array.IndexOf(TollAskingStates, state) >= 0 && (item.TollInUse || send && state == TollPressedState);
        }

        // Lo que solo vale para el caballero de este PC no se copia (ver IsQuakeFloorToggle); la rotura que siga, sí
        if (IsQuakeFloorToggle(item, from, state)) {
            send = false;
        }

        if (!send || _session == null || !_session.CanSend || from == null) {
            return;
        }

        // En una batalla, antes de cada paso, sus variables (el contador de enemigos): quien la sigue desde otro estado (al
        // volver a la sala con la batalla en marcha) se saltaba el "Start" que lo pone a 1, la daba por ganada al instante
        // y la terminaba en todos, con las rejas abiertas y el enemigo vivo (issue #36, Guerrero de Alma del Alma de Sombra)
        if (SharesBattleVars(item)) {
            SendChainVars(item);
        }

        var writer = _session.Begin(Transition);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteString(from);
        writer.WriteString(state);
        _session.End();
    }

    private void OnTransition(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var fromState = reader.ReadName(128);
        var state = reader.ReadName(128);
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var item) || item.Fsm == null ||
            IsQuakeFloorToggle(item, fromState, state)) {
            return;
        }

        if (item.ArenaLeftAt != null) {
            var active = item.Fsm.ActiveStateName;
            // Puesta al día (de un estado a sí mismo) cuando aquí ya se está en él: repetirlo volvería a sacar la oleada
            if (fromState == state && active == state) {
                return;
            }

            // Quien vuelve a la sala (o llega tarde) y pisa la zona de la arena la arrancaba de nuevo en todos: las oleadas
            // ya vencidas volvían y se quedaban esperando enemigos muertos, y el Señor Desleal no salía nunca (o, en su
            // oleada, las rejas no se abrían al vencerlo). Su cadena no se sigue: se le contesta con el estado de aquí
            if (fromState != state && IsBehind(item, fromState)) {
                Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: {from.Name} va por detrás ({fromState} → {state}, " +
                         $"aquí {active}); se le pone al día");
                SendArenaCatchUp(item, active);
                return;
            }
        }

        if (item.TollInUse && !YieldToll(item, from, state)) {
            return;
        }

        // Se sigue la cadena del otro PC paso a paso (también si aquí ya volvió al reposo o va por otro paso). Un estado
        // que vuelve a sí mismo (un segundo golpe aún en "Hit") también: antes se saltaba y los contadores se desviaban
        item.RemoteChainUntil = Time.unscaledTime + 3f;
        item.LocalChain = false;
        if (item.Fsm.ActiveStateName == state && fromState != state) {
            return;
        }

        // Ya pasó por ahí sola desde el último paso recibido: repetirlo hacía dos veces sus acciones (avisos a puertas,
        // sonidos, contadores)
        if (item.SelfVisited != null && item.SelfVisited.Remove(state)) {
            item.LastState = state;
            item.LastStateTime = Time.unscaledTime;
            return;
        }

        // Lo copiado no se vuelve a enviar ni encadena solo: el siguiente paso también llega de allí
        item.LastState = state;
        item.LastStateTime = Time.unscaledTime;
        if (SharesBattleVars(item) && item.Fsm.ActiveStateName != fromState) {
            TakeChainVars(item, from);
        }

        if (TestMode) {
            Log.Info($"[TEST] {item.Fsm.gameObject.name}/{item.Fsm.FsmName}: paso de la cadena de {from.Name} " +
                     $"({item.Fsm.ActiveStateName} → {state})");
        }

        ApplyRemoteState(item, state);
    }

    /// <summary>Un peaje (puerta, ascensor o banco): su máquina le quita el control al caballero que la usa y le pregunta.</summary>
    private static bool IsTollMachine(Tracked item) => item.Fsm.FsmName is "Toll Machine" or "Toll Machine Bench";

    /// <summary>El caballero de este PC pulsa para usar un peaje (a ese estado solo se llega con su botón).</summary>
    private static bool IsTollPress(Tracked item, string state) => state == TollPressedState && IsTollMachine(item);

    private const string TollPressedState = "Can Inspect?";
    private const string TollPaidState = "Yes";

    /// <summary>Estados de un peaje desde que se pulsa hasta que se contesta.</summary>
    private static readonly string[] TollAskingStates = {
        TollPressedState, "Take Control", "Check Proximity", "Move Hero Right", "Move Hero Left", "Turn Hero Left",
        "Turn Hero Right", "Box Up", "Send Text"
    };

    /// <summary>
    /// Dos jugadores usan el mismo peaje a la vez (los dos pulsaron antes de que llegara el paso del otro). Se lo queda el
    /// de id más bajo y el otro lo suelta y recupera el control. Antes cada máquina se ponía a seguir a la del otro: nadie
    /// veía la pregunta y los dos caballeros se quedaban quietos. Si el otro ya pagó, siempre se sigue lo suyo.
    /// Devuelve si se sigue el paso del otro.
    /// </summary>
    private bool YieldToll(Tracked item, SessionPlayer from, string state) {
        var name = $"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}";
        if (_session != null && from.Id > _session.LocalId && state != TollPaidState) {
            Log.Info($"{name}: {from.Name} lo usa a la vez ({state}); se lo queda este jugador (id más bajo)");
            return false;
        }

        item.TollInUse = false;
        Log.Info($"{name}: {from.Name} lo usa a la vez ({state}); este jugador lo suelta ({item.Fsm.ActiveStateName})");
        if (state == TollPaidState) {
            // La pregunta la cierra TollOnce, con su aviso
            return true;
        }

        if (!Features.PartnerConversations.CloseOpenBoxes()) {
            Features.PartnerConversations.GiveControlBack(_session);
        }

        return true;
    }

    /// <summary>
    /// Batallas cuyas variables (el contador de enemigos) van con su cadena: las de arena y las escenas de batalla
    /// guardables del juego (FSM "Battle Control", como la del Guerrero de Alma del Alma de Sombra), que se siguen como
    /// objetos con golpe propio.
    /// </summary>
    private static bool SharesBattleVars(Tracked item) => item.Battle || item.Fsm != null && item.Fsm.FsmName == BattleControlFsm;

    private const string BattleControlFsm = "Battle Control";

    /// <summary>
    /// Una batalla que entra en la cadena de otro PC desde otro estado (al volver a la sala con ella en marcha) se salta
    /// los pasos que ponen sus variables: su "Start" pone a 1 el contador de enemigos, y con 0 "Battling" la daba por
    /// ganada al instante y la terminaba en todos, con las rejas abiertas y el enemigo vivo. Toma las que llegaron con el
    /// paso.
    /// </summary>
    private static void TakeChainVars(Tracked item, SessionPlayer from) {
        if (item.ChainIntCount < 0 || item.ChainVarsFrom != from.Id) {
            return;
        }

        var ints = item.Fsm.FsmVariables.IntVariables;
        var bools = item.Fsm.FsmVariables.BoolVariables;
        for (var i = 0; i < item.ChainIntCount && i < ints.Length; i++) {
            ints[i].Value = item.ChainInts[i];
        }

        for (var i = 0; i < item.ChainBoolCount && i < bools.Length; i++) {
            bools[i].Value = item.ChainBools[i];
        }

        Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: entra en la batalla de {from.Name} con sus variables " +
                 $"[{string.Join(", ", Array.ConvertAll(ints, v => $"{v.Name}={v.Value}"))}]");
    }

    /// <summary>
    /// El suelo que se rompe con el picado (quake_floor) se vuelve atravesable (Solid → Transient) con el QUAKE FALL START
    /// del caballero que cae en picado y sólido otra vez con su QUAKE FALL END: es de cada caballero, no del suelo. Antes se
    /// copiaba: si el compañero caía en picado en cualquier sitio, aquí todos esos suelos se volvían atravesables y el
    /// caballero que estaba encima se caía; y si su Transient → Solid llegaba mientras este caía en picado, el suelo volvía a
    /// ser sólido a mitad del picado y no se rompía (issue #35, Borde del Reino). La rotura sí se copia.
    /// </summary>
    private static bool IsQuakeFloorToggle(Tracked item, string from, string to) =>
        item.Fsm.FsmName == QuakeFloorFsm &&
        (from == QuakeFloorSolid && to == QuakeFloorTransient || from == QuakeFloorTransient && to == QuakeFloorSolid);

    /// <summary>
    /// Si la cadena que llega arranca de un estado de la arena que este PC dejó hace rato (no en el mismo instante, que
    /// sería solo el retraso de la red): quien la manda va por detrás.
    /// </summary>
    private static bool IsBehind(Tracked item, string fromState) =>
        item.Fsm.ActiveStateName != fromState && item.ArenaLeftAt.TryGetValue(fromState, out var left) &&
        Time.unscaledTime - left >= ArenaBehindSeconds;

    /// <summary>El estado de la arena de aquí, como paso a sí mismo: quien va por detrás salta a él (ver <see cref="OnTransition"/>).</summary>
    private void SendArenaCatchUp(Tracked item, string state) {
        if (_session == null || !_session.CanSend || string.IsNullOrEmpty(state)) {
            return;
        }

        var writer = _session.Begin(Transition);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteString(state);
        writer.WriteString(state);
        _session.End();
    }

    /// <summary>
    /// Estado al que salta una copia que se perdió los pasos del controlador. Un controlador de batalla, al mismo. Una
    /// reja, a su cierre o a su apertura (el estado que pone su colisión y su animación: "Close 2" o "Double Close"
    /// solos no la harían sólida). Los ascensores no: su piso llega con su posición.
    /// </summary>
    private static string CatchUpState(Tracked item, string remote) {
        if (item.Battle) {
            return HasState(item, remote) ? remote : null;
        }

        if (item.Gate == null) {
            return null;
        }

        var remoteClosed = remote.IndexOf("Close", StringComparison.Ordinal) >= 0;
        var localClosed = item.Fsm.ActiveStateName.IndexOf("Close", StringComparison.Ordinal) >= 0;
        if (remoteClosed == localClosed) {
            return null;
        }

        // Las de batalla cierran con "Close 1"; las de los sueños, con "Close"
        var target = remoteClosed ? HasState(item, "Close 1") ? "Close 1" : "Close" : "Open";
        return HasState(item, target) ? target : null;
    }

    private static bool IsColosseumWall(PlayMakerFSM fsm) =>
        fsm.FsmName == ColosseumWallFsm && fsm.gameObject.name.StartsWith(ColosseumWallName, StringComparison.Ordinal);

    private static bool HasState(Tracked item, string name) => Array.Exists(item.Fsm.FsmStates, s => s.Name == name);

    /// <summary>Variables del objeto quieto en el controlador (piso actual...), para que el siguiente que lo use parta igual.</summary>
    private void SendPose(Tracked item) {
        var ints = item.Fsm.FsmVariables.IntVariables;
        var bools = item.Fsm.FsmVariables.BoolVariables;
        var writer = _session.Begin(Pose);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(item.Id);
        writer.WriteString(item.LastState ?? string.Empty);
        writer.WriteByte((byte) Math.Min(ints.Length, 32));
        for (var i = 0; i < ints.Length && i < 32; i++) {
            writer.WriteInt(ints[i].Value);
        }

        writer.WriteByte((byte) Math.Min(bools.Length, 32));
        for (var i = 0; i < bools.Length && i < 32; i++) {
            writer.WriteBool(bools[i].Value);
        }

        _session.End();
    }

    private void OnPose(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var state = reader.ReadName(128);
        if (sceneHash != _sceneHash || !_byId.TryGetValue(id, out var item) || item.Fsm == null ||
            !AcceptFrom(item, from)) {
            return;
        }

        // Solo si aquí también está quieto en el mismo estado (si se está moviendo, ya llegará)
        var localStill = Time.unscaledTime - item.LastStateTime >= StillSeconds;
        var still = item.Fsm.ActiveStateName == state && localStill;

        // Quieto allí en otro estado: este PC entró (o volvió) a mitad del combate y se perdió sus pasos
        // No si aquí está apagado: la reja que el juego quita al volver a entrar con el jefe ya vencido (Señor Traidor)
        // se ponía al día con la cerrada del otro PC cada vez que llegaba su estado, sin fin
        var catchUp = item.Ready && localStill && !IsController(item) && state.Length > 0 && item.Fsm.ActiveStateName != state &&
                      item.Fsm.gameObject.activeInHierarchy
            ? CatchUpState(item, state)
            : null;
        // Una batalla puesta al día también toma sus variables (el contador de enemigos que pone su "Start", que aquí no
        // pasó), y antes del estado: "Battling" mira el contador al entrar y con 0 la daba por ganada
        var takeVars = still || catchUp != null && SharesBattleVars(item);
        var ints = item.Fsm.FsmVariables.IntVariables;
        var bools = item.Fsm.FsmVariables.BoolVariables;
        var intCount = reader.ReadByte();
        for (var i = 0; i < intCount; i++) {
            var value = reader.ReadInt();
            if (takeVars && i < ints.Length) {
                ints[i].Value = value;
            }
        }

        var boolCount = reader.ReadByte();
        for (var i = 0; i < boolCount; i++) {
            var value = reader.ReadBool();
            if (takeVars && i < bools.Length) {
                bools[i].Value = value;
            }
        }

        if (catchUp != null) {
            Log.Info($"{item.Fsm.gameObject.name}/{item.Fsm.FsmName}: se pone al día en {catchUp} (allí {state})");
            item.LastState = catchUp;
            item.LastStateTime = Time.unscaledTime;
            ApplyRemoteState(item, catchUp);
        }
    }

    // =====================================================================================================
    // Diagnóstico
    // =====================================================================================================

    public IEnumerable<string> Describe() {
        foreach (var item in _tracked) {
            if (item.Fsm != null) {
                var p = item.Fsm.transform.position;
                var control = item.CopyTransitions
                    ? string.Empty
                    : $" control={(IsController(item) ? "aquí" : item.Controller.ToString())} lista={(item.Ready ? "sí" : "no")}" +
                      $" retenido={item.HeldTo ?? "-"} subido={(item.LocalAboard ? "sí" : "no")}" +
                      $" otros=[{string.Join(",", item.RemoteRiders)}] vars=[" +
                      string.Join(",", Array.ConvertAll(item.Fsm.FsmVariables.IntVariables, v => $"{v.Name}={v.Value}")) + "]";
                var bools = string.Join(",", Array.ConvertAll(item.Fsm.FsmVariables.BoolVariables, v => $"{v.Name}={v.Value}"));
                if (item.Gate != null) {
                    var b = item.Gate.bounds;
                    control += $" reja=[dentro={item.InsideSign} pasa={(item.Passing ? "sí" : "no")} " +
                               $"colisión={(item.Gate.enabled ? "sí" : "no")} x={b.min.x:0.00}..{b.max.x:0.00} y={b.min.y:0.00}..{b.max.y:0.00}]";
                }

                yield return $"{item.Fsm.gameObject.name}/{item.Fsm.FsmName} id={item.Id:x8} estado={item.Fsm.ActiveStateName} " +
                             $"pos=({p.x:0.00},{p.y:0.00}){control} bools=[{bools}]";
            }
        }
    }

    /// <summary>Envía una orden a un objeto como si viniera de su palanca o botón en este PC.</summary>
    public bool TestSendEvent(string namePrefix, string eventName) {
        // "objeto/FSM" para elegir una FSM concreta de un objeto con varias
        var slash = namePrefix.IndexOf('/');
        var fsmName = slash >= 0 ? namePrefix.Substring(slash + 1) : null;
        namePrefix = slash >= 0 ? namePrefix.Substring(0, slash) : namePrefix;
        foreach (var item in _tracked) {
            if (item.Fsm != null && item.Fsm.gameObject.name.StartsWith(namePrefix, StringComparison.Ordinal) &&
                (fsmName == null || item.Fsm.FsmName == fsmName)) {
                TakeControl(item, "prueba");
                _executing = true;
                try {
                    item.Fsm.SendEvent(eventName);
                } finally {
                    _executing = false;
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Si la FSM la lleva este PC: la controla o nadie de la sala la controla y este PC es el dueño de la sala. Las que no
    /// son de un objeto compartido, siempre.
    /// </summary>
    public static bool RunsHere(PlayMakerFSM fsm) {
        var sync = _active;
        return sync == null || fsm == null || !sync._byFsm.TryGetValue(fsm.Fsm, out var item) || item.CopyTransitions ||
               sync.IsController(item);
    }

    /// <summary>
    /// Este PC toma el control de la FSM (si es de un objeto compartido) y hace con ella lo que diga <paramref name="act"/>
    /// (un evento, un estado), como lo haría su propia lógica: los demás lo copian. Para lo que el juego no hace solo en
    /// coop, como el tranvía de una estación que se va mientras alguien se queda en ella.
    /// </summary>
    public static void DriveHere(PlayMakerFSM fsm, string reason, Action act) {
        var sync = _active;
        if (sync != null && fsm != null && sync._byFsm.TryGetValue(fsm.Fsm, out var item)) {
            sync.TakeControl(item, reason);
        }

        var was = _executing;
        _executing = true;
        try {
            act();
        } finally {
            _executing = was;
        }
    }

    /// <summary>
    /// Este PC toma el control del objeto y pone su FSM en ese estado, que se copia a los demás como cualquier otro
    /// (para saltar oleadas del Coliseo hasta su jefe final).
    /// </summary>
    public bool TestSetState(string namePrefix, string stateName) {
        var slash = namePrefix.IndexOf('/');
        var fsmName = slash >= 0 ? namePrefix.Substring(slash + 1) : null;
        namePrefix = slash >= 0 ? namePrefix.Substring(0, slash) : namePrefix;
        foreach (var item in _tracked) {
            if (item.Fsm != null && item.Fsm.gameObject.name.StartsWith(namePrefix, StringComparison.Ordinal) &&
                (fsmName == null || item.Fsm.FsmName == fsmName)) {
                TakeControl(item, "prueba");
                _executing = true;
                try {
                    item.Fsm.SetState(stateName);
                } finally {
                    _executing = false;
                }

                return true;
            }
        }

        return false;
    }
}
