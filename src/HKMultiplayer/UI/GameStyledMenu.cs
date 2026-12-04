using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using HKMultiplayer.Game.Features;
using HKMultiplayer.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HKMultiplayer.UI;

/// <summary>
/// Base de las pantallas del mod con el aspecto de los menús del juego: copia de la pantalla "Extras" (título,
/// adorno, "Volver" y sus transiciones) con el contenido vaciado y dividido en páginas, y piezas para rellenarlas
/// (botones copiados de los del juego, textos y campos de texto con su letra).
/// <para>Las rutinas corren en el UIManager: la pantalla se desactiva al ocultarse y cortaría las suyas.</para>
/// </summary>
internal abstract class GameStyledMenu : MonoBehaviour {
    protected MenuScreen Screen;
    protected Font TitleFont;
    protected Font BodyFont;
    private GameObject _buttonTemplate;
    private RectTransform _content;
    private readonly Dictionary<int, GameObject> _pages = new();
    private readonly Dictionary<int, Selectable> _firstSelectable = new();

    // ---- Páginas del menú (como en el coop de Silksong): tres tamaños de letra y aire fijo. Van centradas, y lo que es
    // una lista (ajustes, jugadores, compañeros) va en una columna centrada con sus elementos a la izquierda (AddList):
    // centradas, unas frases más largas que otras no quedaban alineadas ----

    /// <summary>Títulos de sección (letra de títulos).</summary>
    protected const int HeadingSize = 44;

    /// <summary>Todos los botones de las páginas del menú (letra de títulos).</summary>
    protected const int ButtonSize = 40;

    /// <summary>
    /// Textos informativos (estado de los compañeros, código, jugadores, notas). Van con la letra de títulos, un poco más
    /// pequeña que la de los botones: con la letra de texto (Perpetua) salían mucho más bajos que los botones.
    /// </summary>
    protected const int InfoSize = 35;

    /// <summary>Hueco entre filas de una página del menú.</summary>
    protected const float RowGap = 24f;

    /// <summary>Hueco entre bloques de una página del menú.</summary>
    protected const float SectionGap = 84f;

    private const float LeftButtonHeight = 76f;

    /// <summary>
    /// Aire entre los textos de dos botones de una misma fila: el cursor del juego (la flor de cada lado) asoma a los lados
    /// del texto y no debe tapar el del vecino.
    /// </summary>
    protected const float LeftRowSpacing = 150f;

    private const float ParagraphWidth = 1080f;

    /// <summary>Cuánto más abajo llega el contenido que en la pantalla de extras del juego (ver Prepare).</summary>
    private const float ContentExtraBottom = 150f;

    protected int CurrentPage { get; private set; }
    protected bool Busy { get; set; }

    protected static readonly System.Reflection.MethodInfo SetMenuState = typeof(UIManager).GetMethod(
        "SetMenuState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>Crea la pantalla (copia de Extras) con su componente de menú.</summary>
    protected static T CreateScreen<T>(UIManager ui, string name, string title) where T : GameStyledMenu {
        var extras = ui.extrasMenuScreen;
        var screenObject = Instantiate(extras.gameObject, extras.transform.parent);
        screenObject.name = name;
        screenObject.SetActive(false);
        var menu = screenObject.AddComponent<T>();
        // Sus textos se ponen ahora, en el idioma de ahora (aunque el menú no se abra hasta más tarde)
        menu._labelledIn = Lang.Current;
        menu.Screen = screenObject.GetComponent<MenuScreen>();
        menu.TitleFont = ui.mainMenuButtons.startButton.GetComponentInChildren<Text>(true).font;
        menu.BodyFont = Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f => f.name.Contains("Perpetua")) ??
                        menu.TitleFont;
        menu.Prepare(title);
        return menu;
    }

    private void Prepare(string title) {
        RemoveLocalization(gameObject);
        var cheat = transform.Find("CheatCodeListener");
        if (cheat != null) {
            Destroy(cheat.gameObject);
        }

        Screen.title.GetComponent<Text>().text = title;
        _content = (RectTransform) Screen.content.transform;
        var template = _content.GetComponentsInChildren<MenuButton>(true).First(b => b.name == "CreditsButton");
        _buttonTemplate = Instantiate(template.gameObject, transform);
        _buttonTemplate.SetActive(false);
        foreach (Transform child in _content) {
            Destroy(child.gameObject);
        }

        ConfigureVertical(_content.GetComponent<VerticalLayoutGroup>());
        // El contenido baja hasta cerca de "Volver": las páginas del mod tienen más filas que la de extras del juego
        _content.offsetMin = new Vector2(_content.offsetMin.x, _content.offsetMin.y - ContentExtraBottom);
        GetComponent<MenuButtonList>()?.ClearSelectables();

        var back = Screen.controls.GetComponentInChildren<MenuButton>(true);
        BackButton = back;
        MakeCustom(back, Lang.T("Volver", "Back"), OnBack);
        back.cancelAction = CancelAction.CustomCancelAction;
        back.customCancelAction = _ => OnBack();
    }

    /// <summary>"Volver" o Escape.</summary>
    protected abstract void OnBack();

    // =====================================================================================================
    // Páginas
    // =====================================================================================================

    /// <summary>
    /// Crea una página. Con <paramref name="menu"/>, es una página del menú: centrada, con los tres tamaños de letra y aire
    /// entre filas (las listas, con <see cref="AddList"/>); si no, centrada y sin separación, como en el menú del título.
    /// </summary>
    protected GameObject NewPage(int page, bool menu = false) {
        var pageObject = new GameObject($"Page{page}", typeof(RectTransform), typeof(VerticalLayoutGroup));
        pageObject.transform.SetParent(_content, false);
        ConfigureVertical(pageObject.GetComponent<VerticalLayoutGroup>(), menu);
        if (menu) {
            pageObject.AddComponent<MenuPage>();
        }

        _pages[page] = pageObject;
        return pageObject;
    }

    /// <summary>Marca de una página del menú (ver <see cref="IsMenu"/>).</summary>
    private sealed class MenuPage : MonoBehaviour {
    }

    /// <summary>
    /// Una lista dentro de una página del menú: una columna que mide lo que su elemento más ancho, centrada en la página,
    /// con sus elementos (botones, textos y filas) alineados a la izquierda.
    /// </summary>
    protected static GameObject AddList(GameObject parent, string name = "List") {
        var list = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
        list.transform.SetParent(parent.transform, false);
        var layout = list.GetComponent<VerticalLayoutGroup>();
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = false;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.spacing = RowGap;
        return list;
    }

    protected void ShowPage(int page, bool instant = false) {
        OnPageShowing(page);
        if (instant || !gameObject.activeInHierarchy) {
            SwitchTo(page);
            return;
        }

        UIManager.instance.StartCoroutine(SwitchRoutine(page));
    }

    /// <summary>Antes de mostrar una página (para refrescar su contenido).</summary>
    protected virtual void OnPageShowing(int page) {
    }

    private IEnumerator SwitchRoutine(int page) {
        Busy = true;
        var ui = UIManager.instance;
        yield return ui.StartCoroutine(ui.FadeOutCanvasGroup(Screen.content));
        SwitchTo(page);
        yield return ui.StartCoroutine(ui.FadeInCanvasGroup(Screen.content));
        Busy = false;
        SelectFirst();
    }

    /// <summary>El botón "Volver" de abajo, el mismo en todas las páginas.</summary>
    protected MenuButton BackButton { get; private set; }

    private float _nextNavigationCheck;

    private void LateUpdate() {
        if (Time.unscaledTime < _nextNavigationCheck || Screen == null || !Screen.gameObject.activeInHierarchy) {
            return;
        }

        _nextNavigationCheck = Time.unscaledTime + 0.5f;
        UpdateNavigation();
    }

    /// <summary>
    /// Navegación con el mando (y las flechas) entre las piezas de la página, hecha con su posición: filas de arriba abajo,
    /// izquierda y derecha dentro de la fila, y arriba y abajo a la pieza de la fila vecina más cercana en horizontal; de
    /// la última, a "Volver". Antes no se podía usar con el mando (issue #7): el `Awake` de los botones del juego
    /// (`MenuSelectable`) les pone navegación explícita sin destinos al encenderse la página, y la automática de Unity se
    /// saltaba los campos de texto (desplazados a la derecha) y la fila de botones del panel de partida (un botón de todo
    /// el ancho debajo le ganaba). Se rehace cada medio segundo porque las páginas cambian (amigos, mundos, compañeros).
    /// Solo las piezas que se pueden usar: una opción de solo lectura resaltada no deja ni subir ni bajar.
    /// </summary>
    /// <summary>Idioma con el que están rotulados los textos del menú (al cambiarlo se vuelven a rotular).</summary>
    private TeamCherry.Localization.LanguageCode? _labelledIn;

    /// <summary>Llamar cada frame desde el Update del menú: si cambió el idioma del juego, rotula el menú de nuevo.</summary>
    protected void FollowLanguage() {
        var language = Lang.Current;
        if (_labelledIn == null || _labelledIn == language) {
            _labelledIn ??= language;
            return;
        }

        _labelledIn = language;
        Lang.Relabel(Screen != null ? Screen : this);
    }

    private void UpdateNavigation() {
        if (!_pages.TryGetValue(CurrentPage, out var pageObject) || pageObject == null || !pageObject.activeInHierarchy) {
            return;
        }

        var items = pageObject.GetComponentsInChildren<Selectable>(false)
            .Where(item => item.IsInteractable() && item.transform is RectTransform)
            .Select(item => (Item: item, Center: CenterOf(item), Height: HeightOf(item)))
            .OrderByDescending(entry => entry.Center.y)
            .ToList();
        var rows = new List<List<(Selectable Item, Vector3 Center, float Height)>>();
        foreach (var entry in items) {
            var row = rows.Count > 0 ? rows[rows.Count - 1] : null;
            if (row != null && Mathf.Abs(row[0].Center.y - entry.Center.y) < Mathf.Max(row[0].Height, entry.Height) * 0.5f) {
                row.Add(entry);
            } else {
                rows.Add(new List<(Selectable, Vector3, float)> { entry });
            }
        }

        foreach (var row in rows) {
            row.Sort((a, b) => a.Center.x.CompareTo(b.Center.x));
        }

        var back = BackButton != null && BackButton.gameObject.activeInHierarchy && BackButton.IsInteractable() ? BackButton : null;
        for (var r = 0; r < rows.Count; r++) {
            var row = rows[r];
            for (var i = 0; i < row.Count; i++) {
                var x = row[i].Center.x;
                row[i].Item.navigation = new Navigation {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = i > 0 ? row[i - 1].Item : null,
                    selectOnRight = i < row.Count - 1 ? row[i + 1].Item : null,
                    selectOnUp = r > 0 ? Nearest(rows[r - 1], x) : null,
                    selectOnDown = r < rows.Count - 1 ? Nearest(rows[r + 1], x) : back
                };
            }
        }

        if (back != null) {
            back.navigation = new Navigation {
                mode = Navigation.Mode.Explicit,
                selectOnUp = rows.Count > 0 ? Nearest(rows[rows.Count - 1], CenterOf(back).x) : null
            };
        }
    }

    private static Selectable Nearest(List<(Selectable Item, Vector3 Center, float Height)> row, float x) {
        var best = row[0];
        foreach (var entry in row) {
            if (Mathf.Abs(entry.Center.x - x) < Mathf.Abs(best.Center.x - x)) {
                best = entry;
            }
        }

        return best.Item;
    }

    private static Vector3 CenterOf(Selectable item) {
        var rect = (RectTransform) item.transform;
        return rect.TransformPoint(rect.rect.center);
    }

    private static float HeightOf(Selectable item) {
        var rect = (RectTransform) item.transform;
        return Mathf.Abs(rect.rect.height * rect.lossyScale.y);
    }

    private void SwitchTo(int page) {
        CurrentPage = page;
        foreach (var pair in _pages) {
            pair.Value.SetActive(pair.Key == page);
        }

        Screen.defaultHighlight = FirstSelectable(page);
        if (Screen.gameObject.activeInHierarchy) {
            UpdateNavigation();
        }

        SelectFirst();
    }

    /// <summary>
    /// El que se resalta al mostrar la página: uno que se pueda usar, y mejor que no sea un campo de texto. Las opciones de
    /// solo lectura (los ajustes del host en el invitado) no responden ni a subir o bajar (`MenuOptionHorizontal.OnMove`
    /// no hace nada si no es interactiva): resaltada una, con mando o teclado solo se podía volver atrás. Un campo de texto
    /// resaltado al abrir se come Aceptar y no tiene Cancelar.
    /// </summary>
    private Selectable FirstSelectable(int page) {
        if (_firstSelectable.TryGetValue(page, out var first) && first != null && first.gameObject.activeInHierarchy &&
            first.IsInteractable()) {
            return first;
        }

        if (!_pages.TryGetValue(page, out var pageObject)) {
            return null;
        }

        var all = pageObject.GetComponentsInChildren<Selectable>(false);
        return all.FirstOrDefault(s => s.IsInteractable() && s is not InputField) ??
               all.FirstOrDefault(s => s.IsInteractable()) ?? all.FirstOrDefault();
    }

    protected void SelectFirst() {
        var first = FirstSelectable(CurrentPage);
        if (gameObject.activeInHierarchy && first != null && EventSystem.current != null) {
            EventSystem.current.SetSelectedGameObject(first.gameObject);
        }
    }

    /// <summary>Elemento que se resalta al mostrar la página (si no, el primero que haya).</summary>
    protected void SetFirst(int page, Selectable selectable) => _firstSelectable[page] = selectable;

    // =====================================================================================================
    // Piezas
    // =====================================================================================================

    /// <summary>
    /// Botón copiado del juego. En una página del menú va con <see cref="ButtonSize"/> (se ignora
    /// <paramref name="fontSize"/>) y mide lo que su texto; en una lista, con el texto pegado a su borde izquierdo.
    /// </summary>
    protected MenuButton AddButton(GameObject parent, string text, Action action, int fontSize = 0, float width = 0) {
        var menu = IsMenu(parent);
        return CreateButton(parent, text, action, menu ? ButtonSize : fontSize, width, menu, IsLeft(parent));
    }

    private MenuButton CreateButton(GameObject parent, string text, Action action, int fontSize, float width, bool menu,
        bool alignLeft) {
        var buttonObject = Instantiate(_buttonTemplate, parent.transform, false);
        buttonObject.name = text;
        buttonObject.SetActive(true);
        var button = buttonObject.GetComponent<MenuButton>();
        MakeCustom(button, text, action);
        button.cancelAction = CancelAction.CustomCancelAction;
        button.customCancelAction = _ => OnBack();
        var nav = button.navigation;
        nav.mode = Navigation.Mode.Automatic;
        button.navigation = nav;
        if (fontSize > 0) {
            buttonObject.GetComponentInChildren<Text>(true).fontSize = fontSize;
        }

        var element = buttonObject.AddComponent<LayoutElement>();
        element.preferredHeight = menu ? LeftButtonHeight : 84;
        if (width > 0) {
            element.preferredWidth = width;
        }

        if (alignLeft) {
            AlignLabelLeft(button);
        }

        if (menu && width <= 0) {
            FitToText(button);
        }

        return button;
    }

    /// <summary>
    /// En una página del menú el botón mide lo que su texto: centrado queda en su sitio, en una lista su texto empieza
    /// donde empieza la lista y en una fila el aire entre textos es siempre <see cref="LeftRowSpacing"/>, cambie el texto o
    /// el idioma.
    /// </summary>
    private static void FitToText(MenuButton button) {
        if (button == null) {
            return;
        }

        var label = button.GetComponentInChildren<Text>(true);
        var element = button.GetComponent<LayoutElement>();
        if (label != null && element != null) {
            element.preferredWidth = Mathf.Ceil(label.preferredWidth) + 4f;
        }
    }

    /// <summary>
    /// Pega el texto del botón a su borde izquierdo: el texto se ancla y se pivota a la izquierda (conserva la parte
    /// vertical) y los adornos de selección, que cuelgan de sus bordes, lo siguen.
    /// </summary>
    private static void AlignLabelLeft(MenuButton button) {
        var label = button.GetComponentInChildren<Text>(true);
        if (label == null) {
            return;
        }

        var rect = label.rectTransform;
        rect.anchorMin = new Vector2(0f, rect.anchorMin.y);
        rect.anchorMax = new Vector2(0f, rect.anchorMax.y);
        rect.pivot = new Vector2(0f, rect.pivot.y);
        rect.anchoredPosition = new Vector2(0f, rect.anchoredPosition.y);
        label.alignment = TextAnchor.MiddleLeft;
    }

    /// <summary>Si lo que se añade a este padre va alineado a la izquierda (una lista o una fila dentro de ella).</summary>
    protected static bool IsLeft(GameObject parent) {
        if (parent == null) {
            return false;
        }

        var vertical = parent.GetComponent<VerticalLayoutGroup>();
        if (vertical != null) {
            return vertical.childAlignment == TextAnchor.UpperLeft;
        }

        var horizontal = parent.GetComponent<HorizontalLayoutGroup>();
        return horizontal != null && horizontal.childAlignment == TextAnchor.MiddleLeft;
    }

    /// <summary>Si este padre está en una página del menú (ver <see cref="NewPage"/>).</summary>
    protected static bool IsMenu(GameObject parent) => parent != null && parent.GetComponentInParent<MenuPage>(true) != null;

    /// <summary>Aire entre bloques de una página: <see cref="SectionGap"/> en total entre las dos filas vecinas.</summary>
    protected static void AddSection(GameObject parent) =>
        AddSpace(parent, IsMenu(parent) ? SectionGap - 2f * RowGap : SectionGap);

    /// <summary>Azul de Discord (#5865F2), casi opaco, para el fondo de los carteles que llevan al servidor.</summary>
    private static readonly Color DiscordColor = new(0.345f, 0.396f, 0.949f, 0.92f);

    private const string DiscordLogoResource = "HKMultiplayer.Resources.discord-symbol-white.png";
    private static Sprite _discordLogo;
    private static bool _discordLogoLoaded;

    /// <summary>
    /// El logo oficial de Discord (blanco, del kit de marca de Discord y sin modificar), que va dentro del DLL. Se carga una
    /// vez. null si no se pudo: el cartel sale entonces sin él.
    /// </summary>
    private static Sprite DiscordLogo() {
        if (_discordLogoLoaded) {
            return _discordLogo;
        }

        _discordLogoLoaded = true;
        try {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(DiscordLogoResource);
            if (stream == null) {
                Log.Warn("Discord: el logo no está dentro del mod; el cartel sale sin él");
                return null;
            }

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(memory.ToArray(), true)) {
                Log.Warn("Discord: no se pudo leer el logo; el cartel sale sin él");
                return null;
            }

            texture.filterMode = FilterMode.Bilinear;
            _discordLogo = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        } catch (Exception e) {
            Log.Warn($"Discord: no se pudo cargar el logo: {e.Message}");
        }

        return _discordLogo;
    }

    /// <summary>
    /// Cartel de Discord: una franja azul de Discord con el logo oficial blanco a la izquierda y, centrados, un botón del
    /// menú (misma letra y adornos al elegirlo, con ratón, teclado o mando) y debajo una línea de detalle en la letra de
    /// texto. Con <paramref name="belowPage"/> va anclado justo debajo de la página, fuera de su lista: la del menú
    /// Multijugador ya está llena y meterlo dentro aplastaba todo lo demás.
    /// </summary>
    protected MenuButton AddDiscordBanner(GameObject page, string title, string detail, Action action, bool belowPage = false) {
        const float width = 900f;
        const float height = 136f;
        var panel = new GameObject("DiscordBanner", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup),
            typeof(LayoutElement));
        panel.transform.SetParent(page.transform, false);
        var tint = panel.GetComponent<Image>();
        tint.color = DiscordColor;
        tint.raycastTarget = false;
        var layout = panel.GetComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.padding = new RectOffset(20, 20, 6, 10);
        var element = panel.GetComponent<LayoutElement>();
        element.preferredWidth = width;
        element.preferredHeight = height;
        if (belowPage) {
            element.ignoreLayout = true;
            var rect = (RectTransform) panel.transform;
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -4f);
            rect.sizeDelta = new Vector2(width, height);
        }

        // El logo, a la izquierda de la franja y a media altura (fuera de la lista del panel, que centra el texto)
        var logo = DiscordLogo();
        if (logo != null) {
            var iconObject = new GameObject("DiscordLogo", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            iconObject.transform.SetParent(panel.transform, false);
            iconObject.GetComponent<LayoutElement>().ignoreLayout = true;
            var iconRect = (RectTransform) iconObject.transform;
            iconRect.anchorMin = new Vector2(0f, 0.5f);
            iconRect.anchorMax = new Vector2(0f, 0.5f);
            iconRect.pivot = new Vector2(0f, 0.5f);
            iconRect.anchoredPosition = new Vector2(34f, 0f);
            iconRect.sizeDelta = new Vector2(66f * logo.rect.width / logo.rect.height, 66f);
            var iconImage = iconObject.GetComponent<Image>();
            iconImage.sprite = logo;
            iconImage.preserveAspect = true;
            iconImage.raycastTarget = false;
        }

        var row = AddRow(panel, "Discord", 84, 18);

        var button = AddButton(row, title, action, 42);
        // La fila reparte el ancho según lo que pide cada uno: el botón pide el de su texto (más los adornos de selección
        // a los lados); sin esto se quedaba sin ancho y el texto tapaba el logo
        var label = button.GetComponentInChildren<Text>(true);
        if (label != null) {
            button.GetComponent<LayoutElement>().preferredWidth = label.preferredWidth + 140f;
        }

        // Detalle, en la letra de texto (la de títulos lo pone todo en versalitas y en pequeño se lee mal)
        var detailObject = new GameObject("Detail", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        detailObject.transform.SetParent(panel.transform, false);
        var detailText = detailObject.GetComponent<Text>();
        detailText.font = BodyFont;
        detailText.fontSize = 30;
        detailText.alignment = TextAnchor.MiddleCenter;
        detailText.color = new Color(1f, 1f, 1f, 0.92f);
        detailText.raycastTarget = false;
        detailText.text = detail;
        detailObject.GetComponent<LayoutElement>().preferredHeight = 40f;
        return button;
    }

    /// <summary>Cambia el texto de un botón ya creado.</summary>
    protected static void SetButtonText(MenuButton button, string text) {
        var label = button.GetComponentInChildren<Text>(true);
        if (label != null && label.text != text) {
            label.text = text;
            if (IsMenu(button.transform.parent != null ? button.transform.parent.gameObject : null)) {
                FitToText(button);
            }
        }
    }

    /// <summary>
    /// Activa o desactiva un botón y lo deja ver: desactivado, su texto queda apagado (el botón del juego no cambia de
    /// aspecto por sí solo y parecía que se podía pulsar).
    /// </summary>
    protected static void SetButtonEnabled(MenuButton button, bool enabled) {
        if (button.interactable != enabled) {
            button.interactable = enabled;
        }

        var label = button.GetComponentInChildren<Text>(true);
        if (label != null) {
            var color = label.color;
            var alpha = enabled ? 1f : 0.35f;
            if (!Mathf.Approximately(color.a, alpha)) {
                color.a = alpha;
                label.color = color;
            }
        }
    }

    protected Text AddText(GameObject parent, string text, int size, bool title = false) {
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        textObject.transform.SetParent(parent.transform, false);
        var label = textObject.GetComponent<Text>();
        // Los informativos de las páginas del menú van con la letra de títulos (ver InfoSize)
        var menu = IsMenu(parent);
        label.font = title || size == InfoSize && menu ? TitleFont : BodyFont;
        label.fontSize = size;
        label.alignment = IsLeft(parent) ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
        label.color = new Color(1f, 1f, 1f, 0.9f);
        label.text = text;
        label.raycastTarget = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        textObject.GetComponent<LayoutElement>().preferredHeight = size * (menu ? 1.3f : 1.6f);
        return label;
    }

    /// <summary>
    /// Párrafo que ocupa las líneas que necesite (su alto lo da el texto). En una página del menú va centrado (en una
    /// lista, a la izquierda) y con un ancho fijo para que parta las líneas; con <paramref name="natural"/>, mide lo que
    /// su línea más larga (las listas de jugadores y compañeros, que no se parten).
    /// </summary>
    protected Text AddParagraph(GameObject parent, int size, bool natural = false) {
        var label = AddText(parent, string.Empty, size);
        var menu = IsMenu(parent);
        label.alignment = menu && !IsLeft(parent) ? TextAnchor.UpperCenter : TextAnchor.UpperLeft;
        var element = label.GetComponent<LayoutElement>();
        element.preferredHeight = -1;
        if (menu && !natural) {
            element.preferredWidth = ParagraphWidth;
        }

        label.verticalOverflow = VerticalWrapMode.Overflow;
        return label;
    }

    // =====================================================================================================
    // Reportar un problema (ver BugReport): la misma página en el menú del título y en el de la pausa
    // =====================================================================================================

    private Text _reportIntro;
    private readonly Text[] _reportSteps = new Text[4];
    private Text _reportStatus;
    private Text _reportPrivacy;

    /// <summary>Hueco entre filas de la página de reporte alineada a la izquierda: es casi toda texto.</summary>
    private const float ReportRowGap = 12f;

    /// <summary>
    /// Con <paramref name="menu"/>, como las demás páginas del menú: título y botones centrados, y la explicación y los pasos
    /// en una lista, a la izquierda.
    /// </summary>
    protected void BuildReportPage(int page, bool menu = false) {
        var report = NewPage(page, menu);
        var steps = report;
        if (menu) {
            // Es casi toda texto: con el aire de las demás páginas no cabe
            report.GetComponent<VerticalLayoutGroup>().spacing = ReportRowGap;
        }

        AddText(report, Lang.T("Reportar un problema", "Report a problem"), menu ? HeadingSize : 46, title: true);
        if (menu) {
            steps = AddList(report, "Steps");
            steps.GetComponent<VerticalLayoutGroup>().spacing = ReportRowGap;
        }

        _reportIntro = AddParagraph(steps, menu ? 30 : 38);
        if (!menu) {
            AddSpace(report, 8);
        }

        for (var i = 0; i < _reportSteps.Length; i++) {
            _reportSteps[i] = AddParagraph(steps, menu ? 30 : 35);
        }

        if (!menu) {
            AddSpace(report, 14);
        }
        // Desde la 0.50.0 solo Discord (ver BugReport): un cartel que abre el servidor y la carpeta con el registro limpio
        AddDiscordBanner(report, Lang.T("Reportar en Discord", "Report on Discord"),
            Lang.T("Abre el servidor y tu registro limpio", "Opens the server and your clean log"), () => {
                if (!BugReport.ReportOnDiscord()) {
                    SetReportStatus(Lang.T("No se pudo abrir Discord. La invitación está en el README.",
                        "Couldn't open Discord. The invite link is in the README."), false);
                }
            });
        AddButton(report, Lang.T("Abrir carpeta del registro", "Open log folder"), () => {
            if (!BugReport.OpenFolder()) {
                SetReportStatus(Lang.T("No se pudo abrir la carpeta. El README dice dónde está el ModLog.txt.",
                    "Couldn't open the folder. The README says where ModLog.txt is."), false);
            }
        }, 34);
        _reportStatus = AddText(report, string.Empty, 36);
        _reportPrivacy = AddParagraph(report, 29);
        _reportPrivacy.color = new Color(1f, 1f, 1f, 0.6f);
    }

    /// <summary>Prepara la copia limpia del registro y enseña la página.</summary>
    protected void ShowReportPage(int page) {
        // Los textos se ponen al abrirla, en el idioma de ahora (los pasos llevan su número delante y Lang.Relabel no los
        // reconoce)
        _reportIntro.text = Lang.T("Gracias por avisar. Con el registro se puede ver qué pasó; sin él casi nunca. Repórtalo en el servidor de Discord:",
            "Thanks for letting us know. With the log we can see what happened; without it we almost never can. Report it on the Discord server:");
        var steps = new[] {
            Lang.T("Pulsa «Reportar en Discord»: se abren el servidor y la carpeta con tu registro ya limpio.",
                "Press \"Report on Discord\": the server opens, and so does the folder with your log already cleaned."),
            Lang.T("En #bug-reports pulsa «Report a bug»: elige Hollow Knight, tu versión y si eras el host o el invitado, y cuenta qué pasó y cómo repetirlo.",
                "In #bug-reports press \"Report a bug\": pick Hollow Knight, your version and whether you were the host or the guest, and say what happened and how to reproduce it."),
            Lang.T("Adjunta el ModLog.txt de la carpeta que se abrió (arrástralo al formulario).",
                "Attach the ModLog.txt from the folder that opened (drag it into the form)."),
            Lang.T("¿Sin cuenta de Discord? Crearla es gratis. El servidor está en inglés.",
                "No Discord account? Creating one is free. The server is in English.")
        };
        for (var i = 0; i < _reportSteps.Length; i++) {
            _reportSteps[i].text = $"{i + 1}. {steps[i]}";
        }

        _reportPrivacy.text = Lang.T("El registro va sin tu carpeta personal, tu nombre de usuario ni el del PC, direcciones IP, ID de Steam ni códigos de partida. Nada se envía solo: tú decides qué publicas en Discord.",
            "The log goes without your user folder, your user or PC name, IP addresses, Steam IDs or room codes. Nothing is sent on its own: you decide what you post on Discord.");
        SetReportStatus(BugReport.Prepare()
            ? Lang.T("Tu registro está listo en la carpeta (ModLog.txt).", "Your log is ready in the folder (ModLog.txt).")
            : Lang.T("No se pudo preparar el registro. El README dice dónde está el ModLog.txt.",
                "Couldn't prepare the log. The README says where ModLog.txt is."), true);
        ShowPage(page);
    }

    private void SetReportStatus(string text, bool good) {
        _reportStatus.text = text;
        _reportStatus.color = good ? new Color(0.75f, 1f, 0.78f, 0.95f) : new Color(1f, 0.6f, 0.55f, 0.95f);
    }

    protected static void AddSpace(GameObject parent, float height) {
        var space = new GameObject("Space", typeof(RectTransform), typeof(LayoutElement));
        space.transform.SetParent(parent.transform, false);
        space.GetComponent<LayoutElement>().preferredHeight = height;
    }

    /// <summary>Fila horizontal centrada.</summary>
    protected static GameObject AddRow(GameObject parent, string name, float height, float spacing = 30) =>
        BuildRow(parent, name, height, spacing, TextAnchor.MiddleCenter);

    /// <summary>
    /// Fila de una página del menú: centrada, o pegada a la izquierda dentro de una lista, con el aire de las filas entre
    /// sus piezas.
    /// </summary>
    protected static GameObject AddMenuRow(GameObject parent, string name, float height = LeftButtonHeight, float spacing = LeftRowSpacing) =>
        BuildRow(parent, name, height, spacing, IsLeft(parent) ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);

    private static GameObject BuildRow(GameObject parent, string name, float height, float spacing, TextAnchor alignment) {
        var row = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        row.transform.SetParent(parent.transform, false);
        row.GetComponent<LayoutElement>().preferredHeight = height;
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.childAlignment = alignment;
        layout.spacing = spacing;
        return row;
    }

    /// <summary>Fila "etiqueta  [campo]" con un campo con el estilo del menú (letra del juego y subrayado).</summary>
    protected InputField AddInput(GameObject parent, string label, string value, int maxLength,
        InputField.ContentType contentType, float labelWidth = 480, float fieldWidth = 560) {
        var row = AddRow(parent, label, 80);
        var labelText = AddText(row, label, 38, title: true);
        labelText.alignment = TextAnchor.MiddleRight;
        var labelElement = labelText.GetComponent<LayoutElement>();
        labelElement.preferredWidth = labelWidth;
        labelElement.preferredHeight = 70;

        var fieldObject = new GameObject("Field", typeof(RectTransform), typeof(Image), typeof(InputField),
            typeof(LayoutElement));
        fieldObject.transform.SetParent(row.transform, false);
        var fieldElement = fieldObject.GetComponent<LayoutElement>();
        fieldElement.preferredWidth = fieldWidth;
        fieldElement.preferredHeight = 62;
        var background = fieldObject.GetComponent<Image>();
        background.color = new Color(0f, 0f, 0f, 0.35f);

        var underline = new GameObject("Underline", typeof(RectTransform), typeof(Image));
        underline.transform.SetParent(fieldObject.transform, false);
        var underlineRect = (RectTransform) underline.transform;
        underlineRect.anchorMin = Vector2.zero;
        underlineRect.anchorMax = new Vector2(1f, 0f);
        underlineRect.sizeDelta = new Vector2(0f, 2f);
        var underlineImage = underline.GetComponent<Image>();
        underlineImage.color = new Color(1f, 1f, 1f, 0.6f);
        underlineImage.raycastTarget = false;

        Text MakeText(string name, Color color) {
            var textObject = new GameObject(name, typeof(RectTransform), typeof(Text));
            textObject.transform.SetParent(fieldObject.transform, false);
            var rect = (RectTransform) textObject.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(18f, 4f);
            rect.offsetMax = new Vector2(-18f, -4f);
            var text = textObject.GetComponent<Text>();
            text.font = BodyFont;
            text.fontSize = 40;
            text.alignment = TextAnchor.MiddleLeft;
            text.color = color;
            text.supportRichText = false;
            return text;
        }

        var input = fieldObject.GetComponent<InputField>();
        input.textComponent = MakeText("Text", Color.white);
        input.placeholder = MakeText("Placeholder", new Color(1f, 1f, 1f, 0.3f));
        ((Text) input.placeholder).text = "…";
        input.characterLimit = maxLength;
        input.contentType = contentType;
        input.caretColor = Color.white;
        input.selectionColor = new Color(1f, 1f, 1f, 0.25f);
        input.text = value ?? string.Empty;
        input.targetGraphic = background;
        var colors = input.colors;
        colors.highlightedColor = new Color(1.3f, 1.3f, 1.3f);
        colors.selectedColor = new Color(1.5f, 1.5f, 1.5f);
        input.colors = colors;
        // Cancelar (B o Esc) sobre el campo vuelve atrás, como en los botones (InputField no lo atiende)
        fieldObject.AddComponent<CancelToBack>().Back = OnBack;
        fieldObject.AddComponent<GamepadEntry>().Label = label;
        return input;
    }

    /// <summary>
    /// Aceptar con el mando sobre un campo abre el teclado en pantalla de Steam: sin él, la dirección y el código para
    /// unirse por IP solo se podían escribir con el teclado (issue #7). Sin Steam, el campo se activa como siempre.
    /// </summary>
    private sealed class GamepadEntry : MonoBehaviour, ISubmitHandler {
        public string Label;
        private bool _closeField;

        public void OnSubmit(BaseEventData eventData) {
            var handler = InputHandler.Instance;
            if (handler == null || handler.lastActiveController != InControl.BindingSourceType.DeviceBindingSource) {
                return;
            }

            // El mismo A con el que se acaba de dejar de escribir no abre el teclado
            if (GetComponent<CancelToBack>() is { Closing: true }) {
                return;
            }

            var input = GetComponent<InputField>();
            if (input == null || !Steam.SteamKeyboard.TryOpen(Label, input.characterLimit, input.text, text => Fill(input, text))) {
                return;
            }

            // El campo también se activa con este mismo aceptar: se cierra al acabar el frame para que no quede escribiendo
            _closeField = true;
        }

        private void LateUpdate() {
            if (!_closeField) {
                return;
            }

            _closeField = false;
            var input = GetComponent<InputField>();
            if (input != null && input.isFocused) {
                input.DeactivateInputField();
            }
        }

        /// <summary>Lo escrito en el teclado de Steam, con los mismos filtros que al escribir en el campo.</summary>
        private static void Fill(InputField input, string text) {
            if (input == null) {
                return;
            }

            var filtered = new System.Text.StringBuilder();
            foreach (var c in text.Trim()) {
                var accepted = input.onValidateInput != null ? input.onValidateInput(filtered.ToString(), filtered.Length, c) : c;
                if (accepted != '\0') {
                    filtered.Append(accepted);
                }

                if (input.characterLimit > 0 && filtered.Length >= input.characterLimit) {
                    break;
                }
            }

            input.text = filtered.ToString();
            input.onEndEdit?.Invoke(input.text);
        }
    }

    /// <summary>Lleva Cancelar de un campo de texto a la vuelta atrás del menú.</summary>
    private sealed class CancelToBack : MonoBehaviour, ICancelHandler {
        public Action Back;

        /// <summary>
        /// Se acaba de dejar de escribir con el mando y aún no se soltó el botón: ese mismo botón no hace nada más (ver
        /// <see cref="LateUpdate"/>).
        /// </summary>
        public bool Closing { get; private set; }

        private int _closedFrame;

        /// <summary>
        /// Con el campo escribiendo, el juego no le pasa los botones del mando: el campo se queda con el evento de cada
        /// frame y el módulo de entrada (`HollowKnightInputModule.Process`) ya no manda ni mover ni cancelar, así que con
        /// B no se dejaba de escribir y no se podía ir a otra opción (issue #7). Aquí se miran directamente B y A: dejan de
        /// escribir y el campo queda resaltado para moverse con el mando. Solo los del mando: en el teclado esas acciones
        /// pueden ser letras. El mando se lee después de que el menú procese el frame, así que el mismo botón le llegaba
        /// al frame siguiente: B como "volver" (salía de la página) y A como "aceptar" (volvía a abrir el campo). Hasta que
        /// se suelta, ese botón no hace nada más.
        /// </summary>
        private void LateUpdate() {
            var input = GetComponent<InputField>();
            var actions = InputHandler.Instance != null ? InputHandler.Instance.inputActions : null;
            if (input == null || actions == null) {
                return;
            }

            if (Closing) {
                if (input.isFocused) {
                    input.DeactivateInputField();
                }

                // Al menos unos frames: el "aceptar" que llega tarde abre el campo un frame después
                if (!actions.menuCancel.IsPressed && !actions.menuSubmit.IsPressed && Time.frameCount - _closedFrame > 3) {
                    Closing = false;
                }

                return;
            }

            if (input.isFocused && (FromGamepad(actions.menuCancel) || FromGamepad(actions.menuSubmit))) {
                input.DeactivateInputField();
                Closing = true;
                _closedFrame = Time.frameCount;
            }
        }

        private static bool FromGamepad(InControl.PlayerAction action) =>
            action != null && action.WasPressed && action.LastInputType == InControl.BindingSourceType.DeviceBindingSource;

        public void OnCancel(BaseEventData eventData) {
            if (Closing) {
                return;
            }

            var input = GetComponent<InputField>();
            if (input != null && input.isFocused) {
                input.DeactivateInputField();
                return;
            }

            Back?.Invoke();
        }
    }

    /// <summary>Opciones del mod y qué hacer al cambiarlas (con las flechas, el ratón o "aceptar").</summary>
    private static readonly Dictionary<MenuOptionHorizontal, Action<int>> OptionHandlers = new();

    private static bool _optionHooked;

    /// <summary>
    /// Fila "Opción  &lt; valor &gt;" como las de las opciones del juego (copia de "Vibración de la cámara"): se cambia
    /// con izquierda y derecha, el ratón en sus flechas o "aceptar". Si no es <paramref name="interactable"/> se ve pero
    /// no se puede elegir ni cambiar.
    /// </summary>
    protected MenuOptionHorizontal AddOption(GameObject parent, string label, string[] values, int index,
        Action<int> changed, bool interactable = true) {
        var template = OptionTemplate();
        if (template == null) {
            // Sin plantilla (no debería pasar): al menos se ve el valor
            AddText(parent, $"{label}: {values[index]}", 36);
            return null;
        }

        HookOptions();
        var wrapper = Instantiate(template.transform.parent.gameObject, parent.transform, false);
        wrapper.name = label;
        wrapper.SetActive(true);
        RemoveLocalization(wrapper);
        var element = wrapper.GetComponent<LayoutElement>() ?? wrapper.AddComponent<LayoutElement>();
        element.preferredHeight = 72;

        var option = wrapper.GetComponentInChildren<MenuOptionHorizontal>(true);
        foreach (var setting in option.GetComponents<MenuSetting>()) {
            DestroyImmediate(setting);
        }

        option.menuSetting = null;
        option.refreshListOnChange = null;
        option.localizeText = false;
        option.optionList = values;
        option.selectedOptionIndex = Mathf.Clamp(index, 0, values.Length - 1);
        option.cancelAction = CancelAction.CustomCancelAction;
        option.customCancelAction = _ => OnBack();
        var nav = option.navigation;
        nav.mode = Navigation.Mode.Automatic;
        option.navigation = nav;
        option.interactable = interactable;

        foreach (var text in option.GetComponentsInChildren<Text>(true)) {
            switch (text.name) {
                case "Label":
                    text.text = label;
                    break;
                case "Description":
                    text.text = string.Empty;
                    break;
            }
        }

        if (option.optionText != null) {
            option.optionText.text = values[option.selectedOptionIndex];
        }

        OptionHandlers[option] = changed;
        return option;
    }

    /// <summary>Pone el valor de una opción sin avisar de que cambió (al refrescar lo que dice el host).</summary>
    protected static void SetOptionValue(MenuOptionHorizontal option, int index) {
        if (option == null || index < 0 || index >= option.optionList.Length) {
            return;
        }

        option.selectedOptionIndex = index;
        if (option.optionText != null) {
            option.optionText.text = option.optionList[index];
        }
    }

    private static MenuOptionHorizontal _optionTemplate;

    private static MenuOptionHorizontal OptionTemplate() {
        if (_optionTemplate != null) {
            return _optionTemplate;
        }

        var screen = UIManager.instance != null ? UIManager.instance.gameOptionsMenuScreen : null;
        if (screen == null) {
            return null;
        }

        _optionTemplate = screen.GetComponentsInChildren<MenuOptionHorizontal>(true)
                              .FirstOrDefault(o => o.name == "CamShakePopupOption") ??
                          screen.GetComponentsInChildren<MenuOptionHorizontal>(true).FirstOrDefault();
        return _optionTemplate;
    }

    private static void HookOptions() {
        if (_optionHooked) {
            return;
        }

        _optionHooked = true;
        // El juego llama aquí cada vez que la opción cambia de valor (su ajuste del juego, en las nuestras, no hay)
        On.UnityEngine.UI.MenuOptionHorizontal.UpdateSetting += (orig, self) => {
            if (OptionHandlers.TryGetValue(self, out var handler)) {
                handler?.Invoke(self.selectedOptionIndex);
                return;
            }

            orig(self);
        };
    }

    // =====================================================================================================
    // Utilidades
    // =====================================================================================================

    /// <summary>Convierte un botón copiado del juego en uno propio: texto fijo y acción al pulsarlo.</summary>
    protected static void MakeCustom(MenuButton button, string text, Action action) {
        RemoveLocalization(button.gameObject);
        foreach (var trigger in button.GetComponents<EventTrigger>()) {
            DestroyImmediate(trigger);
        }

        button.buttonType = MenuButton.MenuButtonType.CustomSubmit;
        button.proceed = false;
        button.submitAction = _ => action();
        SetButtonText(button, text);
    }

    protected static void RemoveLocalization(GameObject root) {
        foreach (var localize in root.GetComponentsInChildren<AutoLocalizeTextUI>(true)) {
            DestroyImmediate(localize);
        }
    }

    private static void ConfigureVertical(VerticalLayoutGroup layout, bool menu = false) {
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        // En las del menú cada pieza mide lo suyo y queda centrada (las listas, una columna a la izquierda por dentro)
        layout.childForceExpandWidth = !menu;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.spacing = menu ? RowGap : 0f;
    }

    // =====================================================================================================
    // Diagnóstico
    // =====================================================================================================

    /// <summary>Pulsa el botón visible cuyo texto empieza así.</summary>
    public bool TestClick(string text) {
        var button = GetComponentsInChildren<MenuButton>(false).FirstOrDefault(b =>
            b.GetComponentInChildren<Text>(true)?.text.StartsWith(text, StringComparison.OrdinalIgnoreCase) == true);
        if (button == null) {
            return false;
        }

        button.OnSubmit(new BaseEventData(EventSystem.current));
        return true;
    }

    private static readonly System.Reflection.MethodInfo IncrementOption = typeof(MenuOptionHorizontal).GetMethod(
        "IncrementOption", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>
    /// Avanza la opción visible cuya etiqueta empieza así, como la flecha derecha. Devuelve su valor o null si no hay
    /// (o no se puede cambiar).
    /// </summary>
    public string TestOption(string label, int steps) {
        var option = GetComponentsInChildren<MenuOptionHorizontal>(false).FirstOrDefault(o =>
            o.transform.parent != null && o.transform.parent.name.StartsWith(label, StringComparison.OrdinalIgnoreCase));
        if (option == null) {
            return TestValueButton(label, steps);
        }

        if (!option.interactable) {
            return Lang.F("(no se puede cambiar) {0}", "(cannot be changed) {0}", option.optionList[option.selectedOptionIndex]);
        }

        for (var i = 0; i < steps; i++) {
            IncrementOption?.Invoke(option, null);
        }

        return option.optionList[option.selectedOptionIndex];
    }

    /// <summary>Etiqueta y valor de cada opción visible y de cada botón «Ajuste: valor» del menú (de cualquier página).</summary>
    public IEnumerable<string> TestDescribeOptions() {
        foreach (var option in GetComponentsInChildren<MenuOptionHorizontal>(false)) {
            yield return $"{option.transform.parent?.name}={option.optionList[option.selectedOptionIndex]}" +
                         (option.interactable ? "" : " (solo ver)");
        }

        foreach (var button in GetComponentsInChildren<MenuButton>(true)) {
            var text = PlainText(button);
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0) {
                yield return $"{text.Substring(0, colon)}={text.Substring(colon + 2)}" + (button.interactable ? "" : " (solo ver)");
            }
        }
    }

    /// <summary>
    /// Un botón «Ajuste: valor» (los de las páginas alineadas a la izquierda) cuya etiqueta empieza así, aunque esté en otra
    /// página: se enseña su página y se pulsa <paramref name="steps"/> veces. Devuelve su valor o null si no hay.
    /// </summary>
    private string TestValueButton(string label, int steps) {
        var button = GetComponentsInChildren<MenuButton>(true).FirstOrDefault(b =>
            PlainText(b).StartsWith(label, StringComparison.OrdinalIgnoreCase) && PlainText(b).Contains(": "));
        if (button == null) {
            return null;
        }

        var page = _pages.FirstOrDefault(p => p.Value != null && button.transform.IsChildOf(p.Value.transform));
        if (page.Value != null && !page.Value.activeInHierarchy) {
            ShowPage(page.Key, instant: true);
        }

        if (!button.interactable) {
            return Lang.F("(no se puede cambiar) {0}", "(cannot be changed) {0}", ValueOf(button));
        }

        for (var i = 0; i < steps; i++) {
            button.OnSubmit(new BaseEventData(EventSystem.current));
        }

        return ValueOf(button);
    }

    private static string ValueOf(MenuButton button) {
        var text = PlainText(button);
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 ? text.Substring(colon + 2) : text;
    }

    /// <summary>El texto del botón sin las marcas de color.</summary>
    private static string PlainText(MenuButton button) =>
        System.Text.RegularExpressions.Regex.Replace(button.GetComponentInChildren<Text>(true)?.text ?? string.Empty, "<[^>]+>", string.Empty);

    /// <summary>Escribe en el campo visible con esa etiqueta.</summary>
    public bool TestType(string label, string value) {
        var row = GetComponentsInChildren<HorizontalLayoutGroup>(false).FirstOrDefault(r => r.name == label);
        var input = row?.GetComponentInChildren<InputField>();
        if (input == null) {
            return false;
        }

        input.text = value;
        return true;
    }
}
