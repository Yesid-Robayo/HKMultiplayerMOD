using System;
using System.Diagnostics;
using System.Text;

namespace HKMultiplayer.Util;

/// <summary>
/// Cuánto tarda el mod en cada frame, por partes. Sirve para saber si un tirón es del mod o del PC: si una parte del mod
/// pasa de <see cref="SlowFrameMs"/> en un frame, queda en el registro con el desglose (como mucho cada 10 s). Medir
/// cuesta unas decenas de nanosegundos por parte.
/// </summary>
internal static class FrameCost {
    public enum Part {
        /// <summary>Lo del Update del mod (mundo, progreso compartido, menús, reconexión).</summary>
        Update,
        Room,
        LocalState,
        Network,
        PlayersEnemies,
        Revive,
        Hud,
        Features,
        Count
    }

    private static readonly string[] Names = {
        "mundo y menús", "objetos de la sala", "estado propio", "red", "jugadores y enemigos", "revivir y sombras", "HUD",
        "funciones"
    };

    private const int Parts = (int) Part.Count;

    /// <summary>Frame del mod que ya cuenta como tirón.</summary>
    private const double SlowFrameMs = 50.0;

    /// <summary>Lo mismo con el juego a la vista (jugando, sin cambiar de sala): ahí se nota mucho antes.</summary>
    private const double SlowVisibleMs = 15.0;

    /// <summary>Tirones a la vista que se registran como mucho por arranque del juego.</summary>
    private const int MaxVisibleWarns = 200;

    /// <summary>Un cuadro del juego más largo que esto: estaba parado (cargando), y un tirón del mod ahí no se nota.</summary>
    private const float StalledGameSeconds = 0.25f;

    private static int _visibleWarns;
    private static long _worstVisible;
    private static string _worstVisibleWhat = string.Empty;

    private const float SlowWarnInterval = 10f;

    private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;
    private static readonly long[] Frame = new long[Parts];
    private static readonly long[] Total = new long[Parts];
    private static readonly long[] Worst = new long[Parts];
    private static long _mark;
    private static long _worstFrame;
    private static int _frames;
    private static int _slowFrames;
    private static float _nextSlowWarn;
    private static string _slowMessage;
    private static int _collections;

    /// <summary>El mensaje de la red que se llevó el frame, para el aviso de tirón (se olvida al acabar el frame).</summary>
    public static void NoteSlowMessage(string message) => _slowMessage = message;

    /// <summary>Empieza a contar (al principio del Update o del LateUpdate del mod).</summary>
    public static void Start() {
        _mark = _detailMark = Stopwatch.GetTimestamp();
        if (TrackAllocations) {
            _allocMark = _allocDetailMark = GC.GetTotalMemory(false);
        }
    }

    /// <summary>
    /// Si además se cuenta la memoria que crea cada parte y cada sistema (solo para el diagnóstico: leer el tamaño del
    /// montón en cada marca cuesta más que el reloj).
    /// </summary>
    public static bool TrackAllocations;

    private static readonly long[] AllocParts = new long[Parts];
    private static long _allocMark;
    private static long _allocDetailMark;
    private const int MaxAllocDetails = 32;
    private static readonly string[] AllocDetailNames = new string[MaxAllocDetails];
    private static readonly long[] AllocDetailBytes = new long[MaxAllocDetails];
    private static int _allocDetails;
    private static float _allocSince;

    /// <summary>Lo que pasó desde la marca anterior es de esa parte.</summary>
    public static void Lap(Part part) {
        var now = Stopwatch.GetTimestamp();
        Frame[(int) part] += now - _mark;
        _mark = now;
        _detailMark = now;
        if (TrackAllocations) {
            var heap = GC.GetTotalMemory(false);
            // Si bajó, pasó una recolección: ese tramo no cuenta
            if (heap > _allocMark) {
                AllocParts[(int) part] += heap - _allocMark;
            }

            _allocMark = _allocDetailMark = heap;
        }
    }

    // Desglose dentro de una parte (qué sistema de la sala tardó), solo para el aviso de tirón: nombres fijos y arrays
    // reutilizados, sin crear nada por frame
    private const int MaxDetails = 32;
    private static readonly string[] DetailNames = new string[MaxDetails];
    private static readonly long[] DetailTicks = new long[MaxDetails];
    private static int _details;
    private static long _detailMark;

    // Peor frame de cada sistema desde el último DescribeAndReset (para el diagnóstico de coste; nombres fijos)
    private const int MaxWorstDetails = 32;
    private static readonly string[] WorstDetailNames = new string[MaxWorstDetails];
    private static readonly long[] WorstDetailTicks = new long[MaxWorstDetails];
    private static int _worstDetails;

    /// <summary>Lo que pasó desde la marca anterior (de parte o de detalle) es de ese sistema, dentro de su parte.</summary>
    public static void Detail(string name) {
        var now = Stopwatch.GetTimestamp();
        if (_details < MaxDetails) {
            DetailNames[_details] = name;
            DetailTicks[_details] = now - _detailMark;
            _details++;
        }

        RecordWorstDetail(name, now - _detailMark);
        if (TrackAllocations) {
            var heap = GC.GetTotalMemory(false);
            if (heap > _allocDetailMark) {
                RecordAlloc(name, heap - _allocDetailMark);
            }

            _allocDetailMark = heap;
        }

        _detailMark = now;
    }

    private static void RecordAlloc(string name, long bytes) {
        for (var i = 0; i < _allocDetails; i++) {
            if (ReferenceEquals(AllocDetailNames[i], name)) {
                AllocDetailBytes[i] += bytes;
                return;
            }
        }

        if (_allocDetails < MaxAllocDetails) {
            AllocDetailNames[_allocDetails] = name;
            AllocDetailBytes[_allocDetails] = bytes;
            _allocDetails++;
        }
    }

    private static void RecordWorstDetail(string name, long ticks) {
        for (var i = 0; i < _worstDetails; i++) {
            if (ReferenceEquals(WorstDetailNames[i], name)) {
                if (ticks > WorstDetailTicks[i]) {
                    WorstDetailTicks[i] = ticks;
                }

                return;
            }
        }

        if (_worstDetails < MaxWorstDetails) {
            WorstDetailNames[_worstDetails] = name;
            WorstDetailTicks[_worstDetails] = ticks;
            _worstDetails++;
        }
    }

    private static string DetailBreakdown() {
        var text = new StringBuilder();
        for (var i = 0; i < _details; i++) {
            var ms = DetailTicks[i] * MsPerTick;
            if (ms >= 1.0) {
                text.Append(text.Length > 0 ? ", " : " (").Append($"{DetailNames[i]} {ms:0.0}");
            }
        }

        return text.Length > 0 ? text.Append(')').ToString() : string.Empty;
    }

    /// <summary>Al final del frame del mod: suma lo de este frame y avisa si fue un tirón.</summary>
    public static void EndFrame() {
        long sum = 0;
        for (var i = 0; i < Parts; i++) {
            sum += Frame[i];
        }

        var ms = sum * MsPerTick;
        var visible = (ms > SlowVisibleMs || sum > _worstVisible) && IsVisible();
        if (ms > (visible ? SlowVisibleMs : SlowFrameMs)) {
            _slowFrames++;
            // A la vista se dicen todos (con tope): con la espera entre avisos, uno que se nota quedaba sin registrar detrás
            // de otro con la pantalla en negro
            if (visible ? _visibleWarns < MaxVisibleWarns : UnityEngine.Time.unscaledTime >= _nextSlowWarn) {
                if (visible) {
                    _visibleWarns++;
                } else {
                    _nextSlowWarn = UnityEngine.Time.unscaledTime + SlowWarnInterval;
                }

                Log.Warn($"El mod tardó {ms:0} ms en un frame{(visible ? string.Empty : " (cargando o en un menú)")}: {DescribeFrame()}");
            }
        }

        if (visible && sum > _worstVisible) {
            _worstVisible = sum;
            _worstVisibleWhat = DescribeFrame();
        }

        _details = 0;
        Calls.Clear();
        _slowMessage = null;
        _collections = GC.CollectionCount(0);

        _worstFrame = Math.Max(_worstFrame, sum);
        for (var i = 0; i < Parts; i++) {
            Total[i] += Frame[i];
            Worst[i] = Math.Max(Worst[i], Frame[i]);
            Frame[i] = 0;
        }

        _frames++;
    }

    /// <summary>Una llamada suelta que entra en el desglose de su frame.</summary>
    private const double CallMs = 1.0;

    /// <summary>Las llamadas de este frame que pasaron de <see cref="CallMs"/>: el desglose dice dónde, esto dice qué.</summary>
    private static readonly StringBuilder Calls = new();

    /// <summary>Marca para <see cref="Step"/>.</summary>
    public static long Now => Stopwatch.GetTimestamp();

    /// <summary>Un paso de una cadena de llamadas: lo que tardó desde <paramref name="since"/>, y la marca del siguiente.</summary>
    public static long Step(string name, long since) {
        var now = Stopwatch.GetTimestamp();
        var ms = (now - since) * MsPerTick;
        if (ms >= CallMs && Calls.Length < 600) {
            Calls.Append(Calls.Length > 0 ? ", " : string.Empty).Append($"{name} {ms:0.0}");
        }

        return now;
    }

    private static string DescribeFrame() =>
        Breakdown(Frame, 1) + DetailBreakdown() + (Calls.Length > 0 ? $"; llamadas: {Calls}" : string.Empty) +
        (_slowMessage != null ? $"; mensaje más lento: {_slowMessage} ms" : string.Empty) +
        (GC.CollectionCount(0) != _collections ? "; hubo limpieza de memoria" : string.Empty);

    /// <summary>
    /// Si se está viendo el juego: con caballero y jugando, sin cambio de sala ni carga. En el menú y con la pantalla en
    /// negro un cuadro largo no corta nada.
    /// </summary>
    public static bool IsVisible() {
        var gm = GameManager.instance;
        return gm != null && Knight.Instance != null && !gm.IsInSceneTransition &&
               gm.gameState == GlobalEnums.GameState.PLAYING && UnityEngine.Time.unscaledDeltaTime < StalledGameSeconds;
    }

    private static string Breakdown(long[] ticks, int frames) {
        var text = new StringBuilder();
        for (var i = 0; i < Parts; i++) {
            var ms = ticks[i] * MsPerTick / Math.Max(1, frames);
            if (ms >= 0.05) {
                text.Append(text.Length > 0 ? ", " : string.Empty).Append($"{Names[i]} {ms:0.0}");
            }
        }

        return text.Length > 0 ? text.ToString() : "nada que destaque";
    }

    /// <summary>Media y peor frame de cada parte desde la última vez, y vuelve a empezar (para el diagnóstico).</summary>
    public static string DescribeAndReset() {
        long total = 0;
        foreach (var ticks in Total) {
            total += ticks;
        }

        var text = new StringBuilder();
        text.Append($"frames={_frames} medio={total * MsPerTick / Math.Max(1, _frames):0.00} ms peor={_worstFrame * MsPerTick:0.0} ms " +
                    $"tirones del mod(>{SlowFrameMs:0} ms, a la vista >{SlowVisibleMs:0})={_slowFrames} " +
                    $"peor a la vista={_worstVisible * MsPerTick:0.0} ms [{_worstVisibleWhat}] |");
        for (var i = 0; i < Parts; i++) {
            text.Append($" {Names[i]}={Total[i] * MsPerTick / Math.Max(1, _frames):0.00}/{Worst[i] * MsPerTick:0.0}");
        }

        var first = true;
        for (var i = 0; i < _worstDetails; i++) {
            var ms = WorstDetailTicks[i] * MsPerTick;
            if (ms >= 1.0) {
                text.Append(first ? " | peor por sistema:" : ",").Append($" {WorstDetailNames[i]} {ms:0.0}");
                first = false;
            }
        }

        _worstDetails = 0;
        var seconds = Math.Max(0.001f, UnityEngine.Time.unscaledTime - _allocSince);
        _allocSince = UnityEngine.Time.unscaledTime;
        if (TrackAllocations) {
            text.Append(" | memoria (KB/s):");
            for (var i = 0; i < Parts; i++) {
                text.Append($" {Names[i]}={AllocParts[i] / 1024f / seconds:0.0}");
            }

            text.Append(" | por sistema:");
            for (var i = 0; i < _allocDetails; i++) {
                text.Append($" {AllocDetailNames[i]}={AllocDetailBytes[i] / 1024f / seconds:0.0}");
            }
        }

        _allocDetails = 0;
        Array.Clear(AllocParts, 0, Parts);
        Array.Clear(Total, 0, Parts);
        Array.Clear(Worst, 0, Parts);
        _worstFrame = 0;
        _worstVisible = 0;
        _worstVisibleWhat = string.Empty;
        _frames = 0;
        _slowFrames = 0;
        return text.ToString();
    }
}
