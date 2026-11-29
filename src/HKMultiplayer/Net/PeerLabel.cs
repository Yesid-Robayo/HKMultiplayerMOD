using System;
using System.Net;

namespace HKMultiplayer.Net;

/// <summary>
/// Nombre de un par para el log en lugar de su IP: el log no debe llevar direcciones (el jugador lo adjunta a los
/// issues). La etiqueta es la misma para la misma dirección durante toda la sesión del juego, así que se puede seguir a
/// un par por el log, pero cambia en cada arranque y no permite recuperar la IP.
/// </summary>
internal static class PeerLabel {
    private static readonly uint Salt = (uint) new Random().Next() ^ (uint) Environment.TickCount;

    public static string Of(EndPoint endPoint) {
        if (endPoint == null) {
            return "par ?";
        }

        // FNV-1a sobre la sal y la dirección: no es criptográfico, solo para que no se pueda leer la IP en el log
        var hash = 2166136261u ^ Salt;
        foreach (var c in endPoint.ToString()) {
            hash = (hash ^ c) * 16777619u;
        }

        return $"par {hash & 0xFFFF:x4}";
    }
}
