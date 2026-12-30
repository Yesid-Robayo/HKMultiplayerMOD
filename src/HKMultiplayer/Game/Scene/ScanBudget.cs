using System.Diagnostics;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Reparte entre varios frames los repasos de la sala (objetos, personajes, rompibles). Cada búsqueda recorre la escena
/// entera (1–3 ms cada una en un PC normal) y, todas juntas al entrar en una sala, pasaban de 100 ms en un PC lento. Cada
/// sistema repasa por pasos y pregunta aquí si queda tiempo en este frame; si no, sigue en el siguiente. El primer paso
/// de cada frame siempre va, para que ningún repaso se quede parado. Lo que llega de otro PC para un objeto que aún no se
/// encontró espera en la cola de cada sistema, como antes de cargar la sala.
/// </summary>
internal static class ScanBudget {
    /// <summary>
    /// Con el juego a la vista, tiempo ya gastado en este frame a partir del cual no se empieza otro paso: con el más largo
    /// (unos 2,5 ms) el frame no pasa de 4.
    /// </summary>
    private const double BudgetMs = 1.5;

    /// <summary>Lo mismo con la pantalla en negro, donde conviene adelantar todo lo posible.</summary>
    private const double HiddenBudgetMs = 12.0;

    private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;
    private static int _frame = -1;
    private static long _spent;
    private static int _fsmFrame = -1;
    private static PlayMakerFSM[] _fsms;

    /// <summary>Si queda tiempo de repaso en este frame (siempre en el primer paso del frame).</summary>
    public static bool HasTime() {
        NewFrame();
        var spent = _spent * MsPerTick;
        return spent < BudgetMs || spent < HiddenBudgetMs && !Util.FrameCost.IsVisible();
    }

    /// <summary>Marca el principio de un paso; se cierra con <see cref="End"/>.</summary>
    public static long Begin() {
        NewFrame();
        return Stopwatch.GetTimestamp();
    }

    public static void End(long start) => _spent += Stopwatch.GetTimestamp() - start;

    /// <summary>
    /// Todas las FSM de la escena, inactivas incluidas: una sola búsqueda por frame para todos los sistemas que las
    /// repasan (antes la hacía cada uno). No se modifica el array devuelto.
    /// </summary>
    public static PlayMakerFSM[] Fsms() {
        var frame = Time.frameCount;
        if (_fsms == null || _fsmFrame != frame) {
            var step = Util.FrameCost.Now;
            _fsms = HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Util.FrameCost.Step("buscar FSM", step);
            _fsmFrame = frame;
        }

        return _fsms;
    }

    private static void NewFrame() {
        var frame = Time.frameCount;
        if (frame != _frame) {
            _frame = frame;
            _spent = 0;
        }
    }
}
