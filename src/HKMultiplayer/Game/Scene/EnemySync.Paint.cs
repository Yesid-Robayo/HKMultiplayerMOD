using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// La pintura del Maestro de Pintura Sheo: cada gota (<c>PaintBullet</c>) salpica al chocar y colorea las manchas de la sala
/// que toca, elegidas al azar. La copia no choca con las paredes (va detrás del original), así que en los PCs que no lo
/// movían la gota desaparecía sin salpicar ni sonar y la sala se quedaba sin pintar. Quien ve el choque (el que mueve la gota
/// o el jugador al que le da) dice dónde fue y qué manchas pintó, y los demás hacen lo mismo.
/// </summary>
internal sealed partial class EnemySync {
    /// <summary>Una gota de pintura chocó (quien lo vio → sala), o las manchas ya pintadas para quien entra (id 0).</summary>
    public const MessageType PaintHit = (MessageType) 150;

    private const string PaintSpotTag = "Extra Tag";

    private const BindingFlags PaintPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly FieldInfo PaintActiveField = typeof(PaintBullet).GetField("active", PaintPrivate);
    private static readonly FieldInfo PaintSpotsField = typeof(PaintBullet).GetField("splatList", PaintPrivate);
    private static readonly FieldInfo PainterActiveField = typeof(ColourPainter).GetField("active", PaintPrivate);
    private static readonly MethodInfo PaintCollisionMethod = typeof(PaintBullet).GetMethod("Collision", PaintPrivate);

    /// <summary>El choque que se está haciendo llegó de otro PC: no se vuelve a enviar.</summary>
    private static bool _replayingPaint;

    /// <summary>Las manchas de la sala por su clave (ruta y sitio, iguales en todos los PCs); se buscan con la primera gota.</summary>
    private Dictionary<uint, SpriteRenderer> _paintSpots;

    /// <summary>Golpes de cerca que van a pintar en este PC.</summary>
    private static readonly HashSet<ColourPainter> Painting = new();

    /// <summary>Las ya pintadas, para quien entre después.</summary>
    private readonly Dictionary<uint, Color32> _painted = new();

    private static readonly List<(uint Key, Color32 Color)> PaintOut = new();

    private static void InstallPaintHooks() {
        On.PaintBullet.Collision += (orig, self, normal, doRotation) => {
            var collision = orig(self, normal, doRotation);
            var sync = _active;
            return _replayingPaint || sync?._session == null ? collision : sync.TrackPaint(collision, self, normal, doRotation);
        };
        // Lo que pintan sus golpes de cerca (el amarillo solo sale así): su lógica solo corre en el PC que lo mueve, y pinta
        // un momento después de pedirlo
        On.ColourPainter.DoPaint += (orig, self) => {
            orig(self);
            Painting.Add(self);
        };
        On.ColourPainter.Update += (orig, self) => {
            orig(self);
            if (Painting.Count == 0 || !Painting.Contains(self) || PainterActiveField.GetValue(self) is true) {
                return;
            }

            Painting.Remove(self);
            var sync = _active;
            if (sync?._session != null) {
                sync.NotePainted(self.splatList, self.colour);
                sync.SendPainted(null);
            }
        };
    }

    private void ClearPaint() {
        _paintSpots = null;
        _painted.Clear();
        Painting.Clear();
    }

    private IEnumerator TrackPaint(IEnumerator collision, PaintBullet bullet, Vector2 normal, bool doRotation) {
        var enemy = _enemies.Find(e => e.Spawned && e.Root == bullet.gameObject);
        var spots = PaintSpotsField.GetValue(bullet) as List<SpriteRenderer>;
        if (enemy is { Puppet: true }) {
            // La copia le dio al caballero de este PC: acaba aquí y en los demás, también el original
            ReleasePaint(enemy, bullet);
            PaintSpotsField.SetValue(bullet, spots);
        }

        // Hasta su primera espera: ya se colocó y pintó
        var more = collision.MoveNext();
        if (enemy != null) {
            SendPaintHit(enemy.Id, bullet, normal, doRotation, spots);
        }

        while (more) {
            yield return collision.Current;
            more = collision.MoveNext();
        }
    }

    /// <summary>La copia deja de seguir al original: desde aquí acaba sola (salpica y vuelve al pool).</summary>
    private void ReleasePaint(Enemy enemy, PaintBullet bullet) {
        SetPuppet(enemy, false);
        Forget(enemy);
        // Volver a encender su guion la deja como recién lanzada
        PaintActiveField.SetValue(bullet, false);
    }

    private void SendPaintHit(uint id, PaintBullet bullet, Vector2 normal, bool doRotation, List<SpriteRenderer> spots) {
        NotePainted(spots, bullet.GetComponent<SpriteRenderer>().color);
        if (!_session.CanSend || !OthersInScene()) {
            return;
        }

        // La gota se crea en los demás antes de que choque
        FlushSpawns();
        var position = bullet.transform.position;
        var writer = _session.Begin(PaintHit);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(id);
        writer.WriteFloat(position.x);
        writer.WriteFloat(position.y);
        writer.WriteFloat(normal.x);
        writer.WriteFloat(normal.y);
        writer.WriteBool(doRotation);
        WritePaintSpots(writer);
        _session.End();
    }

    /// <summary>Apunta (en <see cref="PaintOut"/> y para quien entre) las manchas de la lista que quedaron de ese color.</summary>
    private void NotePainted(List<SpriteRenderer> spots, Color color) {
        PaintOut.Clear();
        if (spots == null) {
            return;
        }

        foreach (var spot in spots) {
            if (spot != null && spot.color == color && PaintOut.Count < byte.MaxValue) {
                var key = PaintSpotKey(spot.transform);
                _painted[key] = color;
                PaintOut.Add((key, color));
            }
        }
    }

    private static void WritePaintSpots(PacketWriter writer) {
        writer.WriteByte((byte) PaintOut.Count);
        foreach (var (key, color) in PaintOut) {
            writer.WriteUInt(key);
            writer.WriteByte(color.r);
            writer.WriteByte(color.g);
            writer.WriteByte(color.b);
        }
    }

    /// <summary>A quien entra en la sala: las manchas ya pintadas.</summary>
    private void SendPaintedTo(SessionPlayer player) {
        if (_painted.Count == 0) {
            return;
        }

        PaintOut.Clear();
        foreach (var pair in _painted) {
            if (PaintOut.Count < byte.MaxValue) {
                PaintOut.Add((pair.Key, pair.Value));
            }
        }

        SendPainted(player);
    }

    /// <summary>Envía las manchas de <see cref="PaintOut"/>, sin gota: a un jugador o, sin él, a toda la sala.</summary>
    private void SendPainted(SessionPlayer player) {
        if (PaintOut.Count == 0 || !_session.CanSend || player == null && !OthersInScene()) {
            return;
        }

        var writer = player != null ? BeginForEntrant(player, PaintHit) : _session.Begin(PaintHit);
        writer.WriteUShort(_sceneHash);
        writer.WriteUInt(0);
        WritePaintSpots(writer);
        if (player != null) {
            EndForEntrant();
        } else {
            _session.End();
        }
    }

    private void OnPaintHit(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var position = Vector2.zero;
        var normal = Vector2.zero;
        var doRotation = false;
        if (id != 0) {
            position = new Vector2(reader.ReadFloat(), reader.ReadFloat());
            normal = new Vector2(reader.ReadFloat(), reader.ReadFloat());
            doRotation = reader.ReadBool();
        }

        PaintOut.Clear();
        var count = reader.ReadByte();
        for (var i = 0; i < count; i++) {
            PaintOut.Add((reader.ReadUInt(), new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), byte.MaxValue)));
        }

        if (sceneHash != _sceneHash) {
            return;
        }

        foreach (var (key, color) in PaintOut) {
            if (FindPaintSpot(key) is { } spot) {
                spot.color = color;
                _painted[key] = color;
            }
        }

        // La posición llega de otro PC: solo si es un sitio de la sala (NaN tampoco pasa esta comparación)
        if (id == 0 || !_byId.TryGetValue(id, out var enemy) || !enemy.Spawned || enemy.Root == null ||
            !enemy.Root.activeInHierarchy || !enemy.Root.TryGetComponent<PaintBullet>(out var bullet) ||
            !(position.sqrMagnitude < 1e8f) || !(normal.sqrMagnitude < 4f) || PaintActiveField.GetValue(bullet) is not true) {
            return;
        }

        if (enemy.Puppet) {
            ReleasePaint(enemy, bullet);
        } else {
            PaintActiveField.SetValue(bullet, false);
        }

        // Las manchas ya vienen elegidas: aquí no se sortea ninguna
        PaintSpotsField.SetValue(bullet, new List<SpriteRenderer>());
        bullet.transform.position = new Vector3(position.x, position.y, bullet.transform.position.z);
        _replayingPaint = true;
        try {
            bullet.StartCoroutine((IEnumerator) PaintCollisionMethod.Invoke(bullet, new object[] { normal, doRotation }));
        } finally {
            _replayingPaint = false;
        }
    }

    /// <summary>
    /// La mancha de esa clave, o null. Al volver a entrar en la misma sala, un choque de la visita anterior puede llegar con
    /// sus manchas aún puestas: si la guardada ya no existe (o no había ninguna), se vuelven a buscar.
    /// </summary>
    private SpriteRenderer FindPaintSpot(uint key) {
        if (_paintSpots == null || _paintSpots.Count == 0 || _paintSpots.TryGetValue(key, out var spot) && spot == null) {
            ReadPaintSpots();
        }

        return _paintSpots.TryGetValue(key, out spot) && spot != null ? spot : null;
    }

    private void ReadPaintSpots() {
        _paintSpots = new Dictionary<uint, SpriteRenderer>();
        foreach (var spot in GameObject.FindGameObjectsWithTag(PaintSpotTag)) {
            if (spot.TryGetComponent<SpriteRenderer>(out var renderer)) {
                _paintSpots[PaintSpotKey(spot.transform)] = renderer;
            }
        }
    }

    /// <summary>Clave de una mancha: su nombre, su padre y su sitio (hay varias con el mismo nombre).</summary>
    private static uint PaintSpotKey(Transform spot) {
        var position = spot.position;
        var hash = HashName(2166136261u, spot.name);
        hash = HashName(hash, spot.parent != null ? spot.parent.name : string.Empty);
        hash = (hash ^ (uint) Mathf.RoundToInt(position.x * 50f)) * 16777619u;
        hash = (hash ^ (uint) Mathf.RoundToInt(position.y * 50f)) * 16777619u;
        return (hash ^ (uint) Mathf.RoundToInt(spot.eulerAngles.z)) * 16777619u;
    }

    private static uint HashName(uint hash, string name) {
        foreach (var c in name) {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }
}
