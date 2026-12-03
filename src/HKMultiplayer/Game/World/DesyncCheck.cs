using System;
using System.Collections.Generic;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Detección de desincronía: solo diagnóstico, escribe en el registro y no cambia nada del juego. Cada
/// <see cref="Interval"/> segundos, con la sala estable, cada invitado manda al anfitrión un resumen por cubos
/// (<see cref="StateDigest"/>) de lo que debe ser igual en todos los PCs en esa sala: los enemigos vivos por su número
/// estable, los objetos guardados de la sala (palancas, muros, piedras de geo) y los sí/no y números de la partida que ya
/// reparte el progreso compartido. Nunca lo de cada jugador (vida, inventario, posición).
/// <para>El anfitrión compara con el suyo de la misma sala. Un cubo distinto solo cuenta si sigue distinto en dos
/// comparaciones seguidas; entonces pide al invitado el detalle de ese cubo (hasta 64 claves) y registra las claves que
/// difieren. El resumen va por canal no fiable; el detalle, fiable y solo cuando hace falta.</para>
/// </summary>
internal sealed class DesyncCheck {
    /// <summary>Resumen de la sala (invitado → anfitrión, no fiable).</summary>
    public const MessageType Digest = (MessageType) 134;

    /// <summary>Cubos cuyo detalle se pide (anfitrión → invitado).</summary>
    public const MessageType DetailRequest = (MessageType) 135;

    /// <summary>Entradas de un cubo (invitado → anfitrión).</summary>
    public const MessageType Detail = (MessageType) 136;

    private const float Interval = 2f;

    /// <summary>Segundos que la sala tiene que llevar cargada para compararla: lo que aún se está creando no cuenta.</summary>
    private const float StableSeconds = 5f;

    /// <summary>Segundos mínimos entre dos resúmenes del mismo invitado: más seguidos se ignoran.</summary>
    private const float MinReceiveGap = 0.5f;

    /// <summary>Segundos que se espera un detalle pedido antes de olvidarlo.</summary>
    private const float DetailTimeout = 10f;

    /// <summary>Claves que se escriben en un solo aviso como mucho.</summary>
    private const int MaxLoggedKeys = 6;

    private GameSession _session;
    private string _scene = string.Empty;
    private float _sceneSince;
    private float _next;
    private ushort _round;

    private readonly List<DigestEntry> _entries = new();
    private readonly List<DigestEntry> _bucket = new();
    private readonly StateDigest _mine = new();
    private readonly StateDigest _incoming = new();
    private readonly List<int> _requested = new();
    private readonly List<int> _different = new();
    private readonly DesyncTracker _tracker = new();
    private readonly DesyncWarnLimiter _limiter = new();

    /// <summary>Lo último que mandó cada invitado (anfitrión), para la orden de prueba.</summary>
    private readonly Dictionary<ushort, (string Scene, ushort Round, StateDigest Digest)> _lastDigest = new();

    private readonly Dictionary<ushort, float> _lastReceived = new();

    /// <summary>Detalles pedidos y aún sin llegar, por jugador y cubo (anfitrión).</summary>
    private readonly Dictionary<int, (string Scene, float At, bool Force, List<DigestEntry> Entries)> _awaiting = new();

    /// <summary>Datos que la orden de prueba cambia solo en el resumen de este PC (no en el juego).</summary>
    private readonly Dictionary<string, int> _testOverrides = new();

    /// <summary>Diferencias encontradas desde que se abrió el juego (para el diagnóstico).</summary>
    public static int Differences { get; private set; }

    static DesyncCheck() {
        MessageRoutes.Register(Digest, Route.Server, reliable: false);
        MessageRoutes.Register(DetailRequest, Route.Server, reliable: true);
        MessageRoutes.Register(Detail, Route.Server, reliable: true);
    }

    public void Attach(GameSession session) {
        _session = session;
        Reset();
        session.On(Digest, OnDigest);
        session.On(DetailRequest, OnDetailRequest);
        session.On(Detail, OnDetail);
        _next = Time.unscaledTime + Interval;
    }

    public void Detach() {
        _session?.On(Digest, null);
        _session?.On(DetailRequest, null);
        _session?.On(Detail, null);
        _session = null;
        Reset();
    }

    private void Reset() {
        _tracker.Clear();
        _limiter.Clear();
        _lastDigest.Clear();
        _lastReceived.Clear();
        _awaiting.Clear();
        _testOverrides.Clear();
        _scene = string.Empty;
        _round = 0;
    }

    // =====================================================================================================
    // Qué entra en el resumen
    // =====================================================================================================

    /// <summary>Si la sala está quieta: cargada hace rato, sin transición, cinemática ni sueño.</summary>
    private bool Stable() {
        var gm = GameManager.instance;
        var runner = MultiplayerRunner.Instance;
        return _scene.Length > 0 && Time.unscaledTime - _sceneSince >= StableSeconds && gm != null &&
               !gm.IsInSceneTransition && gm.gameState == GlobalEnums.GameState.PLAYING && runner != null &&
               !runner.Cutscenes.Watching && !runner.Dreams.InDream;
    }

    /// <summary>
    /// Junta lo que debe ser igual en todos los PCs en <see cref="_scene"/>. Devuelve false si algo aún no está listo.
    /// </summary>
    private bool Collect() {
        var runner = MultiplayerRunner.Instance;
        _entries.Clear();
        if (runner == null || !runner.Progress.CollectDigest(_entries)) {
            return false;
        }

        // Los objetos guardados de la sala, con las mismas reglas que el progreso compartido
        var scenes = SceneData.instance;
        if (scenes != null) {
            foreach (var item in scenes.persistentBoolItems) {
                if (item.activated && !item.semiPersistent && item.sceneName == _scene && !CharacterData.IsIndividualItem(item.id)) {
                    _entries.Add(new DigestEntry("sb:" + item.id, 1));
                }
            }

            foreach (var item in scenes.persistentIntItems) {
                if (!item.semiPersistent && item.sceneName == _scene) {
                    _entries.Add(new DigestEntry("si:" + item.id, item.value));
                }
            }

            foreach (var rock in scenes.geoRocks) {
                if (rock.sceneName == _scene) {
                    _entries.Add(new DigestEntry("sr:" + rock.id, rock.hitsLeft));
                }
            }
        }

        runner.Enemies.CollectDigest(_entries);
        if (_testOverrides.Count > 0) {
            ApplyOverrides();
        }

        return true;
    }

    private void ApplyOverrides() {
        foreach (var pair in _testOverrides) {
            var found = false;
            for (var i = 0; i < _entries.Count; i++) {
                if (_entries[i].Key == pair.Key) {
                    _entries[i] = new DigestEntry(pair.Key, pair.Value);
                    found = true;
                }
            }

            if (!found) {
                _entries.Add(new DigestEntry(pair.Key, pair.Value));
            }
        }
    }

    private void Summarize(StateDigest into) {
        into.Clear();
        foreach (var entry in _entries) {
            into.Add(entry.Key, entry.Value);
        }
    }

    // =====================================================================================================
    // Cada frame
    // =====================================================================================================

    public void Update(string scene) {
        var session = _session;
        if (session == null) {
            return;
        }

        var now = Time.unscaledTime;
        if (scene != _scene) {
            _scene = scene;
            _sceneSince = now;
            _awaiting.Clear();
        }

        if (session.IsHost) {
            ExpireAwaiting(now);
            return;
        }

        if (now < _next || !session.CanSend || !Stable()) {
            return;
        }

        _next = now + Interval;
        SendDigest(0);
    }

    private void ExpireAwaiting(float now) {
        if (_awaiting.Count == 0) {
            return;
        }

        List<int> old = null;
        foreach (var pair in _awaiting) {
            if (now - pair.Value.At > DetailTimeout) {
                (old ??= new List<int>()).Add(pair.Key);
            }
        }

        if (old != null) {
            foreach (var key in old) {
                _awaiting.Remove(key);
            }
        }
    }

    /// <summary>Invitado: manda su resumen al anfitrión si está en la misma sala.</summary>
    private bool SendDigest(byte flags) {
        if (!_session.TryGetPlayer(GameSession.HostPlayerId, out var host) || host.Scene != _scene || !Collect()) {
            return false;
        }

        Summarize(_mine);
        _round++;
        var writer = _session.Begin(Digest);
        DesyncWire.WriteDigest(writer, _scene, _round, flags, _mine);
        _session.End();
        return true;
    }

    // =====================================================================================================
    // Anfitrión: comparar y pedir el detalle
    // =====================================================================================================

    private void OnDigest(SessionPlayer from, PacketReader reader) {
        if (!_session.IsHost) {
            return;
        }

        if (!DesyncWire.TryReadDigest(reader, _incoming, out var scene, out var round, out var flags)) {
            Log.Warn($"Resumen de sala inválido del jugador {from.Id}: se descarta");
            return;
        }

        var now = Time.unscaledTime;
        if (_lastReceived.TryGetValue(from.Id, out var before) && now - before < MinReceiveGap) {
            return;
        }

        _lastReceived[from.Id] = now;
        if (!_lastDigest.TryGetValue(from.Id, out var last)) {
            last = (scene, round, new StateDigest());
        }

        last.Digest.CopyFrom(_incoming);
        _lastDigest[from.Id] = (scene, round, last.Digest);
        var force = (flags & DesyncWire.FlagForce) != 0;
        if (force || Stable()) {
            CompareWith(from, scene, round, last.Digest, force, now);
        }
    }

    /// <summary>Compara con el resumen de un invitado y le pide el detalle de los cubos que siguen distintos.</summary>
    private void CompareWith(SessionPlayer guest, string scene, ushort round, StateDigest theirs, bool force, float now) {
        // Solo la misma sala que el anfitrión y que el invitado: en otra no hay nada comparable
        if (scene != _scene || guest.Scene != scene || !Collect()) {
            return;
        }

        Summarize(_mine);
        _tracker.Compare(guest.Id, scene, _mine, theirs, force, now, _requested);
        if (force) {
            _mine.DifferentBuckets(theirs, _different);
            Log.Info($"Comparación forzada con el jugador {guest.Id} en {scene}: {_mine.Count} entradas aquí y " +
                     $"{theirs.Count} allí, {_different.Count} cubo(s) distintos");
        }

        if (_requested.Count == 0 || !_session.CanSend) {
            return;
        }

        foreach (var bucket in _requested) {
            _awaiting[guest.Id << 8 | bucket] = (scene, now, force, new List<DigestEntry>());
        }

        var writer = _session.BeginTo(guest, DetailRequest);
        DesyncWire.WriteRequest(writer, scene, round, _requested);
        _session.EndTo();
    }

    private void OnDetail(SessionPlayer from, PacketReader reader) {
        if (!_session.IsHost) {
            return;
        }

        var parts = new List<DigestEntry>();
        if (!DesyncWire.TryReadDetailPart(reader, parts, out var scene, out _, out var bucket, out var last,
                out var truncated)) {
            Log.Warn($"Detalle de sala inválido del jugador {from.Id}: se descarta");
            return;
        }

        // Solo lo que se pidió: un detalle que nadie pidió no llena el registro
        var key = from.Id << 8 | bucket;
        if (!_awaiting.TryGetValue(key, out var wait) || wait.Scene != scene || scene != _scene) {
            return;
        }

        foreach (var entry in parts) {
            if (wait.Entries.Count < StateDigest.MaxDetailEntries) {
                wait.Entries.Add(entry);
            }
        }

        if (!last) {
            return;
        }

        _awaiting.Remove(key);
        if (!Collect()) {
            return;
        }

        StateDigest.EntriesOfBucket(_entries, bucket, _bucket);
        wait.Entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        Report(from, scene, DesyncDiff.Compare(_bucket, wait.Entries, truncated), wait.Force);
    }

    private void Report(SessionPlayer guest, string scene, List<DesyncDifference> differences, bool force) {
        if (differences.Count == 0) {
            if (force) {
                Log.Info($"Comparación forzada: el cubo ya coincide en {scene}");
            }

            return;
        }

        var now = Time.unscaledTime;
        var logged = 0;
        foreach (var difference in differences) {
            Differences++;
            if (logged >= MaxLoggedKeys || !force && !_limiter.Allow(scene, difference.Key, now)) {
                continue;
            }

            logged++;
            Log.Warn($"Desincronía en {scene}: {difference.Key} anfitrión={Text(difference.Host)} " +
                     $"invitado {guest.Id}={Text(difference.Guest)}");
        }
    }

    private static string Text(int? value) => value.HasValue ? value.Value.ToString() : "-";

    // =====================================================================================================
    // Invitado: contestar con el detalle
    // =====================================================================================================

    private void OnDetailRequest(SessionPlayer from, PacketReader reader) {
        if (_session.IsHost || from.Id != GameSession.HostPlayerId) {
            return;
        }

        var buckets = new List<int>();
        if (!DesyncWire.TryReadRequest(reader, buckets, out var scene, out var round)) {
            Log.Warn("Petición de detalle de sala inválida del anfitrión: se descarta");
            return;
        }

        if (scene != _scene || !_session.CanSend || !Collect()) {
            return;
        }

        foreach (var bucket in buckets) {
            StateDigest.EntriesOfBucket(_entries, bucket, _bucket);
            var truncated = _bucket.Count > StateDigest.MaxDetailEntries;
            var next = 0;
            do {
                var writer = _session.Begin(Detail);
                DesyncWire.WriteDetailPart(writer, scene, round, bucket, _bucket, truncated, ref next);
                _session.End();
            } while (next < Math.Min(_bucket.Count, StateDigest.MaxDetailEntries));
        }
    }

    // =====================================================================================================
    // Órdenes de diagnóstico
    // =====================================================================================================

    /// <summary>
    /// <c>syncbreak clave valor</c>: estropea una entrada solo en el resumen de este PC (el juego no cambia), para ver que
    /// se detecta. <c>syncbreak clear</c> lo deshace.
    /// </summary>
    public string TestBreak(string key, string value) {
        if (key == "clear") {
            _testOverrides.Clear();
            return "deshecho";
        }

        _testOverrides[key] = int.Parse(value);
        return $"{key}={value} solo en el resumen de este PC";
    }

    /// <summary>
    /// <c>syncdigest</c>: fuerza la comparación y registra el resultado. El invitado manda su resumen ya (con la marca
    /// de prueba); el anfitrión compara con lo último que mandó cada invitado.
    /// </summary>
    public string TestCompare() {
        if (_session == null || !_session.CanSend) {
            return "sin partida";
        }

        if (_scene.Length == 0 || !Collect()) {
            return "sala no lista";
        }

        Summarize(_mine);
        var own = $"sala {_scene}, {_mine.Count} entradas, total {_mine.Total:x16}";
        if (!_session.IsHost) {
            return SendDigest(DesyncWire.FlagForce) ? $"enviado ({own})" : $"no enviado: el anfitrión no está en la sala ({own})";
        }

        var compared = 0;
        foreach (var player in _session.Players) {
            if (!player.IsLocal && _lastDigest.TryGetValue(player.Id, out var last)) {
                CompareWith(player, last.Scene, last.Round, last.Digest, true, Time.unscaledTime);
                compared++;
            }
        }

        return $"comparado con {compared} invitado(s) ({own})";
    }
}
