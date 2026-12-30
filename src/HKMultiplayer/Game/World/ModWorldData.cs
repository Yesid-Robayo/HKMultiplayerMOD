using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Lo que un mundo coop guarda de los mods que cambian el mundo para todos (Randomizer e ItemChanger): va con el mundo a
/// los invitados y en sus copias. Sin Unity ni el juego, para probarlo fuera de él.
/// </summary>
internal sealed class ModWorldData {
    public const string Randomizer = "Randomizer 4";
    public const string ItemChanger = "ItemChangerMod";

    /// <summary>Los únicos mods cuyos datos son del mundo. Los de los demás son de cada PC y no viajan.</summary>
    public static readonly string[] Shared = { ItemChanger, Randomizer };

    /// <summary>Tope de los datos recibidos, ya en texto.</summary>
    public const int MaxChars = 16 * 1024 * 1024;

    /// <summary>Tope del reparto de Randomizer, ya descomprimido.</summary>
    private const int MaxSpoilerBytes = 16 * 1024 * 1024;

    /// <summary>Lo que recibió un personaje: máximo de entradas y de letras de cada una.</summary>
    private const int MaxItems = 20000;

    private const int MaxItemLength = 220;

    private static readonly Regex TrustedType = new(
        @"\A[A-Za-z_][\w.+]*, (ItemChanger|RandomizerMod|RandomizerCore|RandomizerCore\.Json)\z", RegexOptions.CultureInvariant);

    /// <summary>Los datos de cada mod, como los da la Modding API.</summary>
    public JObject Entries = new();

    /// <summary>El reparto de Randomizer (él lo deja en un archivo del PC donde se generó), comprimido. Null si no hay.</summary>
    public string Spoiler;

    /// <summary>Lo que ya recibió el personaje que va dentro de la partida. Null: no se apuntó todavía.</summary>
    public JArray OwnerItems;

    /// <summary>
    /// Lo que cambió desde que se pidieron <see cref="Entries"/> a los mods: «I|número|sitio» (objeto recogido),
    /// «V|marcas|sitio» y «T|0|paso». Pedírselos otra vez cuesta decenas de milisegundos; apuntar esto, nada.
    /// </summary>
    public JArray Changes = new();

    public bool IsEmpty => Entries.Count == 0;

    /// <summary>
    /// Se escribe sin meter <see cref="Entries"/> en otro objeto: eso los copia enteros (o les cambia el padre), y pueden
    /// estar leyéndose en otro hilo.
    /// </summary>
    public string ToText() {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var writer = new JsonTextWriter(text) { Formatting = Formatting.None };
        writer.WriteStartObject();
        writer.WritePropertyName("format");
        writer.WriteValue(1);
        writer.WritePropertyName("entries");
        Entries.WriteTo(writer);
        writer.WritePropertyName("spoiler");
        writer.WriteValue(Spoiler);
        if (OwnerItems != null) {
            writer.WritePropertyName("ownerItems");
            OwnerItems.WriteTo(writer);
        }

        writer.WritePropertyName("changes");
        Changes.WriteTo(writer);
        writer.WriteEndObject();
        return text.ToString();
    }

    public static ModWorldData Parse(string text) {
        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        var json = JObject.Load(reader);
        if (json["format"] is not JValue { Type: JTokenType.Integer } format || (long) format != 1) {
            throw new InvalidDataException("datos de otros mods con un formato desconocido");
        }

        return new ModWorldData {
            Entries = json["entries"] as JObject ?? new JObject(),
            Spoiler = json["spoiler"] is JValue { Type: JTokenType.String } spoiler ? (string) spoiler : null,
            OwnerItems = json["ownerItems"] is JArray items ? CleanItems(items) : null,
            Changes = json["changes"] is JArray changes ? CleanItems(changes) : new JArray()
        };
    }

    /// <summary>
    /// Lo que llega de otro PC. Estos datos dicen dentro qué clases crear (<c>$type</c>): aceptarlos sin mirar dejaría a otro
    /// jugador ejecutar código aquí. Solo pasan los de <see cref="Shared"/> con clases de esos mods.
    /// </summary>
    /// <param name="isAddon">Si una clase de otro mod instalado aquí es una ampliación de ItemChanger o de Randomizer.</param>
    public static ModWorldData ParseReceived(string text, Func<string, bool> isAddon) {
        if (text.Length > MaxChars) {
            throw new InvalidDataException("datos de otros mods demasiado grandes");
        }

        var data = Parse(text);
        foreach (var name in data.Entries.Properties().Select(p => p.Name).ToList()) {
            if (Array.IndexOf(Shared, name) < 0) {
                data.Entries.Remove(name);
            }
        }

        CheckTypes(data.Entries, isAddon);
        if (data.Spoiler != null) {
            using var reader = new JsonTextReader(new StringReader(Unzip(data.Spoiler))) { DateParseHandling = DateParseHandling.None };
            var spoiler = JToken.Load(reader);
            CheckTypes(spoiler, isAddon);
            // Se vuelve a escribir: en el disco queda lo que se comprobó, no el texto de quien lo envió
            data.Spoiler = Zip(spoiler.ToString(Formatting.None));
        }

        return data;
    }

    public static void CheckTypes(JToken root, Func<string, bool> isAddon) {
        var stack = new Stack<JToken>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        stack.Push(root);
        while (stack.Count > 0) {
            var token = stack.Pop();
            if (token is JProperty property && property.Name.Length > 0 && property.Name[0] == '$') {
                // $value y $values cambian cómo se lee lo de al lado: aquí no hacen falta
                if (property.Name is "$id" or "$ref" && property.Value is JValue { Type: JTokenType.String }) {
                    continue;
                }

                if (property.Name != "$type" || property.Value is not JValue { Type: JTokenType.String } value) {
                    throw new InvalidDataException($"los datos de otros mods llevan {WorldCopyPacket.CleanText(property.Name, 20)}");
                }

                var type = (string) value;
                if (known.Add(type) && !TrustedType.IsMatch(type) && !isAddon(type)) {
                    throw new InvalidDataException(
                        $"los datos de otros mods usan una clase que no se acepta: {WorldCopyPacket.CleanText(type, 120)}");
                }
            }

            if (token is JContainer container) {
                foreach (var child in container.Children()) {
                    stack.Push(child);
                }
            }
        }
    }

    /// <summary>Lista de lo recibido por un personaje, con textos y tamaños comprobados.</summary>
    public static JArray CleanItems(JArray items) => new(items.OfType<JValue>()
        .Where(v => v.Type == JTokenType.String && ((string) v).Length is > 0 and <= MaxItemLength)
        .Take(MaxItems).Select(v => (object) (string) v).ToArray());

    /// <summary>Un cambio de <see cref="Changes"/>, separado; false si no se entiende.</summary>
    public static bool TryReadChange(string text, out char kind, out int value, out string name) {
        kind = '\0';
        value = 0;
        name = null;
        var parts = text.Split(new[] { '|' }, 3);
        if (parts.Length != 3 || parts[0].Length != 1 || parts[2].Length == 0 ||
            !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)) {
            return false;
        }

        kind = parts[0][0];
        name = parts[2];
        return kind is 'I' or 'V' or 'T';
    }

    /// <summary>Los objetos ya recogidos («sitio|número») y los pasos ya vistos que dicen unos datos, para juntar dos ramas.</summary>
    public (List<string> Items, List<string> Transitions) Found() {
        var entries = Entries;
        var items = new List<string>();
        if ((entries[ItemChanger] as JObject)?.Descendants().OfType<JProperty>().FirstOrDefault(p => p.Name == "Placements")
                ?.Value is JObject placements) {
            foreach (var placement in placements.Properties()) {
                if ((placement.Value as JObject)?["Items"] is not JArray list) {
                    continue;
                }

                for (var i = 0; i < list.Count; i++) {
                    if ((list[i] as JObject)?["obtainState"] is JValue { Type: JTokenType.Integer } state && (long) state != 0) {
                        items.Add(placement.Name + "|" + i);
                    }
                }
            }
        }

        var visited = ((entries[Randomizer] as JObject)?["TrackerData"] as JObject)?["visitedTransitions"] as JObject;
        var transitions = visited?.Properties().Select(p => p.Name).Where(n => n != "$type").ToList() ?? new List<string>();
        foreach (var change in Changes) {
            if (TryReadChange((string) change, out var kind, out var value, out var name) && kind != 'V') {
                (kind == 'I' ? items : transitions).Add(kind == 'I' ? name + "|" + value : name);
            }
        }

        return (items.Distinct().ToList(), transitions.Distinct().ToList());
    }

    /// <summary>
    /// Carpeta de Randomizer para este reparto. Sale del reparto mismo: igual en todos los PC, y nunca la de una ranura del
    /// juego (0 a 4), que puede tener otra partida de Randomizer.
    /// </summary>
    public static int ProfileFor(string spoilerText) {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(spoilerText));
        return 10000 + (hash[0] << 16 | hash[1] << 8 | hash[2]);
    }

    public static string Zip(string text) {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress)) {
            var bytes = Encoding.UTF8.GetBytes(text);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return Convert.ToBase64String(output.ToArray());
    }

    public static string Unzip(string text) {
        byte[] data;
        try {
            data = Convert.FromBase64String(text);
        } catch (FormatException) {
            throw new InvalidDataException("reparto de Randomizer dañado");
        }

        using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0) {
            output.Write(buffer, 0, read);
            if (output.Length > MaxSpoilerBytes) {
                throw new InvalidDataException("reparto de Randomizer demasiado grande");
            }
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }
}
