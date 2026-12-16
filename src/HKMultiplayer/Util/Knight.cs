namespace HKMultiplayer.Util;

/// <summary>
/// El caballero de este PC, o null si no hay. Sustituye a <c>Knight.Instance</c>: fuera de una partida (menú del
/// título, sala de espera) aquel busca entre todos los objetos y escribe un error en el registro del juego en cada
/// llamada, y con una sesión abierta el mod lo pregunta cientos de veces por frame (bajaba el menú a unos 45 FPS). El
/// caballero se apunta solo al despertar, así que basta con leerlo; uno ya destruido cuenta como null.
/// </summary>
internal static class Knight {
    internal static HeroController Instance {
        get {
            var hero = HeroController.UnsafeInstance;
            return hero != null ? hero : null;
        }
    }
}
