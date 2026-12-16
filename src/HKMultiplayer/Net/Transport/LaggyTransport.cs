using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HKMultiplayer.Net.Transport;

/// <summary>
/// Envuelve otro transporte y estropea lo que llega como una mala conexión (retraso,
/// variación que desordena, pérdidas y, si se pide, una subida lenta con la cola de un router). Se aplica a lo recibido, así que con las dos partes activas el ida y vuelta
/// suma los dos retrasos. No crea memoria por datagrama: los retenidos van en una lista con capacidad reservada.
/// </summary>
public sealed class LaggyTransport : ITransport, IWakeableTransport {
    /// <summary>Lo que se usará al abrir o unirse a la próxima partida.</summary>
    public static double NextLatency;

    public static double NextJitter;
    public static double NextLoss;

    /// <summary>Bytes por segundo de la subida del otro extremo (0: sin límite).</summary>
    public static double NextRate;

    public static bool Configured => NextLatency > 0 || NextJitter > 0 || NextLoss > 0 || NextRate > 0;

    /// <summary>Cola del router como mucho (lo que no cabe se pierde, como en un router doméstico).</summary>
    private const double MaxQueueSeconds = 1.0;

    private readonly ITransport _inner;
    private readonly double _latency;
    private readonly double _jitter;
    private readonly double _loss;
    private readonly double _rate;
    private double _linkFree;
    private readonly Random _random = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<(Datagram Datagram, double Release)> _held = new(512);

    public LaggyTransport(ITransport inner, double latencySeconds, double jitterSeconds, double lossRate,
        double bytesPerSecond = 0) {
        _inner = inner;
        _latency = latencySeconds;
        _jitter = jitterSeconds;
        _loss = lossRate;
        _rate = bytesPerSecond;
    }

    public int LocalPort => _inner.LocalPort;

    // Los datagramas retenidos salen por reloj: el hilo de red necesita sondear aunque no lleguen paquetes nuevos
    public bool NeedsPolling => true;

    public void SetWakeCallback(Action wake) {
        if (_inner is IWakeableTransport wakeable) {
            wakeable.SetWakeCallback(wake);
        }
    }

    public bool TryReceive(out Datagram datagram) {
        var now = _clock.Elapsed.TotalSeconds;
        while (_inner.TryReceive(out var incoming)) {
            if (_random.NextDouble() < _loss) {
                _inner.Return(incoming.Buffer);
                continue;
            }

            var sent = now;
            if (_rate > 0) {
                // Subida lenta: cada datagrama espera a que salgan los de delante; con la cola llena, se pierde
                var start = System.Math.Max(now, _linkFree);
                if (start - now > MaxQueueSeconds) {
                    _inner.Return(incoming.Buffer);
                    continue;
                }

                _linkFree = start + incoming.Length / _rate;
                sent = _linkFree;
            }

            _held.Add((incoming, sent + _latency + _random.NextDouble() * _jitter));
        }

        // El primero cuyo momento ya llegó (con variación, pueden salir en otro orden que el de llegada)
        var best = -1;
        for (var i = 0; i < _held.Count; i++) {
            if (_held[i].Release <= now && (best < 0 || _held[i].Release < _held[best].Release)) {
                best = i;
            }
        }

        if (best < 0) {
            datagram = default;
            return false;
        }

        datagram = _held[best].Datagram;
        _held.RemoveAt(best);
        return true;
    }

    public void Return(byte[] buffer) => _inner.Return(buffer);

    public void Send(byte[] buffer, int offset, int length, System.Net.IPEndPoint to) => _inner.Send(buffer, offset, length, to);

    public void Dispose() {
        foreach (var (held, _) in _held) {
            _inner.Return(held.Buffer);
        }

        _held.Clear();
        _inner.Dispose();
    }
}
