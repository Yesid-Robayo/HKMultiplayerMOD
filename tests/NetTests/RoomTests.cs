using HKMultiplayer.Game.Features;
using HKMultiplayer.Net;

namespace HKMultiplayer.Tests;

/// <summary>El formato de la sala de espera: ida y vuelta y datos manipulados.</summary>
public static partial class Program {
    private static void RunRoomTests() {
        Run("Sala de espera: ida y vuelta de la sala y del «estoy listo»", RoomRoundTrip);
        Run("Sala de espera: demasiados jugadores, repetidos, sin id o con banderas raras se rechazan", RoomRejectsBadData);
        Run("Sala de espera: el nombre del mundo se limpia y se acorta", RoomCleansWorldName);
    }

    private static PacketReader RoomReader(byte[] buffer, int length) {
        var reader = new PacketReader();
        reader.Reset(buffer, 0, length);
        return reader;
    }

    private static bool RoomPass(RoomFrame.State state, RoomFrame.State read) {
        var buffer = new byte[512];
        var writer = new PacketWriter();
        writer.Reset(buffer, 0, buffer.Length);
        RoomFrame.WriteState(writer, state);
        return RoomFrame.TryReadState(RoomReader(buffer, writer.Length), read);
    }

    private static void RoomRoundTrip() {
        var state = new RoomFrame.State { Started = false, World = "Mundo de prueba" };
        state.Entries.Add(new RoomFrame.Entry(1, true));
        state.Entries.Add(new RoomFrame.Entry(2, false));
        state.Entries.Add(new RoomFrame.Entry(3, true));
        var read = new RoomFrame.State();
        Assert(RoomPass(state, read), "la sala no se pudo leer");
        Assert(!read.Started && read.World == "Mundo de prueba" && read.Entries.Count == 3, "la sala no vuelve igual");
        Assert(read.IsReady(1) && !read.IsReady(2) && read.IsReady(3) && !read.IsReady(9), "los «listo» no vuelven igual");

        state.Started = true;
        Assert(RoomPass(state, read) && read.Started, "la bandera de «empezó» no vuelve");

        foreach (var ready in new[] { true, false }) {
            var buffer = new byte[8];
            var writer = new PacketWriter();
            writer.Reset(buffer, 0, buffer.Length);
            RoomFrame.WriteReady(writer, ready);
            Assert(RoomFrame.TryReadReady(RoomReader(buffer, writer.Length), out var value) && value == ready,
                "el «estoy listo» no vuelve igual");
        }
    }

    private static void RoomRejectsBadData() {
        var read = new RoomFrame.State();

        // Más jugadores de los que caben: se escribe a mano porque WriteState recorta
        var buffer = new byte[512];
        var writer = new PacketWriter();
        writer.Reset(buffer, 0, buffer.Length);
        writer.WriteBool(false);
        writer.WriteString("Mundo");
        writer.WriteByte((byte) (RoomFrame.MaxEntries + 1));
        for (ushort i = 1; i <= RoomFrame.MaxEntries + 1; i++) {
            writer.WriteUShort(i);
            writer.WriteBool(false);
        }

        Assert(!RoomFrame.TryReadState(RoomReader(buffer, writer.Length), read), "se aceptaron más jugadores de los que caben");

        var repeated = new RoomFrame.State { World = "Mundo" };
        repeated.Entries.Add(new RoomFrame.Entry(2, true));
        repeated.Entries.Add(new RoomFrame.Entry(2, false));
        Assert(!RoomPass(repeated, read) && read.Entries.Count == 0, "se aceptó un jugador repetido");

        var noId = new RoomFrame.State { World = "Mundo" };
        noId.Entries.Add(new RoomFrame.Entry(0, true));
        Assert(!RoomPass(noId, read), "se aceptó un jugador sin id");

        // Bandera de «empezó» y de «listo» que no son 0 ni 1
        writer.Reset(buffer, 0, buffer.Length);
        writer.WriteByte(7);
        writer.WriteString("Mundo");
        writer.WriteByte(0);
        Assert(!RoomFrame.TryReadState(RoomReader(buffer, writer.Length), read), "se aceptó una bandera «empezó» rara");

        writer.Reset(buffer, 0, buffer.Length);
        writer.WriteByte(0);
        writer.WriteString("Mundo");
        writer.WriteByte(1);
        writer.WriteUShort(2);
        writer.WriteByte(5);
        Assert(!RoomFrame.TryReadState(RoomReader(buffer, writer.Length), read), "se aceptó un «listo» raro");

        writer.Reset(buffer, 0, buffer.Length);
        writer.WriteByte(2);
        Assert(!RoomFrame.TryReadReady(RoomReader(buffer, writer.Length), out _), "se aceptó un «estoy listo» raro");
    }

    private static void RoomCleansWorldName() {
        var read = new RoomFrame.State();
        var state = new RoomFrame.State { World = "<size=300>Mundo\nlargo" + new string('x', 100) };
        Assert(RoomPass(state, read), "la sala con un nombre raro no se pudo leer");
        Assert(read.World.IndexOf('<') < 0 && read.World.IndexOf('\n') < 0, "el nombre del mundo conserva etiquetas o saltos de línea");
        Assert(read.World.Length <= RoomFrame.MaxWorldName, "el nombre del mundo no se acortó");
    }
}
