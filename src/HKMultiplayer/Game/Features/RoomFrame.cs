using System.Collections.Generic;
using HKMultiplayer.Net;
using HKMultiplayer.Session;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Formato de la sala de espera en la red, sin nada de Unity para probarlo fuera del juego (NetTests). Lo que llega se
/// valida: demasiados jugadores, banderas que no son 0 o 1, jugadores repetidos o sin id, y un nombre de mundo demasiado
/// largo o con caracteres de control.
/// </summary>
internal static class RoomFrame {
    /// <summary>Como mucho los jugadores que caben en una partida (los demás se descartan al leer).</summary>
    public const int MaxEntries = 16;

    /// <summary>Caracteres del nombre del mundo que se muestran a los invitados.</summary>
    public const int MaxWorldName = 40;

    /// <summary>Un jugador en la sala: su id de la sesión y si dijo que está listo.</summary>
    public readonly struct Entry {
        public readonly ushort Id;
        public readonly bool Ready;

        public Entry(ushort id, bool ready) {
            Id = id;
            Ready = ready;
        }
    }

    /// <summary>La sala tal como la cuenta el anfitrión.</summary>
    public sealed class State {
        /// <summary>El anfitrión ya pulsó «Empezar» (o la partida ya estaba en marcha al entrar).</summary>
        public bool Started;

        /// <summary>Nombre del mundo o la partida que se va a jugar.</summary>
        public string World = string.Empty;

        public readonly List<Entry> Entries = new();

        public bool IsReady(ushort id) {
            foreach (var entry in Entries) {
                if (entry.Id == id) {
                    return entry.Ready;
                }
            }

            return false;
        }

        public void CopyFrom(State other) {
            Started = other.Started;
            World = other.World;
            Entries.Clear();
            Entries.AddRange(other.Entries);
        }
    }

    /// <summary>Jugador → anfitrión: «estoy listo» o «ya no».</summary>
    public static void WriteReady(PacketWriter writer, bool ready) => writer.WriteBool(ready);

    /// <summary>Lee «estoy listo». False si la bandera no es 0 ni 1.</summary>
    public static bool TryReadReady(PacketReader reader, out bool ready) {
        var value = reader.ReadByte();
        ready = value == 1;
        return value <= 1;
    }

    /// <summary>Anfitrión → todos: la sala entera.</summary>
    public static void WriteState(PacketWriter writer, State state) {
        writer.WriteBool(state.Started);
        writer.WriteString(Clip(state.World));
        var count = System.Math.Min(state.Entries.Count, MaxEntries);
        writer.WriteByte((byte) count);
        for (var i = 0; i < count; i++) {
            writer.WriteUShort(state.Entries[i].Id);
            writer.WriteBool(state.Entries[i].Ready);
        }
    }

    /// <summary>Lee la sala. False si es imposible (y entonces no se usa).</summary>
    public static bool TryReadState(PacketReader reader, State state) {
        var started = reader.ReadByte();
        var world = reader.ReadString(MaxWorldName * 4);
        var count = reader.ReadByte();
        if (started > 1 || count > MaxEntries) {
            return false;
        }

        state.Entries.Clear();
        for (var i = 0; i < count; i++) {
            var id = reader.ReadUShort();
            var ready = reader.ReadByte();
            if (id == 0 || ready > 1) {
                state.Entries.Clear();
                return false;
            }

            foreach (var other in state.Entries) {
                if (other.Id == id) {
                    state.Entries.Clear();
                    return false;
                }
            }

            state.Entries.Add(new Entry(id, ready == 1));
        }

        state.Started = started == 1;
        state.World = GameSession.CleanName(world, MaxWorldName);
        return true;
    }

    private static string Clip(string text) {
        text ??= string.Empty;
        return text.Length <= MaxWorldName ? text : text.Substring(0, MaxWorldName);
    }
}
