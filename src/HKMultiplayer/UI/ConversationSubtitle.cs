using UnityEngine;
using UnityEngine.UI;

namespace HKMultiplayer.UI;

/// <summary>
/// Panel tipo subtítulo abajo en el centro de la pantalla, con el nombre de un compañero y el texto de la página que está
/// leyendo. No bloquea nada: no recibe clics ni toca el movimiento. Aparece y desaparece con un fundido corto. Se crea una
/// vez y se reutiliza.
/// </summary>
internal sealed class ConversationSubtitle : MonoBehaviour {
    private const float FadeSpeed = 6f;

    private static ConversationSubtitle _instance;
    private Text _name;
    private Text _body;
    private CanvasGroup _group;
    private bool _visible;

    /// <summary>Muestra (o cambia) el texto del panel con un fundido de entrada.</summary>
    public static void Show(string playerName, string text) {
        if (_instance == null) {
            Create();
        }

        _instance._name.text = playerName;
        _instance._body.text = text;
        _instance._visible = true;
    }

    /// <summary>Oculta el panel con un fundido de salida.</summary>
    public static void Hide() {
        if (_instance != null) {
            _instance._visible = false;
        }
    }

    private static void Create() {
        var root = new GameObject("HKMultiplayer Subtitulo", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        DontDestroyOnLoad(root);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 505;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        var background = new GameObject("Fondo", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(root.transform, false);
        var backgroundRect = (RectTransform) background.transform;
        backgroundRect.anchorMin = new Vector2(0.5f, 0f);
        backgroundRect.anchorMax = new Vector2(0.5f, 0f);
        backgroundRect.pivot = new Vector2(0.5f, 0f);
        backgroundRect.anchoredPosition = new Vector2(0f, 60f);
        backgroundRect.sizeDelta = new Vector2(1100f, 230f);
        var image = background.GetComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0.55f);
        image.raycastTarget = false;

        var font = FindGameFont() ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        // El nombre va en una franja fija de arriba (40 px) y el texto en el resto. Con franjas en porcentaje, la del nombre
        // quedaba más baja que su letra y, como el texto se recorta en vertical, no se dibujaba
        var name = CreateText("Nombre", background.transform, font, 26, new Color(0.75f, 0.75f, 0.75f),
            TextAnchor.MiddleCenter, new Vector2(0f, 1f), Vector2.one, new Vector2(30f, -44f), new Vector2(-30f, -4f));
        var body = CreateText("Texto", background.transform, font, 32, Color.white, TextAnchor.UpperCenter,
            Vector2.zero, Vector2.one, new Vector2(30f, 10f), new Vector2(-30f, -46f));

        _instance = root.AddComponent<ConversationSubtitle>();
        _instance._name = name;
        _instance._body = body;
        _instance._group = root.GetComponent<CanvasGroup>();
        _instance._group.alpha = 0f;
        _instance._group.blocksRaycasts = false;
        _instance._group.interactable = false;
    }

    private static Text CreateText(string objectName, Transform parent, Font font, int size, Color color, TextAnchor anchor,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax) {
        var textObject = new GameObject(objectName, typeof(RectTransform), typeof(Text), typeof(Shadow));
        textObject.transform.SetParent(parent, false);
        var rect = (RectTransform) textObject.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
        var text = textObject.GetComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.alignment = anchor;
        text.color = color;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        textObject.GetComponent<Shadow>().effectDistance = new Vector2(2f, -2f);
        return text;
    }

    private static Font FindGameFont() {
        foreach (var font in Resources.FindObjectsOfTypeAll<Font>()) {
            if (font.name.Contains("Perpetua")) {
                return font;
            }
        }

        return null;
    }

    private void Update() {
        var target = _visible ? 1f : 0f;
        _group.alpha = Mathf.MoveTowards(_group.alpha, target, Time.unscaledDeltaTime * FadeSpeed);
    }
}
