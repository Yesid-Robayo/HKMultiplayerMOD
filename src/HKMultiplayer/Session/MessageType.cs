using HKMultiplayer.Net;

namespace HKMultiplayer.Session;

/// <summary>
/// Tipos de mensaje de la sesión y de las capas de juego (primer byte de cada mensaje, desde 16). Cómo se envía cada
/// uno (fiable o no) y a quién lo reenvía el servidor está en <see cref="MessageRoutes"/>.
/// </summary>
public enum MessageType : byte {
    // ---- Sesión (servidor → clientes, sin remitente) ----

    /// <summary>Al unirse: id propio y lista de jugadores ya conectados con su sala.</summary>
    Welcome = 16,

    /// <summary>Un jugador se unió.</summary>
    PlayerJoined = 17,

    /// <summary>Un jugador se fue.</summary>
    PlayerLeft = 18,

    /// <summary>Un jugador cambió de sala.</summary>
    PlayerScene = 19,

    /// <summary>Cambió quién manda en una sala.</summary>
    SceneOwner = 20,

    /// <summary>Latencia de cada jugador con el host (cada segundo).</summary>
    Pings = 21,

    // ---- Sesión (cliente → servidor) ----

    /// <summary>El jugador local entró en otra sala.</summary>
    EnterScene = 24,

    // ---- Juego (con remitente al reenviarse) ----

    /// <summary>Estado continuo del jugador (posición, animación...).</summary>
    PlayerState = 32,

    /// <summary>Evento del jugador (efectos, golpes recibidos...).</summary>
    PlayerEvent = 33,

    /// <summary>Acompañantes del jugador (crías, tejedoras, Grimmchild): dónde están y qué sprite muestran.</summary>
    PlayerCompanions = 34,

    /// <summary>Primer tipo libre para las capas de juego.</summary>
    FirstGameType = 40
}

/// <summary>A quién reenvía el servidor un mensaje que le llega de un jugador.</summary>
public enum Route : byte {
    /// <summary>Solo lo procesa el servidor.</summary>
    Server,

    /// <summary>A los demás jugadores que están en la misma sala que quien lo envió.</summary>
    SameScene,

    /// <summary>A todos los demás jugadores.</summary>
    Everyone,

    /// <summary>Al jugador que manda en la sala de quien lo envió (p. ej. golpes a enemigos).</summary>
    SceneOwner
}

/// <summary>
/// Cómo viaja cada tipo de mensaje: fiable (y por qué canal) o no fiable, y a quién se reenvía. Las capas de juego
/// registran sus tipos al iniciar; los no registrados solo los procesa el servidor y van por el canal fiable de mundo.
/// </summary>
public static class MessageRoutes {
    private static readonly Route[] Routes = new Route[256];
    private static readonly bool[] Unreliable = new bool[256];
    private static readonly ReliableChannel[] Channels = new ReliableChannel[256];

    static MessageRoutes() {
        for (var i = 0; i < Channels.Length; i++) {
            Channels[i] = ReliableChannel.World;
        }

        Register(MessageType.PlayerState, Route.SameScene, reliable: false);
        Register(MessageType.PlayerEvent, Route.SameScene, ReliableChannel.Combat);
        // Sin registro explícito, la sesión (Welcome, PlayerJoined, EnterScene, SceneOwner...) va por Mundo
        Register(MessageType.PlayerCompanions, Route.SameScene, reliable: false);
    }

    public static void Register(MessageType type, Route route, bool reliable) {
        Routes[(byte) type] = route;
        Unreliable[(byte) type] = !reliable;
        Channels[(byte) type] = ReliableChannel.World;
    }

    /// <summary>
    /// Registra un tipo fiable. Todo lo que no es una transferencia grande va por el mismo canal ordenado que la sesión:
    /// casi todo depende de quién está en qué sala y de quién manda en ella (EnterScene, SceneOwner, Welcome), y entre
    /// canales distintos no hay orden. Con canales separados, un EnemyControl llegaba antes que su SceneOwner y se
    /// descartaba, el host reenviaba a la sala vieja lo que el invitado mandó al entrar en otra y las sombras se perdían al
    /// unirse. El canal pedido se conserva como categoría para cuando haya una barrera de orden entre canales.
    /// </summary>
    public static void Register(MessageType type, Route route, ReliableChannel channel) {
        Routes[(byte) type] = route;
        Unreliable[(byte) type] = false;
        Channels[(byte) type] = channel == ReliableChannel.Bulk ? ReliableChannel.Bulk : ReliableChannel.World;
    }

    public static Route RouteOf(byte type) => Routes[type];

    public static bool IsReliable(byte type) => !Unreliable[type];

    public static ReliableChannel ChannelOf(byte type) => Channels[type];
}
