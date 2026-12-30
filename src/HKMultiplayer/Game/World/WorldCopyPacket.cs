using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// La copia del mundo que el anfitrión envía a cada invitado (JSON en gzip): la ficha del mundo, su partida tal como está
/// guardada y los personajes de los invitados. Las claves de jugador nunca viajan: cada personaje va con el resumen de su
/// clave (<c>h-&lt;hash&gt;</c>, ver <see cref="KeyHash"/>). Sin Unity ni el juego, para probarlo fuera de él; lo que llega
/// de otro PC se comprueba entero en <see cref="Unpack"/>.
/// </summary>
internal sealed class WorldCopyPacket {
    /// <summary>Versión del formato: con otra, el mensaje se rechaza.</summary>
    public const int Format = 1;

    /// <summary>Personajes de invitados que puede llevar una copia.</summary>
    public const int MaxPlayers = 16;

    /// <summary>Tamaño máximo de un personaje recibido, ya en texto.</summary>
    public const int MaxCharacterChars = 1024 * 1024;

    /// <summary>Tamaño máximo de la copia recibida, comprimida.</summary>
    public const int MaxCompressedBytes = 16 * 1024 * 1024;

    public const int MaxNameLength = 40;

    private const int MaxAreaLength = 64;

    /// <summary>Prefijo de los archivos de personaje cuyo nombre es el resumen de la clave.</summary>
    public const string HashedPrefix = "h-";

    private const string HashSalt = "hkmp-player:";

    public string Uid;
    public string Name;
    public int Mode;
    public float PlayTime;
    public string Area;
    public DateTime LastSaved;
    public long Revision;

    /// <summary>Qué guardados contiene, por PC (ver <see cref="WorldClock"/>).</summary>
    public Dictionary<string, long> Clock;

    /// <summary>
    /// Solo en la copia que un invitado manda para juntarla: la partida de la que salió su rama, en texto, y sus guardados
    /// (null si no la tiene).
    /// </summary>
    public string BaseJson;

    public Dictionary<string, long> BaseClock;

    /// <summary>Resumen de la clave de quien tiene su personaje dentro de la partida (null si nadie).</summary>
    public string OwnerKeyHash;

    public string OwnerName;

    /// <summary>La partida del mundo (<c>world.json</c>) tal como estaba guardada, en texto.</summary>
    public string WorldJson;

    /// <summary>Lo de los mods que cambian el mundo, en texto (<see cref="ModWorldData"/>); null si no hay.</summary>
    public string ModsText;

    /// <summary>Personajes de los invitados, con el nombre <c>h-&lt;hash&gt;</c> (nunca una clave).</summary>
    public readonly Dictionary<string, JObject> Players = new(StringComparer.Ordinal);

    /// <summary>
    /// Resumen de la clave de un jugador: los 32 primeros caracteres hexadecimales (minúsculas) del SHA-256 de
    /// «hkmp-player:» + clave. Con él, quien hostea una copia reconoce a cada invitado sin conocer su clave.
    /// </summary>
    public static string KeyHash(string key) {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(HashSalt + key));
        var text = new StringBuilder(32);
        for (var i = 0; i < 16; i++) {
            text.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>Solo 32 caracteres hexadecimales en minúscula: se usa en nombres de archivo, nada más puede entrar.</summary>
    public static bool IsHash(string text) {
        if (text == null || text.Length != 32) {
            return false;
        }

        foreach (var c in text) {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) {
                return false;
            }
        }

        return true;
    }

    /// <summary>Si es <c>h-</c> y un resumen válido (el nombre de un personaje guardado por su resumen).</summary>
    public static bool IsHashedName(string name) =>
        name != null && name.StartsWith(HashedPrefix, StringComparison.Ordinal) && IsHash(name.Substring(HashedPrefix.Length));

    public static string HashedName(string hash) => HashedPrefix + hash;

    /// <summary>Texto sin caracteres de control, recortado y con un máximo (nombres que llegan de otro PC).</summary>
    public static string CleanText(string text, int max) =>
        new string((text ?? string.Empty).Where(c => !char.IsControl(c)).Take(max).ToArray()).Trim();

    /// <summary>Texto JSON comprimido, listo para enviar.</summary>
    public byte[] Pack() {
        var players = new JObject();
        foreach (var pair in Players) {
            players[pair.Key] = pair.Value;
        }

        var json = new JObject {
            ["format"] = Format,
            ["uid"] = Uid,
            ["name"] = Name,
            ["mode"] = Mode,
            ["playTime"] = PlayTime,
            ["area"] = Area,
            ["lastSaved"] = LastSaved.ToString("o", CultureInfo.InvariantCulture),
            ["revision"] = Revision,
            ["clock"] = WorldClock.ToJson(Clock),
            ["ownerKeyHash"] = OwnerKeyHash,
            ["ownerName"] = OwnerName,
            ["world"] = WorldJson,
            ["players"] = players
        };
        if (ModsText != null) {
            json["mods"] = ModsText;
        }

        if (BaseJson != null) {
            json["base"] = BaseJson;
            json["baseClock"] = WorldClock.ToJson(BaseClock);
        }

        return Compress(json.ToString(Formatting.None));
    }

    /// <summary>
    /// Descomprime y comprueba una copia recibida de otro PC: tamaños, formato, nombres y que cada personaje se pueda
    /// leer (con <paramref name="sanitize"/>, que deja solo los campos válidos). Lanza <see cref="InvalidDataException"/>
    /// con el motivo si algo no cuadra. La partida del mundo solo se comprueba aquí como texto: que se pueda leer lo
    /// comprueba quien la usa.
    /// </summary>
    /// <param name="maxChars">Tope del texto descomprimido.</param>
    public static WorldCopyPacket Unpack(byte[] data, int maxChars, Func<JObject, JObject> sanitize) {
        if (data == null || data.Length == 0 || data.Length > MaxCompressedBytes) {
            throw new InvalidDataException("tamaño comprimido no válido");
        }

        JObject json;
        try {
            // Sin convertir textos que parezcan fechas (un nombre de mundo no puede volverse otro tipo)
            using var reader = new JsonTextReader(new StringReader(Decompress(data, maxChars))) {
                DateParseHandling = DateParseHandling.None
            };
            json = JObject.Load(reader);
        } catch (JsonException e) {
            throw new InvalidDataException("no es JSON: " + e.Message);
        }

        if (!(json["format"] is JValue { Type: JTokenType.Integer } format) || (long) format != Format) {
            throw new InvalidDataException("formato desconocido");
        }

        var packet = new WorldCopyPacket {
            Uid = Text(json, "uid"),
            Name = CleanText(Text(json, "name"), MaxNameLength),
            Area = CleanText(Text(json, "area"), MaxAreaLength),
            OwnerName = CleanText(OptionalText(json, "ownerName"), MaxNameLength),
            OwnerKeyHash = OptionalText(json, "ownerKeyHash"),
            WorldJson = Text(json, "world")
        };
        if (!IsHash(packet.Uid)) {
            throw new InvalidDataException("identificador del mundo no válido");
        }

        if (packet.OwnerKeyHash != null && !IsHash(packet.OwnerKeyHash)) {
            throw new InvalidDataException("resumen del dueño no válido");
        }

        if (packet.WorldJson.Length == 0) {
            throw new InvalidDataException("sin partida");
        }

        if (!(json["mode"] is JValue { Type: JTokenType.Integer } mode) || (long) mode < 0 || (long) mode > 2) {
            throw new InvalidDataException("modo no válido");
        }

        packet.Mode = (int) (long) mode;
        if (!(json["revision"] is JValue { Type: JTokenType.Integer } revision) || (long) revision < 0) {
            throw new InvalidDataException("revisión no válida");
        }

        packet.Revision = (long) revision;
        packet.Clock = WorldClock.FromJson(json["clock"]) ?? throw new InvalidDataException("guardados no válidos");
        packet.ModsText = OptionalText(json, "mods");
        packet.BaseJson = OptionalText(json, "base");
        if (packet.BaseJson != null) {
            packet.BaseClock = WorldClock.FromJson(json["baseClock"]) ?? throw new InvalidDataException("guardados de la base no válidos");
        }

        if (!(json["playTime"] is JValue { Type: JTokenType.Float or JTokenType.Integer } playTime)) {
            throw new InvalidDataException("tiempo de juego no válido");
        }

        var seconds = Convert.ToDouble(playTime.Value, CultureInfo.InvariantCulture);
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > 1e9) {
            throw new InvalidDataException("tiempo de juego fuera de rango");
        }

        packet.PlayTime = (float) seconds;
        if (!(json["lastSaved"] is JValue { Type: JTokenType.String } dateText) || !DateTime.TryParse((string) dateText,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed)) {
            throw new InvalidDataException("fecha no válida");
        }

        packet.LastSaved = parsed;

        if (!(json["players"] is JObject players)) {
            throw new InvalidDataException("sin lista de personajes");
        }

        if (players.Count > MaxPlayers) {
            throw new InvalidDataException("demasiados personajes");
        }

        foreach (var property in players.Properties()) {
            // Nunca una clave cruda ni un nombre de archivo raro: solo «h-» y el resumen
            if (!IsHashedName(property.Name)) {
                throw new InvalidDataException("nombre de personaje no válido");
            }

            if (!(property.Value is JObject character)) {
                throw new InvalidDataException("personaje no válido");
            }

            if (character.ToString(Formatting.None).Length > MaxCharacterChars) {
                throw new InvalidDataException("personaje demasiado grande");
            }

            var clean = sanitize(character);
            if (clean == null) {
                throw new InvalidDataException("personaje no válido");
            }

            packet.Players[property.Name] = clean;
        }

        return packet;
    }

    private static string Text(JObject json, string name) =>
        json[name] is JValue { Type: JTokenType.String } value ? (string) value : throw new InvalidDataException("falta " + name);

    private static string OptionalText(JObject json, string name) =>
        json[name] is JValue { Type: JTokenType.String } value ? (string) value
        : json[name] == null || json[name].Type == JTokenType.Null ? null
        : throw new InvalidDataException(name + " no válido");

    public static byte[] Compress(string text) {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress)) {
            gzip.Write(bytes, 0, bytes.Length);
        }

        return output.ToArray();
    }

    /// <summary>Descomprime con tope: unos pocos KB comprimidos no pueden convertirse en gigas.</summary>
    public static string Decompress(byte[] data, int maxChars) {
        try {
            using var input = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            using var reader = new StreamReader(input, Encoding.UTF8);
            var text = new StringBuilder();
            var buffer = new char[8192];
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0) {
                if (text.Length + read > maxChars) {
                    throw new InvalidDataException("demasiado grande al descomprimir");
                }

                text.Append(buffer, 0, read);
            }

            return text.ToString();
        } catch (InvalidDataException) {
            throw;
        } catch (Exception e) when (e is IOException or ArgumentException) {
            throw new InvalidDataException("no se pudo descomprimir: " + e.Message);
        }
    }
}
