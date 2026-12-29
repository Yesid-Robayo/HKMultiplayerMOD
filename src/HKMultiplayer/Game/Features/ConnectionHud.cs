using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using UnityEngine;
using UnityEngine.UI;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Aviso de conexión abajo a la izquierda, como en los juegos en línea: un icono de señal y un texto que solo salen cuando
/// algo va mal. Ping alto en amarillo; sin datos del otro lado, en rojo con los segundos que lleva; y al volver, «Conexión
/// recuperada» en verde un momento. Antes un microcorte no se veía y a los 10 s echaba al invitado (issue #29); ahora la
/// conexión aguanta hasta <see cref="NetConstants.TimeoutSeconds"/> y el jugador sabe por qué su compañero se quedó quieto.
/// <para>
/// En el invitado mira el enlace con el host (todo le llega por él); en el host, el del invitado que peor va (ver
/// <see cref="GameSession.TryGetWorstLink"/>). Todo se crea al principio; cada frame solo cambia colores y, si hace falta,
/// el texto.
/// </para>
/// </summary>
internal sealed class ConnectionHud {
    private const int BarCount = 4;

    /// <summary>Segundos sin datos para avisar de que la conexión va mal y para darla por perdida (hasta que vuelva o se corte).</summary>
    private const double UnstableSeconds = 1.5;

    private const double LostSeconds = 5;

    /// <summary>Latencia (ms) a partir de la que se avisa, y por debajo de la que se quita el aviso (para que no parpadee).</summary>
    private const int HighPingMs = 250;

    private const int HighPingClearMs = 200;

    /// <summary>Lo que se ve «Conexión recuperada».</summary>
    private const float RecoveredSeconds = 4f;

    private static readonly Color Yellow = new(1f, 0.85f, 0.3f, 1f);
    private static readonly Color Red = new(1f, 0.38f, 0.32f, 1f);
    private static readonly Color Green = new(0.55f, 1f, 0.6f, 1f);
    private static readonly Color Dim = new(1f, 1f, 1f, 0.25f);

    /// <summary>Esquina en la que va (el centro del aviso en vertical), y su alto.</summary>
    private static readonly Vector2 Corner = new(36f, 36f);

    private const float BoxHeight = 36f;

    /// <summary>Qué avisos se ven en este PC: todos, solo los cortes (sin el del ping alto) o ninguno.</summary>
    public const int ShowAll = 0;
    public const int ShowDrops = 1;
    public const int ShowNone = 2;

    /// <summary>Lo elegido por el jugador (un valor raro en el archivo de ajustes cuenta como «todos»).</summary>
    public static int Shown => HKMultiplayerMod.Settings.ConnectionWarnings is ShowDrops or ShowNone ? HKMultiplayerMod.Settings.ConnectionWarnings : ShowAll;

    /// <summary>Pasa a la opción siguiente y la guarda.</summary>
    public static void NextShown() {
        HKMultiplayerMod.Settings.ConnectionWarnings = (Shown + 1) % 3;
        HKMultiplayerMod.SaveSettings();
    }

    public static string ShownLabel() => Shown switch {
        ShowDrops => Lang.T("Avisos de conexión: Solo cortes", "Connection warnings: Drops only"),
        ShowNone => Lang.T("Avisos de conexión: Ninguno", "Connection warnings: None"),
        _ => Lang.T("Avisos de conexión: Todos", "Connection warnings: All")
    };

    private static bool Visible(Level level) => Shown switch {
        ShowNone => false,
        ShowDrops => level != Level.HighPing,
        _ => true
    };

    private enum Level {
        None,
        Recovered,
        HighPing,
        Unstable,
        Lost
    }

    private GameSession _session;
    private RectTransform _root;
    private readonly Image[] _bars = new Image[BarCount];
    private Text _text;
    private Image _background;
    private bool _visible;

    private Level _shown = Level.None;
    private int _shownValue;
    private string _shownName;
    private bool _highPing;
    private bool _wasSilent;
    private float _recoveredUntil;

    public void Attach(GameSession session) {
        _session = session;
        _highPing = _wasSilent = false;
        _recoveredUntil = 0f;
    }

    public void Detach() {
        _session = null;
        SetVisible(false);
    }

    private void Build() {
        _root = HudCanvas.NewGroup("Conexión");
        // Abajo a la izquierda y en pequeño: arriba en el centro estorbaba, y con un ping alto se quedaba ahí todo el rato
        _root.anchorMin = _root.anchorMax = Vector2.zero;
        _root.anchoredPosition = Corner;
        // Fondo oscuro detrás del icono y el texto: sobre una sala clara no se leía
        _background = HudCanvas.NewImage("Fondo", _root, null, new Vector2(300f, BoxHeight), new Color(0f, 0f, 0f, 0.6f));
        _background.rectTransform.anchorMin = _background.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        // Barras de señal de menos a más altas, a la izquierda del texto
        for (var i = 0; i < BarCount; i++) {
            var height = 7f + i * 5f;
            var bar = HudCanvas.NewImage($"Barra {i + 1}", _root, null, new Vector2(5f, height), Dim);
            bar.rectTransform.anchorMin = bar.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            bar.rectTransform.pivot = new Vector2(0.5f, 0f);
            _bars[i] = bar;
        }

        _text = HudCanvas.NewText("Texto", _root, 22, TextAnchor.MiddleLeft);
        _text.rectTransform.anchorMin = _text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        _text.rectTransform.pivot = new Vector2(0f, 0.5f);
        _root.gameObject.SetActive(false);
    }

    /// <summary>Coloca el icono y el texto desde el borde izquierdo y ajusta el fondo al ancho del texto que se acaba de poner.</summary>
    private void Layout() {
        const float icon = 27f;
        const float gap = 10f;
        const float padding = 12f;
        for (var i = 0; i < BarCount; i++) {
            _bars[i].rectTransform.anchoredPosition = new Vector2(padding + 3f + i * 7f, -11f);
        }

        _text.rectTransform.anchoredPosition = new Vector2(padding + icon + gap, 0f);
        var width = padding * 2f + icon + gap + _text.preferredWidth;
        _background.rectTransform.sizeDelta = new Vector2(width, BoxHeight);
        _background.rectTransform.anchoredPosition = new Vector2(width / 2f, 0f);
    }

    private void SetVisible(bool visible) {
        if (_visible == visible) {
            return;
        }

        _visible = visible;
        if (_root != null) {
            _root.gameObject.SetActive(visible);
        }
    }

    /// <summary>Llamar una vez por frame, con el resto del HUD.</summary>
    public void Update(string scene) {
        if (_session == null || scene.Length == 0 || HudCanvas.GameHudHidden() ||
            !_session.TryGetWorstLink(out var player, out var silent, out var ping)) {
            _wasSilent = false;
            SetVisible(false);
            return;
        }

        _highPing = _highPing ? ping >= HighPingClearMs : ping >= HighPingMs;
        var level = silent >= LostSeconds ? Level.Lost
            : silent >= UnstableSeconds ? Level.Unstable
            : _highPing ? Level.HighPing
            : Time.unscaledTime < _recoveredUntil ? Level.Recovered
            : Level.None;
        if (level is Level.Unstable or Level.Lost) {
            _wasSilent = true;
        } else if (_wasSilent && silent < 0.5) {
            // Volvió la red: lo pendiente ya se está poniendo al día (ver NetConstants.TimeoutSeconds)
            _wasSilent = false;
            _recoveredUntil = Time.unscaledTime + RecoveredSeconds;
            level = _highPing ? Level.HighPing : Level.Recovered;
        }

        if (level == Level.None || !Visible(level)) {
            SetVisible(false);
            return;
        }

        if (_root == null) {
            Build();
        }

        SetVisible(true);
        // El texto solo se rehace cuando cambia lo que dice (los segundos o el ping, de 10 en 10 ms)
        var value = level == Level.Lost ? (int) silent : level == Level.HighPing ? ping / 10 * 10 : 0;
        var name = player?.Name;
        if (level != _shown || value != _shownValue || !ReferenceEquals(name, _shownName)) {
            _shown = level;
            _shownValue = value;
            _shownName = name;
            var who = !string.IsNullOrEmpty(name) ? name : Lang.T("el host", "the host");
            _text.text = level switch {
                Level.Lost => Lang.F("Sin conexión con {0}: esperando ({1} s)", "No connection with {0}: waiting ({1} s)",
                    who, value),
                Level.Unstable => Lang.F("Conexión inestable con {0}", "Unstable connection with {0}", who),
                Level.HighPing => Lang.F("Ping alto: {0} ms", "High ping: {0} ms", value),
                _ => Lang.T("Conexión recuperada", "Connection restored")
            };
            var color = level switch {
                Level.Lost or Level.Unstable => Red,
                Level.HighPing => Yellow,
                _ => Green
            };
            _text.color = color;
            var lit = level switch {
                Level.Lost => 0,
                Level.Unstable => 1,
                Level.HighPing => 2,
                _ => BarCount
            };
            for (var i = 0; i < BarCount; i++) {
                _bars[i].color = i < lit ? color : Dim;
            }

            Layout();
        }
    }
}
