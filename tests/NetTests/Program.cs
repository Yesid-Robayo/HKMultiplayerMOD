using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using HKMultiplayer.Net;
using HKMultiplayer.Net.Crypto;

namespace HKMultiplayer.Tests;

/// <summary>
/// Pruebas del transporte fuera del juego. Cada prueba levanta un servidor y un cliente sobre la red simulada.
/// Uso: dotnet run --project tests/NetTests [-- filtro]
/// </summary>
public static partial class Program {
    private static int _failures;

    /// <summary>Si se indica, solo se ejecutan las pruebas cuyo nombre lo contiene.</summary>
    private static string _filter;

    /// <summary>Mono (macOS, Linux) no cuenta la memoria creada por AppDomain: ahí las pruebas de memoria se saltan.</summary>
    private static readonly bool OnMono = Type.GetType("Mono.Runtime") != null;

    public static int Main(string[] args) {
        _filter = args.Length > 0 ? args[0] : null;
        if (!OnMono) {
            AppDomain.MonitoringIsEnabled = true;
        }

        Run("ChaCha20-Poly1305: vector del RFC 8439", AeadRfcVector);
        Run("ChaCha20-Poly1305: igual que BouncyCastle en 500 casos al azar", AeadMatchesBouncyCastle);
        Run("ChaCha20-Poly1305: rechaza datos o etiqueta alterados", AeadRejectsTampering);
        Run("Conexión con el código correcto", ConnectsWithRightCode);
        Run("Código incorrecto: rechazado", RejectsWrongCode);
        Run("Versión: otro mod y otro juego se distinguen", TellsGameFromModVersion);
        Run("Fiable: todo llega, una vez y en orden (20% de pérdida y desorden)", ReliableInOrderUnderLoss);
        Run("Fiable: un fallo al procesar un mensaje no detiene los siguientes", ReliableSurvivesHandlerError);
        Run("No fiable: llega lo que no se pierde, sin duplicados", UnreliableArrives);
        Run("Datos grandes: 13 MB íntegros con 5% de pérdida", LargeTransfer);
        Run("Datos grandes de baja prioridad: a su ritmo y sin retrasar los mensajes", LowPriorityLargeTransfer);
        Run("Paquetes repetidos (reenvío malicioso): se ignoran", ReplayIgnored);
        Run("Sesión anterior: sus datagramas retrasados no entran en la sesión nueva del mismo par", StaleSessionIgnored);
        Run("Desconexión avisada", DisconnectNotified);
        Run("Memoria creada por paquete en régimen estable", SteadyStateAllocations);
        Run("Memoria del cifrado por paquete", CipherAllocations);
        Run("ReadName: los mismos bytes dan la misma cadena", ReadNameReusesStrings);
        Run("Datos grandes falsos: como mucho 2 a medio recibir (no agotan la memoria)", LargeFloodBounded);
        Run("Datos grandes: un trozo con otro tamaño abandona la transferencia sin cortar", LargeInconsistentChunk);
        Run("Saludo falso desde la dirección de un jugador conectado: no lo echa", SpoofedHelloIgnored);
        Run("Avalancha de saludos: pocos se atienden y el jugador sigue conectado", HelloFloodBounded);
        RunSessionTests();
        RunPeerTransportTests();
        RunInterpolationTests();
        RunCongestionTests();
        RunSafeFileTests();
        RunBackupRetentionTests();
        RunWorldCopyTests();
        RunModWorldDataTests();
        RunWorldMergeTests();
        RunLogSummaryTests();
        RunOutageTests();
        RunChannelAndThreadTests();
        RunDesyncTests();
        RunOwnershipEpochTests();
        RunRoomTests();
        RunSkinImageTests();

        Console.WriteLine(_failures == 0 ? "\nTODAS LAS PRUEBAS PASARON" : $"\n{_failures} PRUEBA(S) FALLARON");
        return _failures == 0 ? 0 : 1;
    }

    private static void ReadNameReusesStrings() {
        var buffer = new byte[256];
        var writer = new PacketWriter();
        writer.Reset(buffer, 0, buffer.Length);
        writer.WriteString("Roar Lock");
        writer.WriteString("Roar Lock");
        writer.WriteString("Roar Lack");
        writer.WriteString("Caída");
        writer.WriteString(string.Empty);
        var reader = new PacketReader();
        reader.Reset(buffer, 0, writer.Length);
        var first = reader.ReadName(128);
        var second = reader.ReadName(128);
        var other = reader.ReadName(128);
        var accented = reader.ReadName(128);
        var empty = reader.ReadName(128);
        Assert(first == "Roar Lock" && ReferenceEquals(first, second), "la segunda lectura no reutilizó la cadena");
        Assert(other == "Roar Lack", $"otro nombre leído como {other}");
        Assert(accented == "Caída", $"un nombre con tilde leído como {accented}");
        Assert(empty.Length == 0, "la cadena vacía no salió vacía");
    }

    private static void Run(string name, Action test) {
        if (_filter != null && name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0) {
            return;
        }

        Console.Write($"- {name}... ");
        var watch = Stopwatch.StartNew();
        try {
            test();
            Console.WriteLine($"OK ({watch.ElapsedMilliseconds} ms)");
        } catch (Exception e) {
            _failures++;
            Console.WriteLine($"FALLO: {e.Message}");
        }
    }

    private static void Assert(bool condition, string message) {
        if (!condition) {
            throw new Exception(message);
        }
    }

    /// <summary>Servidor y cliente sobre una red simulada, con un registro de lo recibido.</summary>
    private sealed class Pair {
        public readonly SimulatedNetwork Network = new();
        public readonly Listener ServerListener = new("servidor");
        public readonly Listener ClientListener = new("cliente");
        public readonly NetServer Server;
        public readonly NetClient Client;
        public readonly SimulatedTransport ServerTransport;

        public Pair(string serverCode = "ABCD-EFGH", double loss = 0) {
            Network.LossRate = loss;
            ServerTransport = Network.Create(1000);
            Server = new NetServer(ServerTransport, ServerListener, serverCode, 4);
            Client = new NetClient(Network.Create(2000), ClientListener);
        }

        public void Connect(string code = "ABCD-EFGH") {
            Client.Connect(ServerTransport.EndPoint, code, "Probador", "1.0");
        }

        /// <summary>Actualiza los dos lados hasta que se cumpla la condición o pase el tiempo.</summary>
        public bool Pump(Func<bool> until, double seconds) {
            var end = NetPeer.Now + seconds;
            while (NetPeer.Now < end) {
                Server.Update();
                Client.Update();
                if (until()) {
                    return true;
                }

                Thread.Sleep(1);
            }

            return until();
        }

        public void ConnectOrFail(string code = "ABCD-EFGH") {
            Connect(code);
            Assert(Pump(() => Client.IsConnected && ServerListener.Connected.Count == 1, 10), "no se conectó");
        }
    }

    private sealed class Listener : INetListener {
        private readonly string _name;
        public readonly List<NetConnection> Connected = new();
        public readonly List<DisconnectReason> Disconnects = new();
        public readonly List<uint> Reliable = new();
        public readonly List<uint> Unreliable = new();
        public readonly List<byte[]> Large = new();

        /// <summary>Si se indica, procesar el mensaje fiable con este valor lanza una excepción (un fallo del juego).</summary>
        public uint? ThrowOn;

        public Listener(string name) {
            _name = name;
        }

        public void OnConnected(NetConnection connection) => Connected.Add(connection);

        public void OnDisconnected(NetConnection connection, DisconnectReason reason) => Disconnects.Add(reason);

        public void OnMessage(NetConnection connection, PacketReader reader) {
            var type = reader.ReadByte();
            var value = reader.ReadUInt();
            if (type == 20) {
                if (value == ThrowOn) {
                    throw new InvalidOperationException("fallo simulado al procesar");
                }

                Reliable.Add(value);
            } else if (type == 21) {
                Unreliable.Add(value);
            }
        }

        public void OnLargeMessage(NetConnection connection, byte kind, byte[] data) => Large.Add(data);

        public readonly List<string> Logs = new();

        public void Log(string message) => Logs.Add(message);
    }

    // =====================================================================================================

    private static void ConnectsWithRightCode() {
        var pair = new Pair();
        pair.ConnectOrFail("abcd efgh");
        Assert(pair.Client.Connection.Id == pair.ServerListener.Connected[0].Id, "ids distintos");
        Assert(pair.ServerListener.Connected[0].Name == "Probador", "nombre no llegó");
    }

    private static void RejectsWrongCode() {
        var pair = new Pair();
        pair.Connect("WXYZ-2345");
        pair.Pump(() => pair.ClientListener.Disconnects.Count > 0, 5);
        Assert(pair.ClientListener.Disconnects.Contains(DisconnectReason.WrongCode),
            $"se esperaba WrongCode, llegó: {string.Join(",", pair.ClientListener.Disconnects)}");
        Assert(pair.ServerListener.Connected.Count == 0, "el servidor aceptó un código incorrecto");
    }

    /// <summary>
    /// Un host con otro protocolo: de la misma versión del juego, «otra versión del mod»; de otra, «otra versión del juego».
    /// </summary>
    private static void TellsGameFromModVersion() {
        var other = NetConstants.GameLine == 0 ? 1 : 0;
        Expect((NetConstants.GameLine << 8) | 5, DisconnectReason.VersionMismatch);
        Expect((other << 8) | 6, DisconnectReason.GameMismatch);

        static void Expect(int protocol, DisconnectReason expected) {
            var network = new SimulatedNetwork();
            var host = network.Create(1000);
            var listener = new Listener("cliente");
            using var client = new NetClient(network.Create(2000), listener);
            client.Connect(host.EndPoint, "ABCD-EFGH", "Ana", "1.0");
            var end = NetPeer.Now + 5;
            while (NetPeer.Now < end && listener.Disconnects.Count == 0) {
                client.Update();
                while (host.TryReceive(out var hello)) {
                    // El Challenge de ese host: firma, tipo, su protocolo y lo demás sin sentido (no se llega a mirar)
                    var challenge = new byte[128];
                    System.Buffer.BlockCopy(hello.Buffer, 0, challenge, 0, 4);
                    challenge[4] = (byte) DatagramType.Challenge;
                    challenge[5] = (byte) protocol;
                    challenge[6] = (byte) (protocol >> 8);
                    host.Send(challenge, 0, challenge.Length, hello.From);
                    host.Return(hello.Buffer);
                }

                Thread.Sleep(1);
            }

            Assert(listener.Disconnects.Count == 1 && listener.Disconnects[0] == expected,
                $"con el protocolo {protocol} se esperaba {expected} y llegó: {string.Join(",", listener.Disconnects)}");
        }
    }

    private static void ReliableInOrderUnderLoss() {
        var pair = new Pair(loss: 0.2);
        pair.Network.Jitter = 0.05;
        pair.ConnectOrFail();
        const int count = 2000;
        for (uint i = 0; i < count; i++) {
            var writer = pair.Client.Connection.BeginReliable();
            writer.WriteByte(20);
            writer.WriteUInt(i);
            pair.Client.Connection.EndMessage();
            if (i % 50 == 0) {
                pair.Pump(() => false, 0.02);
            }
        }

        Assert(pair.Pump(() => pair.ServerListener.Reliable.Count >= count, 30),
            $"llegaron {pair.ServerListener.Reliable.Count} de {count}");
        for (var i = 0; i < count; i++) {
            Assert(pair.ServerListener.Reliable[i] == i, $"fuera de orden en {i}");
        }

        pair.Pump(() => false, 0.5);
        Assert(pair.ServerListener.Reliable.Count == count, "llegaron duplicados");
    }

    private static void ReliableSurvivesHandlerError() {
        var pair = new Pair(loss: 0.1);
        pair.ConnectOrFail();
        pair.ServerListener.ThrowOn = 10;
        const int count = 100;
        for (uint i = 0; i < count; i++) {
            var writer = pair.Client.Connection.BeginReliable();
            writer.WriteByte(20);
            writer.WriteUInt(i);
            pair.Client.Connection.EndMessage();
            pair.Pump(() => false, 1.0 / 60);
        }

        // Todos menos el que falló, en orden: antes el canal se quedaba esperando a ese para siempre
        Assert(pair.Pump(() => pair.ServerListener.Reliable.Count >= count - 1, 10),
            $"llegaron {pair.ServerListener.Reliable.Count} de {count - 1}");
        for (var i = 0; i < count - 1; i++) {
            var expected = i < 10 ? i : i + 1;
            Assert(pair.ServerListener.Reliable[i] == expected, $"fuera de orden en {i}");
        }

        Assert(pair.Client.IsConnected, "se cayó la conexión");
    }

    private static void UnreliableArrives() {
        var pair = new Pair(loss: 0.1);
        pair.ConnectOrFail();
        for (uint i = 0; i < 300; i++) {
            var writer = pair.Client.Connection.BeginUnreliable();
            writer.WriteByte(21);
            writer.WriteUInt(i);
            pair.Client.Connection.EndMessage();
            pair.Pump(() => false, 1.0 / 60);
        }

        pair.Pump(() => false, 0.3);
        var received = pair.ServerListener.Unreliable;
        Assert(received.Count > 200, $"solo llegaron {received.Count} de 300");
        Assert(received.Distinct().Count() == received.Count, "llegaron duplicados");
    }

    private static void LargeTransfer() {
        var pair = new Pair(loss: 0.05);
        pair.ConnectOrFail();
        var data = new byte[13 * 1024 * 1024];
        new Random(7).NextBytes(data);
        var watch = Stopwatch.StartNew();
        pair.Client.Connection.SendLarge(9, data, data.Length);
        Assert(pair.Pump(() => pair.ServerListener.Large.Count == 1, 60), "no llegó entero");
        using var sha = SHA256.Create();
        Assert(sha.ComputeHash(pair.ServerListener.Large[0]).SequenceEqual(sha.ComputeHash(data)), "datos distintos");
        Console.Write($"[{watch.Elapsed.TotalSeconds:0.0} s, {data.Length / 1048576.0 / watch.Elapsed.TotalSeconds:0.0} MB/s] ");
    }

    private static void LowPriorityLargeTransfer() {
        var pair = new Pair();
        pair.Network.Latency = 0.03;
        pair.ConnectOrFail();
        var data = new byte[4 * 1024 * 1024];
        new Random(11).NextBytes(data);
        var watch = Stopwatch.StartNew();
        pair.Client.Connection.SendLarge(9, data, data.Length, true);
        // Mientras va la skin, un evento cada 50 ms: ninguno debe tardar mucho más que la latencia de la red
        var sentAt = new Dictionary<uint, double>();
        var worst = 0.0;
        uint next = 0;
        var seen = 0;
        while (pair.ServerListener.Large.Count == 0 && watch.Elapsed.TotalSeconds < 30) {
            var writer = pair.Client.Connection.BeginReliable();
            writer.WriteByte(20);
            writer.WriteUInt(next);
            pair.Client.Connection.EndMessage();
            sentAt[next++] = NetPeer.Now;
            pair.Pump(() => false, 0.05);
            for (; seen < pair.ServerListener.Reliable.Count; seen++) {
                worst = Math.Max(worst, NetPeer.Now - sentAt[pair.ServerListener.Reliable[seen]]);
            }
        }

        Assert(pair.ServerListener.Large.Count == 1, "no llegó entera");
        using var sha = SHA256.Create();
        Assert(sha.ComputeHash(pair.ServerListener.Large[0]).SequenceEqual(sha.ComputeHash(data)), "datos distintos");
        var rate = data.Length / watch.Elapsed.TotalSeconds;
        Assert(rate < NetConnection.LowPriorityBytesPerSecond * 1.3, $"demasiado rápida: {rate / 1048576:0.00} MB/s");
        Assert(worst < 0.25, $"un mensaje tardó {worst * 1000:0} ms");
        Console.Write($"[{watch.Elapsed.TotalSeconds:0.0} s, {rate / 1048576.0:0.00} MB/s, mensaje más lento {worst * 1000:0} ms] ");
    }

    private static void ReplayIgnored() {
        var pair = new Pair();
        pair.ConnectOrFail();
        pair.Network.Capture = true;
        var writer = pair.Client.Connection.BeginReliable();
        writer.WriteByte(20);
        writer.WriteUInt(42);
        pair.Client.Connection.EndMessage();
        pair.Pump(() => pair.ServerListener.Reliable.Count == 1, 2);
        pair.Network.Capture = false;

        // Se repiten todos los datagramas que el cliente envió al servidor
        foreach (var (data, to) in pair.Network.Captured.Where(c => c.To == 1000).ToList()) {
            pair.Network.Inject(data, to, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 2000));
        }

        pair.Pump(() => false, 0.3);
        Assert(pair.ServerListener.Reliable.Count == 1, $"el mensaje se entregó {pair.ServerListener.Reliable.Count} veces");
    }

    /// <summary>
    /// El mismo par cierra y vuelve a conectar desde el mismo puerto: los datagramas de la sesión vieja (saludo, Challenge
    /// y datos, en los dos sentidos) llegan tarde y no deben entregar nada ni tumbar la sesión nueva.
    /// </summary>
    private static void StaleSessionIgnored() {
        var pair = new Pair();
        pair.Network.Capture = true;
        pair.ConnectOrFail();
        var writer = pair.Client.Connection.BeginReliable();
        writer.WriteByte(20);
        writer.WriteUInt(42);
        pair.Client.Connection.EndMessage();
        writer = pair.ServerListener.Connected[0].BeginReliable();
        writer.WriteByte(20);
        writer.WriteUInt(7);
        pair.ServerListener.Connected[0].EndMessage();
        pair.Pump(() => pair.ServerListener.Reliable.Count == 1 && pair.ClientListener.Reliable.Count == 1, 2);
        Assert(pair.ServerListener.Reliable.Count == 1 && pair.ClientListener.Reliable.Count == 1, "la sesión vieja no entregó");
        pair.Network.Capture = false;
        var old = pair.Network.Captured.ToList();
        pair.Client.Connection.Disconnect();
        Assert(pair.Pump(() => pair.ServerListener.Disconnects.Count == 1, 3), "el servidor no se enteró");

        // Sesión nueva del mismo par; sus mensajes usan los mismos ids y secuencias que los de la vieja
        pair.Connect();
        Assert(pair.Pump(() => pair.Client.IsConnected && pair.ServerListener.Connected.Count == 2, 10), "no reconectó");
        foreach (var (data, to) in old) {
            var from = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, to == 1000 ? 2000 : 1000);
            pair.Network.Inject(data, to, from);
        }

        pair.Pump(() => false, 0.5);
        Assert(pair.ServerListener.Reliable.Count == 1, $"el servidor entregó {pair.ServerListener.Reliable.Count} de la sesión vieja");
        Assert(pair.ClientListener.Reliable.Count == 1, $"el cliente entregó {pair.ClientListener.Reliable.Count} de la sesión vieja");
        Assert(pair.Client.IsConnected, "la sesión nueva se cayó");

        // Y la sesión nueva sigue funcionando
        writer = pair.Client.Connection.BeginReliable();
        writer.WriteByte(20);
        writer.WriteUInt(43);
        pair.Client.Connection.EndMessage();
        Assert(pair.Pump(() => pair.ServerListener.Reliable.Count == 2, 3), "la sesión nueva no entrega");
        Assert(pair.ServerListener.Reliable[1] == 43, "mensaje distinto al esperado");
    }

    private static void DisconnectNotified() {
        var pair = new Pair();
        pair.ConnectOrFail();
        pair.Client.Connection.Disconnect();
        Assert(pair.Pump(() => pair.ServerListener.Disconnects.Count == 1, 3), "el servidor no se enteró");
        Assert(pair.ServerListener.Disconnects[0] == DisconnectReason.Closed, "motivo incorrecto");
    }

    /// <summary>Envía un trozo de transferencia grande hecho a mano (como haría un cliente modificado).</summary>
    private static void SendFakeChunk(NetConnection connection, ushort id, uint total, uint position, int length) {
        var writer = connection.BeginReliable();
        writer.WriteByte(ControlMessage.LargeChunk);
        writer.WriteUShort(id);
        writer.WriteByte(9);
        writer.WriteUInt(total);
        writer.WriteUInt(position);
        writer.WriteBytes(new byte[length], 0, length);
        connection.EndMessage();
    }

    private static void LargeFloodBounded() {
        var pair = new Pair();
        pair.ConnectOrFail();
        GC.Collect();
        var before = GC.GetTotalMemory(true);
        // 20 transferencias de 64 MB que nunca acaban: sin límite reservarían 1,28 GB con 20 KB enviados
        for (ushort id = 100; id < 120; id++) {
            SendFakeChunk(pair.Client.Connection, id, NetConnection.MaxLargeTransfer, 0, 900);
        }

        pair.Pump(() => false, 0.5);
        var grown = GC.GetTotalMemory(false) - before;
        Assert(grown < 3L * NetConnection.MaxLargeTransfer, $"la memoria creció {grown / 1048576} MB");
        Assert(pair.ServerListener.Logs.Any(l => l.Contains("Demasiadas transferencias grandes")), "no se avisó");
        Assert(pair.Client.IsConnected, "se cayó la conexión");
        Console.Write($"[+{grown / 1048576} MB] ");
    }

    private static void LargeInconsistentChunk() {
        var pair = new Pair();
        pair.ConnectOrFail();
        // Primer trozo: 100 bytes en total. Segundo, el mismo id diciendo 4000 y escribiendo en 3000: antes se copiaba
        // fuera del array (el fallo cortaba el procesado del paquete)
        SendFakeChunk(pair.Client.Connection, 7, 100, 0, 50);
        SendFakeChunk(pair.Client.Connection, 7, 4000, 3000, 500);
        pair.Pump(() => false, 0.3);
        Assert(pair.ServerListener.Logs.Any(l => l.Contains("incoherente")), "no se abandonó");
        Assert(pair.ServerListener.Large.Count == 0, "se entregó una transferencia rota");

        // Lo que va detrás sigue llegando
        var data = new byte[5000];
        new Random(3).NextBytes(data);
        pair.Client.Connection.SendLarge(9, data, data.Length);
        var writer = pair.Client.Connection.BeginReliable();
        writer.WriteByte(20);
        writer.WriteUInt(77);
        pair.Client.Connection.EndMessage();
        Assert(pair.Pump(() => pair.ServerListener.Large.Count == 1 && pair.ServerListener.Reliable.Contains(77), 5),
            "lo siguiente no llegó");
        Assert(pair.ServerListener.Large[0].SequenceEqual(data), "datos distintos");
    }

    /// <summary>Un Hello válido de otro cliente (claves nuevas), capturado en una red aparte.</summary>
    private static byte[] CaptureHello() {
        var other = new SimulatedNetwork { Capture = true };
        var client = new NetClient(other.Create(5000), new Listener("otro"));
        client.Connect(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 1000), "ABCD-EFGH", "Falso", "1.0");
        var end = NetPeer.Now + 10;
        while (other.Captured.Count == 0 && NetPeer.Now < end) {
            client.Update();
            Thread.Sleep(1);
        }

        Assert(other.Captured.Count > 0, "no salió ningún Hello");
        return other.Captured[0].Data;
    }

    private static void SpoofedHelloIgnored() {
        var pair = new Pair();
        pair.ConnectOrFail();
        var hello = CaptureHello();
        // Desde la dirección del jugador (suplantada), mientras él sigue enviando: antes se cerraba su conexión
        var playerAddress = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 2000);
        for (var i = 0; i < 5; i++) {
            pair.Network.Inject(hello, 1000, playerAddress);
            pair.Pump(() => false, 0.1);
        }

        pair.Pump(() => false, 1);
        Assert(pair.ServerListener.Disconnects.Count == 0, $"el servidor lo desconectó ({pair.ServerListener.Disconnects.FirstOrDefault()})");
        Assert(pair.Client.IsConnected, "el jugador perdió la conexión");
        var writer = pair.Client.Connection.BeginReliable();
        writer.WriteByte(20);
        writer.WriteUInt(5);
        pair.Client.Connection.EndMessage();
        Assert(pair.Pump(() => pair.ServerListener.Reliable.Contains(5), 3), "la conexión ya no entrega");
    }

    private static void HelloFloodBounded() {
        var pair = new Pair();
        pair.ConnectOrFail();
        var hello = CaptureHello();
        pair.Network.Capture = true;
        // 300 saludos desde direcciones distintas en el mismo instante: cada uno atendido costaría un X25519 + HKDF
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 300; i++) {
            pair.Network.Inject(hello, 1000, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 10000 + i));
        }

        pair.Pump(() => false, 1);
        // Lo único que se envía a esas direcciones es el Challenge de los atendidos: nada más mientras no respondan
        var sent = pair.Network.Captured.Where(c => c.To >= 10000).ToList();
        var answered = sent.Count(c => c.Data[4] == (byte) DatagramType.Challenge);
        Assert(answered <= NetConstants.MaxPendingConnections, $"se atendieron {answered} saludos");
        Assert(sent.Count == answered, $"se enviaron {sent.Count - answered} paquetes más a direcciones sin verificar");
        Assert(pair.Client.IsConnected && pair.ServerListener.Disconnects.Count == 0, "el jugador perdió la conexión");
        Console.Write($"[{answered} de 300 atendidos, {watch.ElapsedMilliseconds} ms] ");
    }

    private static byte[] Hex(string hex) {
        hex = hex.Replace(" ", "");
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++) {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    /// <summary>Vector de prueba de la sección 2.8.2 del RFC 8439.</summary>
    private static void AeadRfcVector() {
        var key = Hex("808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f");
        var nonce = Hex("070000004041424344454647");
        var aad = Hex("50515253c0c1c2c3c4c5c6c7");
        var plain = System.Text.Encoding.ASCII.GetBytes(
            "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.");
        var expectedStart = Hex("d31a8d34648e60db7b86afbc53ef7ec2a4aded51296e08fea9e2b5a736ee62d6");
        var expectedTag = Hex("1ae10b594f09e26a7e902ecbd0600691");

        var aead = new ChaCha20Poly1305Aead(key);
        var output = new byte[plain.Length + 16];
        var n = aead.Seal(nonce, aad, 0, aad.Length, plain, 0, plain.Length, output, 0);
        Assert(n == plain.Length + 16, "longitud");
        Assert(output.Take(expectedStart.Length).SequenceEqual(expectedStart), "texto cifrado distinto del RFC");
        Assert(output.Skip(plain.Length).SequenceEqual(expectedTag), "etiqueta distinta del RFC");

        var back = new byte[plain.Length];
        Assert(aead.Open(nonce, aad, 0, aad.Length, output, 0, n, back, 0) == plain.Length, "no descifra");
        Assert(back.SequenceEqual(plain), "texto descifrado distinto");
    }

    private static void AeadMatchesBouncyCastle() {
        var random = new Random(99);
        for (var i = 0; i < 500; i++) {
            var key = new byte[32];
            var nonce = new byte[12];
            var aad = new byte[random.Next(0, 40)];
            var plain = new byte[random.Next(0, 1300)];
            random.NextBytes(key);
            random.NextBytes(nonce);
            random.NextBytes(aad);
            random.NextBytes(plain);

            var ours = new byte[plain.Length + 16];
            new ChaCha20Poly1305Aead(key).Seal(nonce, aad, 0, aad.Length, plain, 0, plain.Length, ours, 0);

            var bc = new Org.BouncyCastle.Crypto.Modes.ChaCha20Poly1305();
            bc.Init(true, new Org.BouncyCastle.Crypto.Parameters.AeadParameters(
                new Org.BouncyCastle.Crypto.Parameters.KeyParameter(key), 128, nonce, aad));
            var theirs = new byte[plain.Length + 16];
            var w = bc.ProcessBytes(plain, 0, plain.Length, theirs, 0);
            bc.DoFinal(theirs, w);

            Assert(ours.SequenceEqual(theirs), $"distinto de BouncyCastle (caso {i}, {plain.Length} bytes, aad {aad.Length})");
        }
    }

    private static void AeadRejectsTampering() {
        var key = new byte[32];
        var nonce = new byte[12];
        var aad = new byte[9];
        var plain = new byte[100];
        new Random(5).NextBytes(plain);
        var aead = new ChaCha20Poly1305Aead(key);
        var sealedData = new byte[116];
        aead.Seal(nonce, aad, 0, 9, plain, 0, 100, sealedData, 0);
        var output = new byte[100];

        var tampered = (byte[]) sealedData.Clone();
        tampered[10] ^= 1;
        Assert(aead.Open(nonce, aad, 0, 9, tampered, 0, 116, output, 0) == -1, "aceptó datos alterados");
        tampered = (byte[]) sealedData.Clone();
        tampered[115] ^= 1;
        Assert(aead.Open(nonce, aad, 0, 9, tampered, 0, 116, output, 0) == -1, "aceptó etiqueta alterada");
        var otherAad = (byte[]) aad.Clone();
        otherAad[0] = 7;
        Assert(aead.Open(nonce, otherAad, 0, 9, sealedData, 0, 116, output, 0) == -1, "aceptó cabecera alterada");
        Assert(aead.Open(nonce, aad, 0, 9, sealedData, 0, 116, output, 0) == 100, "rechazó el original");
    }

    private static void CipherAllocations() {
        if (OnMono) {
            Console.Write("[sin medir en Mono] ");
            return;
        }

        var key = new byte[32];
        var cipher = new PacketCipher(key);
        var header = new byte[9];
        var plain = new byte[200];
        var output = new byte[300];
        var back = new byte[300];
        var decipher = new PacketCipher(key);
        for (ulong i = 1; i < 100; i++) {
            var n = cipher.Encrypt(i, header, 0, 9, plain, 0, plain.Length, output, 0);
            decipher.Decrypt(i, header, 0, 9, output, 0, n, back, 0);
        }

        GC.Collect();
        var before = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
        for (ulong i = 100; i < 1100; i++) {
            var n = cipher.Encrypt(i, header, 0, 9, plain, 0, plain.Length, output, 0);
            decipher.Decrypt(i, header, 0, 9, output, 0, n, back, 0);
        }

        var perPacket = (AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - before) / 1000.0;
        Console.Write($"[{perPacket:0} bytes por paquete cifrado y descifrado] ");
        Assert(perPacket < 64, $"el cifrado crea {perPacket:0} bytes por paquete");
    }

    private static void SteadyStateAllocations() {
        if (OnMono) {
            Console.Write("[sin medir en Mono] ");
            return;
        }

        var pair = new Pair();
        pair.ConnectOrFail();
        var connection = pair.Client.Connection;

        void Tick(uint i) {
            var writer = connection.BeginUnreliable();
            writer.WriteByte(21);
            writer.WriteUInt(i);
            connection.EndMessage();
            var reliable = connection.BeginReliable();
            reliable.WriteByte(20);
            reliable.WriteUInt(i);
            connection.EndMessage();
            pair.Pump(() => false, 1.0 / 60);
        }

        // Calentamiento: que se llenen las reservas de búferes
        for (uint i = 0; i < 300; i++) {
            Tick(i);
        }

        GC.Collect();
        var before = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
        var receivedBefore = pair.ServerListener.Reliable.Count;
        const int ticks = 600;
        for (uint i = 0; i < ticks; i++) {
            Tick(1000 + i);
        }

        var allocated = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - before;
        var delivered = pair.ServerListener.Reliable.Count - receivedBefore;
        // Lo que crea la propia prueba (listas de lo recibido) también cuenta: se descuenta aproximadamente
        var perTick = allocated / (double) ticks;
        Console.Write($"[{perTick:0} bytes por tick con un mensaje fiable y uno no fiable en cada sentido, {delivered} entregados] ");
        Assert(perTick < 1024, $"demasiada memoria por tick: {perTick:0} bytes");
    }
}
