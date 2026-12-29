using System;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Con qué versión de Hollow Knight se juega cada mundo coop. El mod existe para más de una, y todas guardan en la misma
/// carpeta: abrir en una el mundo de otra puede dejarlo con salas y datos que la otra no tiene, así que cada mundo lleva la
/// suya (<see cref="CoopWorldInfo.GameVersion"/>) y solo se abre con ella.
/// </summary>
internal static class GameBuild {
    /// <summary>La de este juego.</summary>
    public const string Current = Constants.GAME_VERSION;

    /// <summary>La de los mundos sin marca: hasta la 0.63.0 el mod solo existía para esta.</summary>
    private const string Unmarked = "1.5.12620";

    private static readonly string[] Known = { Unmarked, "1.5.78.11833" };

    public static string Of(CoopWorldInfo world) => string.IsNullOrEmpty(world.GameVersion) ? Unmarked : world.GameVersion;

    /// <summary>Si este juego puede abrir el mundo (uno recién creado, sin guardar, vale para cualquiera).</summary>
    public static bool CanOpen(CoopWorldInfo world) => world.IsNew || Of(world) == Current;

    /// <summary>La marca de un mundo sin ficha, por la versión escrita en su partida; null si no es de las conocidas.</summary>
    public static string FromSave(string version) => Array.IndexOf(Known, version) >= 0 ? version : null;
}
