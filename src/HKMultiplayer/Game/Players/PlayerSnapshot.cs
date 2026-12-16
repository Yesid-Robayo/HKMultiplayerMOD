using HKMultiplayer.Net;

namespace HKMultiplayer.Game.Players;

/// <summary>Estado del jugador en un tick: lo que hace falta para dibujarlo en otro PC.</summary>
internal struct PlayerSnapshot {
    /// <summary>Tick del remitente (60 por segundo): marca el momento exacto del estado.</summary>
    public uint Tick;

    /// <summary>Huella de la sala en la que está (se descartan los estados de otra sala).</summary>
    public ushort SceneHash;

    public float X;
    public float Y;

    /// <summary>Solo enemigos: profundidad (no viaja en el estado de los jugadores).</summary>
    public float Z;

    public bool FacingRight;
    public bool Visible;

    /// <summary>
    /// Lleva el aura de Defender's Crest encendida (su humo al lado del caballero). Va en el byte de banderas, sin
    /// ocupar más; se repite con el estado, así que quien entra después también la ve.
    /// </summary>
    public bool DungAura;

    /// <summary>Invulnerable tras un golpe o al revivir: su sprite parpadea (como <see cref="InvulnerablePulse"/>).</summary>
    public bool Invulnerable;

    /// <summary>Sentado en un banco (para sentarlo al lado si el que mira está en el mismo banco).</summary>
    public bool AtBench;

    /// <summary>
    /// Pisa suelo (o una plataforma). Con él, quien va de pie en un ascensor se dibuja encima del ascensor de cada PC y no a
    /// la altura retrasada que llega por la red (ver PlayerSync.Ride).
    /// </summary>
    public bool OnGround;

    /// <summary>Sprite que se ve: colección (<see cref="HeroSprites"/>) e id dentro de ella.</summary>
    public byte Collection;

    public ushort SpriteId;

    /// <summary>Solo enemigos: giro en centésimas de grado (no viaja en el estado de los jugadores).</summary>
    public ushort Rotation;

    /// <summary>Solo enemigos: si se dibuja, si choca, si es invencible y desde dónde (no viaja con los jugadores).</summary>
    public byte Extra;

    /// <summary>Solo enemigos: daño al tocarlo (lo cambia su lógica; no viaja con los jugadores).</summary>
    public byte Damage;

    private const byte FacingRightFlag = 1;
    private const byte VisibleFlag = 2;
    private const byte DungAuraFlag = 4;
    private const byte InvulnerableFlag = 8;
    private const byte AtBenchFlag = 16;
    private const byte OnGroundFlag = 32;

    /// <summary>Tamaño en bytes.</summary>
    public const int Size = 4 + 2 + 4 + 4 + 1 + 1 + 2;

    public void Write(PacketWriter writer) {
        writer.WriteUInt(Tick);
        writer.WriteUShort(SceneHash);
        writer.WriteFloat(X);
        writer.WriteFloat(Y);
        writer.WriteByte((byte) ((FacingRight ? FacingRightFlag : 0) | (Visible ? VisibleFlag : 0) |
                                 (DungAura ? DungAuraFlag : 0) | (Invulnerable ? InvulnerableFlag : 0) |
                                 (AtBench ? AtBenchFlag : 0) | (OnGround ? OnGroundFlag : 0)));
        writer.WriteByte(Collection);
        writer.WriteUShort(SpriteId);
    }

    public void Read(PacketReader reader) {
        Tick = reader.ReadUInt();
        SceneHash = reader.ReadUShort();
        X = reader.ReadFloat();
        Y = reader.ReadFloat();
        var flags = reader.ReadByte();
        FacingRight = (flags & FacingRightFlag) != 0;
        Visible = (flags & VisibleFlag) != 0;
        DungAura = (flags & DungAuraFlag) != 0;
        Invulnerable = (flags & InvulnerableFlag) != 0;
        AtBench = (flags & AtBenchFlag) != 0;
        OnGround = (flags & OnGroundFlag) != 0;
        Collection = reader.ReadByte();
        SpriteId = reader.ReadUShort();
    }

    /// <summary>Si dibujarían lo mismo (para no repetir estados de un jugador quieto).</summary>
    public bool SameLook(in PlayerSnapshot other) =>
        X == other.X && Y == other.Y && FacingRight == other.FacingRight && Visible == other.Visible &&
        DungAura == other.DungAura && Invulnerable == other.Invulnerable && AtBench == other.AtBench &&
        OnGround == other.OnGround &&
        Collection == other.Collection && SpriteId == other.SpriteId && SceneHash == other.SceneHash;

    /// <summary>Huella de 16 bits del nombre de una sala (FNV-1a).</summary>
    public static ushort HashScene(string scene) {
        if (string.IsNullOrEmpty(scene)) {
            return 0;
        }

        var hash = 2166136261u;
        foreach (var c in scene) {
            hash = (hash ^ c) * 16777619u;
        }

        var folded = (ushort) (hash ^ (hash >> 16));
        return folded == 0 ? (ushort) 1 : folded;
    }
}
