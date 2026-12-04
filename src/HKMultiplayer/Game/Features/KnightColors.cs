using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Settings;
using HKMultiplayer.Util;
using UnityEngine;
using UnityEngine.Rendering;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Color de la capa de un jugador: el suyo o el del juego. La máscara siempre queda como en el juego (pintada no se
/// reconocía al caballero).
/// </summary>
internal readonly struct KnightPalette : IEquatable<KnightPalette> {
    public readonly bool HasCloak;
    public readonly Color32 Cloak;

    public KnightPalette(bool hasCloak, Color32 cloak) {
        HasCloak = hasCloak;
        Cloak = hasCloak ? new Color32(cloak.r, cloak.g, cloak.b, 255) : default;
    }

    /// <summary>Sin color propio: el caballero del juego.</summary>
    public bool IsOriginal => !HasCloak;

    public static KnightPalette From(KnightColor cloak) =>
        CloakColors.TryGet(cloak, out var color) ? new KnightPalette(true, color) : default;

    public bool Equals(KnightPalette other) =>
        HasCloak == other.HasCloak && Cloak.r == other.Cloak.r && Cloak.g == other.Cloak.g && Cloak.b == other.Cloak.b;

    public override bool Equals(object obj) => obj is KnightPalette other && Equals(other);

    public override int GetHashCode() => (HasCloak ? 1 : 0) | (Cloak.r << 1) | (Cloak.g << 9) | (Cloak.b << 17);

    public override string ToString() => HasCloak ? $"capa {Cloak.r:X2}{Cloak.g:X2}{Cloak.b:X2}" : "capa original";

    public void Write(PacketWriter writer) {
        writer.WriteByte((byte) (HasCloak ? 1 : 0));
        writer.WriteByte(Cloak.r);
        writer.WriteByte(Cloak.g);
        writer.WriteByte(Cloak.b);
    }

    /// <summary>Lee una paleta. Cualquier byte es un color válido; los bits de más se ignoran.</summary>
    public static KnightPalette Read(PacketReader reader) {
        var flags = reader.ReadByte();
        var cloak = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
        return new KnightPalette((flags & 1) != 0, cloak);
    }
}

/// <summary>
/// Los colores de capa que se pueden elegir y sus tonos. Cada color es el tono base de la capa (el <c>445566</c> del
/// juego pasa a ser este color): ni muy claros ni muy oscuros, para que con sombras y brillos sigan pareciendo tela.
/// </summary>
internal static class CloakColors {
    /// <summary>
    /// Cada color por su nombre en inglés (el que se guarda y se reconoce). Sus nombres en el menú van en el mismo orden en
    /// <c>SessionMenu.ColorNames</c>.
    /// </summary>
    public static readonly (string Id, Color32 Base)[] All = {
        ("red", new Color32(0xC0, 0x28, 0x2D, 255)),
        ("orange", new Color32(0xE0, 0x70, 0x20, 255)),
        ("yellow", new Color32(0xE0, 0xC0, 0x20, 255)),
        ("lime", new Color32(0x8C, 0xC8, 0x32, 255)),
        ("green", new Color32(0x2E, 0x9E, 0x44, 255)),
        ("teal", new Color32(0x1F, 0xA1, 0x92, 255)),
        ("cyan", new Color32(0x30, 0xB8, 0xD8, 255)),
        ("blue", new Color32(0x2F, 0x5F, 0xD0, 255)),
        ("purple", new Color32(0x7A, 0x3F, 0xC8, 255)),
        ("magenta", new Color32(0xC0, 0x3A, 0xB0, 255)),
        ("pink", new Color32(0xE8, 0x6F, 0xA8, 255)),
        ("brown", new Color32(0x8A, 0x5A, 0x32, 255)),
        ("white", new Color32(0xE8, 0xE8, 0xE8, 255)),
        ("gray", new Color32(0x80, 0x80, 0x80, 255)),
        ("black", new Color32(0x2A, 0x2A, 0x2A, 255))
    };

    public const int MinShade = -2;
    public const int MaxShade = 2;

    /// <summary>Posición de un color en <see cref="All"/> (-1 si no está: la capa del juego).</summary>
    public static int IndexOf(string id) {
        for (var i = 0; i < All.Length; i++) {
            if (All[i].Id == id) {
                return i;
            }
        }

        return -1;
    }

    /// <summary>El color elegido con su tono, o false si es la capa del juego (o un nombre que esta versión no conoce).</summary>
    public static bool TryGet(KnightColor color, out Color32 result) {
        var index = color == null ? -1 : IndexOf(color.Name);
        result = index < 0 ? default : Shaded(All[index].Base, color.Shade);
        return index >= 0;
    }

    /// <summary>Más oscuro hacia el negro y más claro hacia el blanco.</summary>
    public static Color32 Shaded(Color32 color, int shade) {
        Color c = color;
        c = Mathf.Clamp(shade, MinShade, MaxShade) switch {
            -2 => c * 0.45f,
            -1 => c * 0.7f,
            1 => Color.Lerp(c, Color.white, 0.3f),
            2 => Color.Lerp(c, Color.white, 0.55f),
            _ => c
        };
        c.a = 1f;
        return c;
    }
}

/// <summary>
/// Pinta la capa del caballero en una copia de su hoja de sprites. La hoja tiene el cuerpo negro, la máscara blanca con
/// sombras grises neutras y la capa gris azulada (<c>445566</c> y sus tonos, todos con más azul que rojo). Cada píxel de
/// la capa conserva su luz: una sombra queda como una sombra del color nuevo. Lo neutro (máscara, contornos), lo
/// saturado (rojos y rosas de los efectos) y lo casi negro no se tocan.
/// </summary>
internal static class KnightRecolor {
    /// <summary>Luminancia del tono base de la capa (<c>445566</c>): ese tono pasa a ser el color elegido tal cual.</summary>
    private const float CloakBaseLuminance = 0.321f;

    public static Color32[] Apply(Color32[] source, KnightPalette palette) {
        var result = new Color32[source.Length];
        for (var i = 0; i < source.Length; i++) {
            var p = source[i];
            result[i] = p.a == 0 || !palette.HasCloak ? p : Recolor(p, palette.Cloak);
        }

        return result;
    }

    private static Color32 Recolor(Color32 p, Color32 cloak) {
        int r = p.r, g = p.g, b = p.b;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        // Capa: gris azulado (más azul que rojo, poco saturado y no muy claro). Los grises apenas azulados (bordes de la
        // máscara junto a la capa) cambian solo en parte: con el corte de golpe la máscara salía con un borde del color
        var weight = Mathf.Clamp01((b - r - 6) / 12f);
        if (weight <= 0f || b < g || max - min > 0x40 || max >= 0xC0) {
            return p;
        }

        var f = (0.299f * r + 0.587f * g + 0.114f * b) / 255f / CloakBaseLuminance;
        float tr, tg, tb;
        if (f <= 1f) {
            tr = cloak.r * f;
            tg = cloak.g * f;
            tb = cloak.b * f;
        } else {
            // Los brillos (más claros que el tono base) van hacia el blanco
            var lift = Mathf.Min(1f, (f - 1f) * 0.5f);
            tr = cloak.r + (255 - cloak.r) * lift;
            tg = cloak.g + (255 - cloak.g) * lift;
            tb = cloak.b + (255 - cloak.b) * lift;
        }

        return new Color32(Mix(r, tr, weight), Mix(g, tg, weight), Mix(b, tb, weight), p.a);
    }

    private static byte Mix(int original, float tinted, float weight) =>
        (byte) Mathf.Clamp(original + (tinted - original) * weight, 0f, 255f);
}

/// <summary>
/// Color de la capa elegido por cada jugador (Pausa › Multijugador › Skin y sonido › Color de la capa), para que los
/// compañeros se distingan en combate. Lo ven todos, también el propio en su caballero.
/// <para>
/// Red: cada jugador anuncia su paleta al host (<see cref="ColorInfo"/>, 4 bytes) y el host la reparte con el jugador
/// delante, igual que las skins. Quien entra recibe la de cada uno.
/// </para>
/// <para>
/// Dibujo: por cada paleta en uso se hace una copia de la hoja del caballero con los colores puestos (en segundo plano;
/// mientras tanto se ve el normal). La pone <see cref="Skins"/> en el bloque de propiedades del cuerpo, en lugar de la
/// textura del juego, cuando ese jugador no lleva skin o este PC no ve las de los demás. Los efectos (tajos, hechizos)
/// siguen como en el juego. La copia se borra cuando nadie usa ya esa paleta.
/// </para>
/// </summary>
internal sealed class KnightColors {
    /// <summary>Paleta de un jugador (jugador → host; host → todos, con el jugador delante).</summary>
    public const MessageType ColorInfo = (MessageType) 137;

    /// <summary>Colecciones del cuerpo que se pintan (el caballero y su animación de la puerta onírica).</summary>
    private static readonly HashSet<string> Collections = new() { "Knight", "Knight Dream Gate Cln" };

    /// <summary>
    /// Espera tras cambiar la paleta propia antes de usarla: al pasar por los tonos del menú no se pinta una hoja por
    /// cada paso.
    /// </summary>
    private const float LocalSettleSeconds = 0.4f;

    /// <summary>Cuánto se guardan los píxeles leídos de la hoja del juego tras el último uso (para elegir en el menú).</summary>
    private const float SourceKeepSeconds = 20f;

    private sealed class Entry {
        public Texture2D Texture;
        public Task<Color32[]> Job;
        public Texture Source;
    }

    private readonly MessageHandler _onInfo;
    private readonly Action<SessionPlayer> _onJoined;
    private readonly Action<SessionPlayer> _onLeft;
    private GameSession _session;

    private readonly Dictionary<ushort, KnightPalette> _worn = new();
    private readonly Dictionary<(string Collection, KnightPalette Palette), Entry> _textures = new();
    private readonly Dictionary<string, (Color32[] Pixels, float LastUsed)> _sources = new();

    private KnightPalette _local;
    private KnightPalette _pendingLocal;
    private float _pendingSince = -1f;
    private KnightPalette? _announced;
    private bool _readThisFrame;
    private float _nextCleanup;

    static KnightColors() {
        MessageRoutes.Register(ColorInfo, Route.Server, ReliableChannel.Social);
    }

    public KnightColors() {
        _onInfo = OnInfo;
        _onJoined = OnPlayerJoined;
        _onLeft = OnPlayerLeft;
        Current = this;
        _local = _pendingLocal = SettingsPalette();
    }

    /// <summary>Los colores del PC actual (existen también jugando solo: el propio se ve igual).</summary>
    public static KnightColors Current { get; private set; }

    /// <summary>La paleta que dicen los ajustes ahora mismo.</summary>
    private static KnightPalette SettingsPalette() {
        var settings = HKMultiplayerMod.Settings;
        return settings == null ? default : KnightPalette.From(settings.CloakColor);
    }

    /// <summary>Guarda el color propio de la capa; se aplica tras un momento sin cambios.</summary>
    public static void SetLocal(KnightColor color) {
        HKMultiplayerMod.Settings.CloakColor = color ?? new KnightColor();
        HKMultiplayerMod.SaveSettings();
    }

    public void Attach(GameSession session) {
        _session = session;
        _worn.Clear();
        _announced = null;
        session.On(ColorInfo, _onInfo);
        session.PlayerJoined += _onJoined;
        session.PlayerLeft += _onLeft;
    }

    public void Detach() {
        if (_session != null) {
            _session.On(ColorInfo, null);
            _session.PlayerJoined -= _onJoined;
            _session.PlayerLeft -= _onLeft;
            _session = null;
        }

        _worn.Clear();
        _announced = null;
        Cleanup();
    }

    public void Update() {
        _readThisFrame = false;
        UpdateLocal();
        FinishJobs();
        if (Time.unscaledTime >= _nextCleanup) {
            _nextCleanup = Time.unscaledTime + 1f;
            Cleanup();
        }

        if (_session == null || !_session.CanSend || _announced is { } announced && announced.Equals(_local)) {
            return;
        }

        _announced = _local;
        var writer = _session.Begin(ColorInfo);
        _local.Write(writer);
        _session.End();
    }

    private void UpdateLocal() {
        var wanted = SettingsPalette();
        if (!wanted.Equals(_pendingLocal)) {
            _pendingLocal = wanted;
            _pendingSince = Time.unscaledTime;
            return;
        }

        if (_pendingSince >= 0f && Time.unscaledTime - _pendingSince >= LocalSettleSeconds && !_local.Equals(wanted)) {
            _pendingSince = -1f;
            _local = wanted;
            Log.Info($"Colores propios: {_local}");
        }
    }

    // =====================================================================================================
    // Red
    // =====================================================================================================

    private void OnInfo(SessionPlayer from, PacketReader reader) {
        if (_session == null) {
            return;
        }

        if (_session.IsHost) {
            // De un jugador: se apunta y se reparte a los demás
            var palette = KnightPalette.Read(reader);
            SetWorn(from, palette);
            foreach (var player in _session.Players) {
                if (player.Id != from.Id && player.Connection != null) {
                    SendInfoTo(player, from.Id, palette);
                }
            }

            return;
        }

        // Del host: la paleta de un jugador
        var id = reader.ReadUShort();
        var playerPalette = KnightPalette.Read(reader);
        if (from.Id != GameSession.HostPlayerId) {
            return;
        }

        foreach (var player in _session.Players) {
            if (player.Id == id && !player.IsLocal) {
                SetWorn(player, playerPalette);
            }
        }
    }

    private void SetWorn(SessionPlayer player, KnightPalette palette) {
        if (player.IsLocal || _worn.TryGetValue(player.Id, out var previous) && previous.Equals(palette)) {
            return;
        }

        _worn[player.Id] = palette;
        Log.Info($"Colores de {player.Name}: {palette}");
    }

    private void SendInfoTo(SessionPlayer target, ushort id, KnightPalette palette) {
        var writer = _session.BeginTo(target, ColorInfo);
        writer.WriteUShort(id);
        palette.Write(writer);
        _session.EndTo();
    }

    private void OnPlayerJoined(SessionPlayer player) {
        // Quien entra recibe la paleta de cada uno (la del host incluida, que no pasa por OnInfo)
        if (_session == null || !_session.IsHost || player.Connection == null) {
            return;
        }

        foreach (var other in _session.Players) {
            if (other.Id == player.Id) {
                continue;
            }

            if (other.IsLocal) {
                SendInfoTo(player, other.Id, _local);
            } else if (_worn.TryGetValue(other.Id, out var palette)) {
                SendInfoTo(player, other.Id, palette);
            }
        }
    }

    private void OnPlayerLeft(SessionPlayer player) => _worn.Remove(player.Id);

    // =====================================================================================================
    // Texturas
    // =====================================================================================================

    /// <summary>La paleta propia en uso (la de los ajustes, tras el momento de espera).</summary>
    public KnightPalette Local => _local;

    /// <summary>Si un jugador (<paramref name="owner"/> null = el propio) eligió algún color.</summary>
    public bool HasColors(ushort? owner) =>
        owner == null ? !_local.IsOriginal : _worn.TryGetValue(owner.Value, out var worn) && !worn.IsOriginal;

    /// <summary>
    /// La hoja con los colores de un jugador (<paramref name="owner"/> null = el propio) para la colección que muestra, o
    /// null si no lleva colores, si no es una colección del cuerpo o si aún se está pintando (se ve el normal).
    /// </summary>
    public Texture TextureFor(ushort? owner, string collection, Texture vanilla) {
        if (vanilla == null || collection == null || !Collections.Contains(collection)) {
            return null;
        }

        var palette = owner == null ? _local : _worn.TryGetValue(owner.Value, out var worn) ? worn : default;
        if (palette.IsOriginal) {
            return null;
        }

        var key = (collection, palette);
        if (_textures.TryGetValue(key, out var entry)) {
            return entry.Texture;
        }

        if (!_sources.TryGetValue(collection, out var source) || source.Pixels == null) {
            ReadSource(collection, vanilla);
            return null;
        }

        _sources[collection] = (source.Pixels, Time.unscaledTime);
        var pixels = source.Pixels;
        _textures[key] = new Entry { Source = vanilla, Job = Task.Run(() => KnightRecolor.Apply(pixels, palette)) };
        return null;
    }

    /// <summary>Colecciones cuya hoja del juego se está leyendo de la tarjeta gráfica.</summary>
    private readonly HashSet<string> _reading = new();

    /// <summary>
    /// Lee los píxeles de la hoja del juego (no se pueden leer directamente). Si la tarjeta lo permite, sin esperar: leerla
    /// de golpe paraba el juego unos 90 ms cada vez que alguien cambiaba de color. Si no, de golpe, una por cuadro.
    /// </summary>
    private void ReadSource(string collection, Texture vanilla) {
        if (_reading.Contains(collection)) {
            return;
        }

        try {
            if (SystemInfo.supportsAsyncGPUReadback) {
                var target = RenderTexture.GetTemporary(vanilla.width, vanilla.height, 0, RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.sRGB);
                Graphics.Blit(vanilla, target);
                _reading.Add(collection);
                AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, request => {
                    _reading.Remove(collection);
                    RenderTexture.ReleaseTemporary(target);
                    if (request.hasError) {
                        Log.Warn($"No se pudo leer la hoja {collection} para pintar los colores");
                        return;
                    }

                    _sources[collection] = (request.GetData<Color32>().ToArray(), Time.unscaledTime);
                });
                return;
            }

            if (_readThisFrame) {
                return;
            }

            _readThisFrame = true;
            _sources[collection] = (AtlasRepair.ReadPixels(vanilla, vanilla.width, vanilla.height), Time.unscaledTime);
        } catch (Exception e) {
            _reading.Remove(collection);
            Log.Warn($"No se pudo leer la hoja {collection} para pintar los colores: {e.Message}");
        }
    }

    /// <summary>Crea la textura de las hojas ya pintadas (una por cuadro: subirla a la tarjeta también cuesta).</summary>
    private void FinishJobs() {
        foreach (var pair in _textures) {
            var entry = pair.Value;
            if (entry.Job is not { IsCompleted: true } job) {
                continue;
            }

            entry.Job = null;
            if (job.IsFaulted) {
                Log.Warn($"No se pudieron pintar los colores ({pair.Key.Palette}): {job.Exception?.GetBaseException().Message}");
                return;
            }

            var source = entry.Source;
            var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false) {
                name = $"{pair.Key.Collection} (colores)",
                filterMode = source.filterMode,
                wrapMode = source.wrapMode
            };
            texture.SetPixels32(job.Result);
            texture.Apply(false, true);
            entry.Texture = texture;
            Log.Info($"Colores pintados en {pair.Key.Collection}: {pair.Key.Palette}");
            return;
        }
    }

    /// <summary>Borra las hojas de paletas que ya no lleva nadie y los píxeles del juego que no se usan hace rato.</summary>
    private void Cleanup() {
        var inUse = new HashSet<KnightPalette> { _local, _pendingLocal };
        foreach (var palette in _worn.Values) {
            inUse.Add(palette);
        }

        foreach (var key in _textures.Keys.Where(k => !inUse.Contains(k.Palette)).ToList()) {
            var entry = _textures[key];
            if (entry.Job != null) {
                continue; // Se borra cuando termine
            }

            if (entry.Texture != null) {
                UnityEngine.Object.Destroy(entry.Texture);
            }

            _textures.Remove(key);
        }

        foreach (var collection in _sources.Keys.ToList()) {
            if (Time.unscaledTime - _sources[collection].LastUsed > SourceKeepSeconds &&
                !_textures.Values.Any(e => e.Job != null)) {
                _sources.Remove(collection);
            }
        }
    }

    /// <summary>Para el panel y las pruebas: la paleta propia y la de cada compañero.</summary>
    public string Describe() =>
        $"propia: {_local}; " + string.Join("; ", _worn.Select(p => $"{p.Key}: {p.Value}")) +
        $"; hojas={_textures.Count(e => e.Value.Texture != null)} pintando={_textures.Count(e => e.Value.Job != null)}";
}
