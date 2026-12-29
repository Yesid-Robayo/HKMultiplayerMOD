using System;
using System.Collections.Generic;

namespace HKMultiplayer.Settings;

/// <summary>
/// Ajustes que se guardan entre partidas (archivo de ajustes globales de la Modding API, en la carpeta de datos del
/// juego de cada jugador).
/// </summary>
public sealed class GlobalSettings {
    /// <summary>Puerto por defecto para hostear.</summary>
    public const int DefaultPort = 26950;

    /// <summary>Nombre con el que te ven los demás.</summary>
    public string PlayerName { get; set; } = "Caballero";

    /// <summary>Última dirección a la que te uniste.</summary>
    public string LastAddress { get; set; } = "127.0.0.1";

    /// <summary>Puerto del host (para hostear y para unirse).</summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>
    /// Identifica a tu personaje en los mundos de otros (se crea sola la primera vez). No es una contraseña: solo
    /// sirve para que el host sepa qué personaje es el tuyo al volver a unirte.
    /// </summary>
    public string PlayerKey { get; set; } = string.Empty;

    /// <summary>Skin propia: nombre de su carpeta (vacío = el caballero normal).</summary>
    public string SkinName { get; set; } = string.Empty;

    /// <summary>Si en este PC se ven las skins de los demás (si no, se les ve con el caballero normal).</summary>
    public bool ShowOthersSkins { get; set; } = true;

    /// <summary>
    /// Color propio de la capa, para que los compañeros se distingan en combate (lo ven todos, también el propio). Sin
    /// tono, la del juego. Con una skin puesta no se usa: la skin ya distingue.
    /// </summary>
    public KnightColor CloakColor { get; set; } = new();

    /// <summary>
    /// Si al abrir el juego se mira en GitHub si hay una versión nueva del mod (una consulta a la lista pública de
    /// versiones, sin datos del jugador).
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Otra lista de versiones con el mismo formato que la de GitHub (vacía: la de GitHub). Solo https, o http en este
    /// mismo PC (127.0.0.1). Sirve para una réplica; lo que se instale desde ella tiene que venir firmado igual.
    /// </summary>
    public string ReleasesFeed { get; set; } = string.Empty;

    /// <summary>La versión del mod de la última vez que se abrió el juego (para avisar de que se actualizó).</summary>
    public string LastRunVersion { get; set; } = string.Empty;

    /// <summary>
    /// Quién puede entrar por Steam en las partidas que hosteas: <see cref="SteamAccessFriends"/> (cualquier amigo de
    /// Steam, con "Unirse" en su lista de amigos o en el menú Multijugador), <see cref="SteamAccessInvited"/> (solo a
    /// quien invites desde la pausa) o <see cref="SteamAccessNobody"/> (la partida no se abre por Steam, solo por IP).
    /// </summary>
    public int SteamAccess { get; set; } = SteamAccessFriends;

    /// <summary>
    /// Cuántos jugadores caben en las partidas que hosteas, tú incluido: de <see cref="StablePlayers"/> a
    /// <see cref="MaxPlayersLimit"/> (por defecto, para que el host no tenga que tocar nada). Más de
    /// <see cref="StablePlayers"/> es experimental: la red, el panel y la dificultad están pensados y probados sobre todo
    /// para 4, y al pasar de 4 en la partida sale un aviso.
    /// </summary>
    public int MaxPlayers { get; set; } = MaxPlayersLimit;

    public const int StablePlayers = 4;
    public const int MaxPlayersLimit = 8;

    /// <summary>El máximo guardado, dentro de lo permitido (un archivo editado a mano no puede pedir 50).</summary>
    public int ClampedMaxPlayers => MaxPlayers < StablePlayers ? StablePlayers : MaxPlayers > MaxPlayersLimit ? MaxPlayersLimit : MaxPlayers;

    /// <summary>
    /// Volumen de los sonidos de revivir en este PC, en % del sonido normal del juego (100 = como curarse con Focus): la
    /// carga mientras se revive o te reviven y el sonido al levantarse. Lo elige cada jugador, porque a cada uno le
    /// suena distinto según su equipo y el resto del sonido de la partida.
    /// </summary>
    public int ReviveVolume { get; set; } = 200;

    /// <summary>
    /// Si en este PC las teclas 1 a 4 y L3/R3 con el stick derecho envían mensajes rápidos (<c>Game.Features.QuickChat</c>). Para
    /// quien no los quiere (issue #24). Los mensajes de los demás se siguen viendo.
    /// </summary>
    public bool QuickMessages { get; set; } = true;

    /// <summary>Qué avisos de conexión se ven en este PC: 0 todos, 1 solo los cortes, 2 ninguno (<c>Game.Features.ConnectionHud</c>).</summary>
    public int ConnectionWarnings { get; set; }

    /// <summary>
    /// Últimas partidas por IP en las que entró este jugador, la más reciente primero (como mucho
    /// <see cref="MaxRecentGames"/>): para volver con un clic sin escribir otra vez la dirección ni el código. Se guardan
    /// solo en este PC.
    /// </summary>
    public List<RecentGame> RecentGames { get; set; } = new();

    public const int MaxRecentGames = 3;

    public const int SteamAccessFriends = 0;
    public const int SteamAccessInvited = 1;
    public const int SteamAccessNobody = 2;
}

/// <summary>
/// Color de la capa elegido en el menú: uno de la lista (<c>Game.Features.CloakColors</c>) y un tono más oscuro o más
/// claro. Se guarda por su nombre y no en RGB para que el menú vuelva a mostrar lo elegido.
/// </summary>
public sealed class KnightColor {
    /// <summary>Color de la lista por su nombre en inglés (red, blue...); vacío = la capa del juego.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Tono: de -2 (muy oscuro) a 2 (muy claro); 0 = el color tal cual.</summary>
    public int Shade { get; set; }

    /// <summary>Si se usa la capa del juego.</summary>
    public bool IsOriginal => string.IsNullOrEmpty(Name);
}

/// <summary>Una partida por IP en la que entró este jugador (ver <see cref="GlobalSettings.RecentGames"/>).</summary>
public sealed class RecentGame {
    /// <summary>Dirección del host.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>Puerto del host.</summary>
    public int Port { get; set; } = GlobalSettings.DefaultPort;

    /// <summary>Código de la partida (sin guion), el mismo cada vez que el host abre ese mundo.</summary>
    public string RoomCode { get; set; } = string.Empty;

    /// <summary>Nombre del host al entrar (solo para el botón).</summary>
    public string HostName { get; set; } = string.Empty;

    /// <summary>Cuándo se entró por última vez (UTC).</summary>
    public DateTime LastPlayed { get; set; }
}
