using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GlobalEnums;
using HKMultiplayer.Game;
using HKMultiplayer.Game.Features;
using HKMultiplayer.Game.World;
using HKMultiplayer.Util;
using UnityEngine;
using UnityEngine.UI;

namespace HKMultiplayer.UI;

/// <summary>
/// "Multijugador" en el menú de pausa (solo durante una partida multijugador). Páginas: Partida (código, IP oculta hasta
/// pedirla, jugadores con su ping y cerrar o salir), Compañeros (vida de cada uno, dar geo, ir con él, desatascarse y
/// recargar la sala), Tu caballero (color de la capa, skin, volumen de revivir y mensajes rápidos) y Ajustes de la partida
/// por grupos (los decide el host; los invitados los ven sin poder cambiarlos). Como en el coop de Silksong, todas van
/// alineadas a la izquierda, con tres tamaños de letra y aire entre filas y bloques, y cada ajuste es un botón con su
/// valor que al pulsarlo pasa al siguiente. El botón es una copia del de "Opciones" de la pausa.
/// </summary>
internal sealed class SessionMenu : GameStyledMenu {
    public static SessionMenu Instance { get; private set; }

    private const int MainPage = 0;
    private const int LeavePage = 1;
    private const int SettingsPage = 2;
    private const int PartnersPage = 4;
    private const int SkinPage = 5;
    private const int ReportPage = 6;

    // Subpáginas de «Ajustes de la partida»: «Volver» desde ellas va a SettingsPage
    private const int HealthGroupPage = 7;
    private const int ReviveGroupPage = 8;
    private const int ScreenGroupPage = 9;
    private const int MapGroupPage = 10;
    private const int TravelGroupPage = 11;
    private const int MatchGroupPage = 12;

    /// <summary>Un grupo de ajustes del host: su botón en «Ajustes de la partida» y su subpágina.</summary>
    internal sealed class SettingsGroup {
        public int Page;
        public string Name;
        /// <summary>Su nombre en el idioma del juego (una llamada a Lang.T, para que la herramienta de traducciones lo vea).</summary>
        public Func<string> Title;
        public HostOption[] Options;
    }

    /// <summary>
    /// Grupos en el orden en que se ven, lo de más peso primero. Como mucho 6 por grupo: con más, la página no cabe hasta
    /// «Volver».
    /// </summary>
    internal static readonly SettingsGroup[] SettingsGroups = {
        new() {
            Page = HealthGroupPage, Name = "vida", Title = () => Lang.T("Vida y dificultad", "Health and difficulty"),
            Options = new[] {
                HostSettings.BossHealthOption, HostSettings.EnemyHealthOption, HostSettings.PartnerInRoomOption,
                HostSettings.WholePartyOption, HostSettings.DamageTakenOption
            }
        },
        new() {
            Page = ReviveGroupPage, Name = "revivir", Title = () => Lang.T("Caer y revivir", "Falling and reviving"),
            Options = new[] {
                HostSettings.ReviveOption, HostSettings.ReviveSecondsOption, HostSettings.ReviveSoulOption,
                HostSettings.ReviveMasksOption, HostSettings.ReviveInvulnerableOption, HostSettings.ReviveAtBenchOption,
                HostSettings.HealPartnerOption
            }
        },
        new() {
            Page = ScreenGroupPage, Name = "pantalla", Title = () => Lang.T("Pantalla", "Screen"),
            Options = new[] {
                HostSettings.ShowNamesOption, HostSettings.ShowPartnerHealthOption, HostSettings.ShowArrowsOption,
                HostSettings.ShowNoticesOption, HostSettings.ShowBossBarOption, HostSettings.ShowEnemyBarsOption
            }
        },
        new() {
            Page = MapGroupPage, Name = "mapa", Title = () => Lang.T("Mapa", "Map"),
            Options = new[] {
                HostSettings.ShowPartnerOnMapOption, HostSettings.PartnerMapWithoutCompassOption, HostSettings.SharedMapOption
            }
        },
        new() {
            Page = TravelGroupPage, Name = "viajes", Title = () => Lang.T("Viajes", "Travel"),
            Options = new[] {
                HostSettings.PartnerTravelOption, HostSettings.StagTogetherOption, HostSettings.RespawnWithHostOption,
                HostSettings.BenchReturnOption
            }
        },
        new() {
            Page = MatchGroupPage, Name = "partida", Title = () => Lang.T("Partida", "Game"),
            Options = new[] {
                HostSettings.GeoGiftsOption, HostSettings.SkipCutscenesOption, HostSettings.AllowMatchHostOption,
                HostSettings.PauseStopsGameOption, HostSettings.SharedItemsOption, HostSettings.PvpOption,
                HostSettings.ShareWorldCopyOption
            }
        }
    };

    private static bool IsGroupPage(int page) => page >= HealthGroupPage && page <= MatchGroupPage;


    /// <summary>Filas de compañeros por página: con más, un botón pasa a los siguientes (no caben más en la pantalla).</summary>
    private const int MaxPartnerRows = 3;

    private int _partnerPage;
    private int _partnerPages = 1;
    private MenuButton _pageButton;

    /// <summary>Cantidades de geo que se pueden dar (0 = todo).</summary>
    private static readonly int[] GeoAmounts = { 10, 50, 100, 200, 500, 0 };

    private static readonly string[] GeoLabels = { "10", "50", "100", "200", "500", Lang.T("Todo", "All") };
    private const string ButtonName = "MultiplayerButton";

    private static PauseMenuButton _pauseButton;
    private static bool _hooked;
    private static readonly List<(RectTransform Rect, Vector2 Position)> OriginalLayout = new();

    private Text _header;
    private Text _code;
    private Text _address;
    private Text _players;
    private MenuButton _showCode;
    private MenuButton _showAddress;
    private MenuButton _invite;
    private MenuButton _replayBoss;
    private MenuButton _leaveRematch;
    private MenuButton _leave;
    private Text _leaveQuestion;
    private Text _leaveDetail;
    private MenuButton _leaveConfirm;
    private bool _codeVisible;
    private bool _addressVisible;
    private float _nextRefresh;

    private readonly Dictionary<HostOption, MenuButton> _settingButtons = new();

    /// <summary>La nota de arriba de «Ajustes de la partida» y de cada grupo (quién los decide).</summary>
    private readonly List<Text> _settingsNotes = new();
    private readonly Text[] _partnerTexts = new Text[MaxPartnerRows];

    /// <summary>El equipo de cada compañero (aguijón, muescas y amuletos), bajo su línea.</summary>
    /// <summary>Tamaño de la línea del equipo de cada compañero, bajo su estado.</summary>
    private const int GearSize = 28;

    private readonly StringBuilder _gear = new();
    private readonly MenuButton[] _partnerButtons = new MenuButton[MaxPartnerRows];
    private readonly MenuButton[] _goToButtons = new MenuButton[MaxPartnerRows];
    private readonly MenuButton[] _duelButtons = new MenuButton[MaxPartnerRows];
    private readonly GameObject[] _partnerRows = new GameObject[MaxPartnerRows];

    /// <summary>«Expulsar» de cada fila (solo el host) y la fila que espera la segunda pulsación para confirmar.</summary>
    private readonly UnityEngine.UI.MenuButton[] _kickButtons = new UnityEngine.UI.MenuButton[MaxPartnerRows];

    private int _kickArmed = -1;
    private float _kickArmedUntil;

    /// <summary>Tiempo para pulsar «Expulsar» por segunda vez.</summary>
    private const float KickConfirmSeconds = 5f;
    private readonly ushort[] _partnerIds = new ushort[MaxPartnerRows];
    private Text _partnersMessage;

    /// <summary>Compañeros que salen ahora en su página (ver ShowPartnersMessage).</summary>
    private int _shownPartners;
    private Text _helpTitle;
    private Text _ownGeo;
    private MenuButton _amountButton;
    private int _geoIndex = 2;

    // Página "Skin" (ajustes de este PC, no del host)
    private MenuButton _cloakColorButton;
    private MenuButton _cloakShadeButton;
    private MenuButton _skinButton;
    private MenuButton _showSkinsButton;
    private MenuButton _reviveVolumeButton;
    private MenuButton _quickMessagesButton;

    /// <summary>Qué avisos de conexión se ven en este PC (<see cref="ConnectionHud.Shown"/>).</summary>
    private MenuButton _connectionButton;
    private Text _skinStatus;
    /// <summary>Skins para el botón: la primera vacía (el caballero normal) y luego las de la carpeta.</summary>
    private string[] _skinChoices = { string.Empty };

    /// <summary>
    /// Crea el botón de la pausa y la pantalla si faltan, y muestra el botón solo durante una partida multijugador.
    /// Barato: llamar cada frame.
    /// </summary>
    public static void UpdateInstalled(bool inSession) {
        var ui = UIManager.instance;
        if (ui == null || ui.pauseMenuScreen == null || ui.extrasMenuScreen == null) {
            return;
        }

        if (_pauseButton == null) {
            try {
                Build(ui);
            } catch (Exception e) {
                Log.Error($"No se pudo añadir Multijugador al menú de pausa: {e}");
                return;
            }
        }

        if (_pauseButton.gameObject.activeSelf != inSession) {
            SetButtonVisible(inSession);
        }
    }

    private static void Build(UIManager ui) {
        if (!_hooked) {
            _hooked = true;
            On.UnityEngine.UI.PauseMenuButton.OnSubmit += (orig, self, eventData) => {
                if (self.name != ButtonName) {
                    orig(self, eventData);
                    return;
                }

                if (self.flashEffect != null) {
                    self.flashEffect.ResetTrigger("Flash");
                    self.flashEffect.SetTrigger("Flash");
                }

                self.ForceDeselect();
                Instance?.OpenFromPause();
            };
        }

        var pause = ui.pauseMenuScreen;
        var options = pause.GetComponentsInChildren<PauseMenuButton>(true).First(b => b.name == "OptionsButton");
        var buttonObject = Instantiate(options.gameObject, options.transform.parent);
        buttonObject.name = ButtonName;
        buttonObject.transform.SetSiblingIndex(options.transform.GetSiblingIndex() + 1);
        RemoveLocalization(buttonObject);
        buttonObject.GetComponentInChildren<Text>(true).text = Lang.T("Multijugador", "Multiplayer");
        _pauseButton = buttonObject.GetComponent<PauseMenuButton>();

        // Posiciones originales de los botones y adornos de la pausa (se separan para hacer sitio)
        OriginalLayout.Clear();
        foreach (Transform child in options.transform.parent) {
            if (child != buttonObject.transform) {
                OriginalLayout.Add(((RectTransform) child, ((RectTransform) child).anchoredPosition));
            }
        }

        foreach (var fleur in new[] { "TopFleur", "BottomFleur" }) {
            var rect = pause.transform.Find(fleur) as RectTransform;
            if (rect != null) {
                OriginalLayout.Add((rect, rect.anchoredPosition));
            }
        }

        buttonObject.SetActive(false);
        Instance = CreateScreen<SessionMenu>(ui, "MultiplayerSessionScreen", Lang.T("Multijugador", "Multiplayer"));
        Instance.BuildPages();
        Log.Info("Multijugador añadido al menú de pausa");
    }

    /// <summary>Muestra u oculta el botón y separa los demás para que quepa (paso de 110 como el juego).</summary>
    private static void SetButtonVisible(bool visible) {
        foreach (var (rect, position) in OriginalLayout) {
            rect.anchoredPosition = position;
        }

        _pauseButton.gameObject.SetActive(visible);
        if (visible) {
            foreach (var (rect, position) in OriginalLayout) {
                switch (rect.name) {
                    case "ContinueButton":
                    case "OptionsButton":
                    case "TopFleur":
                        rect.anchoredPosition = position + new Vector2(0f, 55f);
                        break;
                    case "ExitButton":
                    case "BottomFleur":
                        rect.anchoredPosition = position - new Vector2(0f, 55f);
                        break;
                }
            }

            var options = OriginalLayout.First(e => e.Rect.name == "OptionsButton");
            ((RectTransform) _pauseButton.transform).anchoredPosition = options.Position - new Vector2(0f, 55f);
        }

        var list = UIManager.instance.pauseMenuScreen.GetComponent<MenuButtonList>();
        if (list != null) {
            if (visible) {
                list.AddSelectable(_pauseButton, 2);
            } else {
                // Se rehace la lista sin el botón
                var selectables = UIManager.instance.pauseMenuScreen.GetComponentsInChildren<PauseMenuButton>(false)
                    .Where(b => b != _pauseButton).Cast<Selectable>().ToList();
                list.ClearSelectables();
                foreach (var selectable in selectables) {
                    list.AddSelectable(selectable);
                }
            }

            list.RecalculateNavigation();
        }
    }

    private void BuildPages() {
        var main = NewPage(MainPage, menu: true);
        _header = AddText(main, string.Empty, HeadingSize, title: true);
        // El código y la IP, cada uno en su línea y a todo el ancho, y debajo sus botones en una fila. Con el texto y los
        // botones en la misma fila, el texto tenía un ancho fijo y al mostrar el código o la IP no cabía y no se veía
        _code = AddText(main, string.Empty, InfoSize);
        _address = AddText(main, string.Empty, InfoSize);
        var codeRow = AddMenuRow(main, "Code");
        _showCode = AddButton(codeRow, Lang.T("Mostrar código", "Show code"), ToggleCode);
        AddButton(codeRow, Lang.T("Copiar código", "Copy code"), CopyCode);
        _showAddress = AddButton(codeRow, Lang.T("Mostrar mi IP", "Show my IP"), ToggleAddress);
        // Con Steam: invitar a amigos a la sala de la partida (los invitados también pueden)
        _invite = AddButton(main, Lang.T("Invitar amigos de Steam", "Invite Steam friends"),
            () => Steam.SteamLink.Platform?.OpenInviteDialog());
        // Solo en la sala original de un jefe ya derrotado (ver BossReplay): lo puede pulsar cualquiera
        _replayBoss = AddButton(main, Lang.T("Repetir jefe", "Replay boss"), ReplayBoss);
        // Solo dentro de una revancha: sale solo quien lo pulsa, los demás siguen peleando
        _leaveRematch = AddButton(main, Lang.T("Salir de la revancha", "Leave the rematch"), LeaveRematch);
        AddSection(main);
        AddText(main, Lang.T("Jugadores", "Players"), HeadingSize, title: true);
        // La lista de jugadores, a la izquierda dentro de su columna: centradas, unas líneas más largas que otras no se
        // veían alineadas
        _players = AddParagraph(AddList(main, "Players"), InfoSize, natural: true);
        AddSection(main);
        // Tres botones en una fila; cada uno mide su texto y el aire entre ellos es el de las filas
        var pages = AddMenuRow(main, "Pages");
        AddButton(pages, Lang.T("Compañeros", "Partners"), () => ShowPage(PartnersPage));
        AddButton(pages, Lang.T("Tu caballero", "Your knight"), () => ShowPage(SkinPage));
        AddButton(pages, Lang.T("Ajustes de la partida", "Game settings"), () => ShowPage(SettingsPage));
        // Los pasos para reportar en Discord con el registro ya preparado (ver BugReport)
        AddButton(main, Lang.T("Reportar un problema", "Report a problem"), () => ShowReportPage(ReportPage));
        _leave = AddButton(main, Lang.T("Cerrar partida", "Close game"), () => ShowPage(LeavePage));

        BuildReportPage(ReportPage, menu: true);

        var leave = NewPage(LeavePage, menu: true);
        _leaveQuestion = AddText(leave, string.Empty, HeadingSize, title: true);
        _leaveDetail = AddParagraph(leave, InfoSize);
        AddSection(leave);
        AddButton(leave, Lang.T("Cancelar", "Cancel"), () => ShowPage(MainPage));
        _leaveConfirm = AddButton(leave, Lang.T("Cerrar partida", "Close game"), Leave);

        BuildSettingsPages();
        BuildPartnersPage();
        BuildSkinPage();
        ShowPage(MainPage, instant: true);
    }

    /// <summary>
    /// Lo de este PC (se guarda en sus ajustes), como «Tu Hornet» de Silksong: un ajuste por línea con su valor, y al
    /// pulsarlo pasa al siguiente. Arriba lo que ven los demás (color de la capa, tono y skin); aparte, el sonido de
    /// revivir y los mensajes rápidos. Antes eran filas con flechas y una página aparte para la capa, todo apretado.
    /// </summary>
    private void BuildSkinPage() {
        var page = NewPage(SkinPage, menu: true);
        // Lo que ven los demás: color de la capa, su tono y la skin (una lista: a la izquierda dentro de su columna)
        var look = AddList(page, "Look");
        _cloakColorButton = AddButton(look, string.Empty, () => ChangeCloak(c => c.Name = NextColor(c.Name)));
        _cloakShadeButton = AddButton(look, string.Empty, () => ChangeCloak(c => c.Shade =
            c.Shade >= CloakColors.MaxShade ? CloakColors.MinShade : c.Shade + 1));
        _skinButton = AddButton(look, string.Empty, () => {
            var index = Array.IndexOf(_skinChoices, Skins.LocalSkinName);
            var next = (Math.Max(index, 0) + 1) % _skinChoices.Length;
            Skins.SelectLocalSkin(next == 0 ? string.Empty : _skinChoices[next]);
            Refresh();
        });
        _showSkinsButton = AddButton(look, string.Empty, () => {
            Skins.SetShowOthers(!Skins.ShowOthers);
            Refresh();
        });
        AddButton(look, Lang.T("Abrir la carpeta de skins", "Open skins folder"), Skins.OpenFolder);
        _skinStatus = AddParagraph(look, InfoSize, natural: true);
        _skinStatus.color = new Color(1f, 1f, 1f, 0.7f);
        // Sonido y mensajes, aparte
        AddSection(page);
        var sound = AddList(page, "Sound");
        _reviveVolumeButton = AddButton(sound, string.Empty, () => {
            var count = ReviveAudio.VolumeLabels().Length;
            ReviveAudio.SetVolume((ReviveAudio.VolumeIndex() + 1) % count);
            Refresh();
        });
        _quickMessagesButton = AddButton(sound, string.Empty, () => {
            QuickChat.SetEnabled(!QuickChat.Enabled);
            Refresh();
        });
        _connectionButton = AddButton(sound, string.Empty, () => {
            ConnectionHud.NextShown();
            Refresh();
        });
    }

    private static Settings.KnightColor LocalCloak() => HKMultiplayerMod.Settings.CloakColor ?? new Settings.KnightColor();

    /// <summary>El color siguiente de la lista; después del último, «Original» (la capa del juego).</summary>
    private static string NextColor(string current) {
        var next = CloakColors.IndexOf(current) + 1;
        return next >= CloakColors.All.Length ? string.Empty : CloakColors.All[next].Id;
    }

    private void ChangeCloak(Action<Settings.KnightColor> change) {
        var current = LocalCloak();
        var color = new Settings.KnightColor { Name = current.Name, Shade = current.Shade };
        change(color);
        KnightColors.SetLocal(color);
        RefreshCloak();
    }

    /// <summary>
    /// El color y el tono elegidos, escritos en el color que sale (vista previa). Con la capa original el tono no se puede
    /// cambiar.
    /// </summary>
    private void RefreshCloak() {
        if (_cloakColorButton == null || _cloakShadeButton == null) {
            return;
        }

        var color = LocalCloak();
        var index = CloakColors.IndexOf(color.Name);
        var shade = Mathf.Clamp(color.Shade, CloakColors.MinShade, CloakColors.MaxShade);
        var shadeName = ShadeNames()[shade - CloakColors.MinShade];
        if (index < 0) {
            SetButtonText(_cloakColorButton, Lang.F("Color de la capa: {0}", "Cloak color: {0}", Lang.T("Original", "Original")));
            SetButtonText(_cloakShadeButton, Lang.F("Tono: {0}", "Shade: {0}", shadeName));
            SetButtonEnabled(_cloakShadeButton, false);
            return;
        }

        var shown = CloakColors.Shaded(CloakColors.All[index].Base, shade);
        SetButtonText(_cloakColorButton, Lang.F("Color de la capa: {0}", "Cloak color: {0}", Colored(ColorNames()[index], shown)));
        SetButtonText(_cloakShadeButton, Lang.F("Tono: {0}", "Shade: {0}", Colored(shadeName, shown)));
        SetButtonEnabled(_cloakShadeButton, true);
    }

    /// <summary>Nombres de los colores de <see cref="CloakColors.All"/>, en su mismo orden.</summary>
    private static string[] ColorNames() =>
        Lang.Labels(new[] { "Rojo", "Naranja", "Amarillo", "Lima", "Verde", "Turquesa", "Cian", "Azul", "Morado", "Magenta", "Rosa", "Marrón", "Blanco", "Gris", "Negro" },
            new[] { "Red", "Orange", "Yellow", "Lime", "Green", "Teal", "Cyan", "Blue", "Purple", "Magenta", "Pink", "Brown", "White", "Gray", "Black" });

    /// <summary>Los tonos, de <see cref="CloakColors.MinShade"/> a <see cref="CloakColors.MaxShade"/>.</summary>
    private static string[] ShadeNames() =>
        Lang.Labels(new[] { "Muy oscuro", "Oscuro", "Normal", "Claro", "Muy claro" },
            new[] { "Very dark", "Dark", "Normal", "Light", "Very light" });

    /// <summary>
    /// Texto en un color. Los muy oscuros se aclaran un poco: sobre el fondo del menú no se leían.
    /// </summary>
    private static string Colored(string text, Color32 color) {
        Color c = color;
        if (c.grayscale < 0.3f) {
            c = Color.Lerp(c, Color.white, 0.3f - c.grayscale);
        }

        Color32 shown = c;
        return $"<color=#{shown.r:X2}{shown.g:X2}{shown.b:X2}>{text}</color>";
    }

    /// <summary>Lista de skins (puede cambiar con el juego abierto), el valor de cada botón y qué lleva cada uno.</summary>
    private void RefreshSkins(Session.GameSession session) {
        if (_skinButton == null) {
            return;
        }

        var available = Skins.Available;
        var choices = new string[available.Count + 1];
        choices[0] = string.Empty;
        for (var i = 0; i < available.Count; i++) {
            choices[i + 1] = available[i];
        }

        _skinChoices = choices;
        var skin = Skins.LocalSkinName;
        SetButtonText(_skinButton, Lang.F("Tu skin: {0}", "Your skin: {0}", skin.Length > 0 ? skin : Lang.T("Normal", "Default")));
        SetButtonText(_showSkinsButton, Skins.ShowOthers ? Lang.T("Skins de los demás: Sí", "Others' skins: Yes")
            : Lang.T("Skins de los demás: No", "Others' skins: No"));
        SetButtonText(_reviveVolumeButton, Lang.F("Volumen de revivir: {0}", "Revive volume: {0}",
            ReviveAudio.VolumeLabels()[ReviveAudio.VolumeIndex()]));
        SetButtonText(_connectionButton, ConnectionHud.ShownLabel());
        SetButtonText(_quickMessagesButton, QuickChat.Enabled ? Lang.T("Mensajes rápidos: Sí", "Quick messages: Yes")
            : Lang.T("Mensajes rápidos: No", "Quick messages: No"));
        _skinStatus.text = Skins.Current?.DescribeForPanel(session) ?? string.Empty;
        RefreshCloak();
    }

    /// <summary>Ajustes de la partida en dos páginas (dificultad y revivir; pantalla y permisos).</summary>
    /// <summary>
    /// «Ajustes de la partida»: un botón por grupo y, en la subpágina de cada uno, un botón por ajuste con su valor (al
    /// pulsarlo pasa al siguiente). Antes eran 27 filas con flechas en dos páginas, apretadas.
    /// </summary>
    private void BuildSettingsPages() {
        // Un ajuste que no esté en ningún grupo (por si se añade uno a HostSettings.Options) va al grupo «Partida»
        var grouped = SettingsGroups.SelectMany(g => g.Options).ToHashSet();
        var extra = HostSettings.Options.Where(o => !grouped.Contains(o)).ToArray();
        if (extra.Length > 0) {
            Log.Warn($"Ajustes de la partida sin grupo en el menú: {string.Join(", ", extra.Select(o => o.Key))}");
        }

        var page = NewPage(SettingsPage, menu: true);
        _settingsNotes.Add(AddParagraph(page, InfoSize));
        AddSection(page);
        var groups = AddList(page, "Groups");
        foreach (var group in SettingsGroups) {
            var target = group.Page;
            AddButton(groups, group.Title(), () => ShowPage(target));

            var groupPage = NewPage(group.Page, menu: true);
            _settingsNotes.Add(AddParagraph(groupPage, InfoSize));
            AddSection(groupPage);
            var options = group.Page == MatchGroupPage ? group.Options.Concat(extra) : group.Options;
            var list = AddList(groupPage, "Options");
            foreach (var option in options) {
                var chosen = option;
                _settingButtons[option] = AddButton(list, string.Empty, () => {
                    HostSettings.Current.Set(chosen, (HostSettings.Current.IndexOf(chosen) + 1) % chosen.Values.Length);
                    Refresh();
                });
            }
        }
    }

    /// <summary>Compañeros: su vida y alma, dar geo, ir con él, desatascarse y recargar la sala.</summary>
    private void BuildPartnersPage() {
        var page = NewPage(PartnersPage, menu: true);
        // Tu geo y cuánto se da, en una fila (la cantidad pasa a la siguiente al pulsarla)
        var top = AddMenuRow(page, "Geo");
        _ownGeo = AddText(top, string.Empty, InfoSize);
        _amountButton = AddButton(top, string.Empty, () => {
            _geoIndex = (_geoIndex + 1) % GeoAmounts.Length;
            Refresh();
        });
        // Con más de tres compañeros: pasa a los siguientes tres (y vuelve al primero tras el último)
        _pageButton = AddButton(top, string.Empty, () => {
            _partnerPage = (_partnerPage + 1) % Math.Max(1, _partnerPages);
            _kickArmed = -1;
            Refresh();
        });
        _pageButton.gameObject.SetActive(false);
        AddSection(page);
        var partners = AddList(page, "Partners");
        for (var i = 0; i < MaxPartnerRows; i++) {
            var row = i;
            // Su estado y, debajo y más pequeño, su equipo, en un solo texto: con dos piezas y su aire, con tres compañeros
            // la página no cabía y el diseño aplastaba los textos hasta hacerlos desaparecer
            _partnerTexts[i] = AddParagraph(partners, InfoSize, natural: true);
            _partnerRows[i] = AddMenuRow(partners, $"Compañero {i + 1}");
            _partnerButtons[i] = AddButton(_partnerRows[i], Lang.T("Dar geo", "Give geo"), () => GiveGeo(row));
            _goToButtons[i] = AddButton(_partnerRows[i], Lang.T("Ir con", "Go to"), () => GoTo(row));
            _duelButtons[i] = AddButton(_partnerRows[i], Lang.T("Duelo", "Duel"), () => Duel(row));
            _kickButtons[i] = AddButton(_partnerRows[i], Lang.T("Expulsar", "Kick"), () => Kick(row));
        }

        // Solo invitados: igualar su personaje al del host (sentados en un banco) y deshacerlo
        var level = AddMenuRow(partners, "Nivel");
        _matchButton = AddButton(level, Lang.T("Ponerme al nivel del host", "Match the host's level"), MatchLevel);
        _undoMatchButton = AddButton(level, Lang.T("Deshacer", "Undo"), UndoMatch);
        _levelRow = level;
        AddSection(page);
        _helpTitle = AddText(page, Lang.T("Ayuda", "Help"), HeadingSize, title: true);
        var help = AddMenuRow(page, "Ayuda");
        AddButton(help, Lang.T("Desatascar", "Unstuck"), () => Resume(MultiplayerRunner.Instance.Actions.RequestUnstuck()));
        AddButton(help, Lang.T("Recargar sala", "Reload room"), () => Resume(MultiplayerRunner.Instance.Actions.RequestReload()));
        // Solo sale si el host lo permite
        _benchButton = AddButton(help, Lang.T("Volver al último banco", "Return to last bench"),
            () => Resume(MultiplayerRunner.Instance.BenchReturn.Request()));
        _partnersMessage = AddText(page, string.Empty, InfoSize);
    }

    private void GiveGeo(int row) {
        var pd = PlayerData.instance;
        var amount = GeoAmounts[_geoIndex];
        if (amount == 0 && pd != null) {
            amount = pd.geo;
        }

        var error = MultiplayerRunner.Instance.Actions.TryGiftGeo(_partnerIds[row], amount);
        var name = PartyState.Current?.Get(_partnerIds[row])?.Name ?? "?";
        ShowPartnersMessage(error ?? Lang.F("Le diste {0} geo a {1}", "You gave {0} geo to {1}", amount, name));
        Refresh();
    }

    private GameObject _levelRow;
    private string _lastMatchStatus = string.Empty;
    private UnityEngine.UI.MenuButton _matchButton;
    private UnityEngine.UI.MenuButton _undoMatchButton;
    private UnityEngine.UI.MenuButton _benchButton;

    /// <summary>Pide el nivel del host o, con el resumen a la vista, lo aplica.</summary>
    private void MatchLevel() {
        var match = MultiplayerRunner.Instance.MatchHost;
        if (match.WaitingConfirm) {
            match.Confirm();
        } else {
            match.Request();
        }

        Refresh();
    }

    private void UndoMatch() {
        MultiplayerRunner.Instance.MatchHost.Undo();
        Refresh();
    }

    /// <summary>El host expulsa a ese compañero: la primera pulsación pide confirmar y la segunda lo expulsa.</summary>
    private void Kick(int row) {
        var session = MultiplayerRunner.Instance?.Session;
        var id = _partnerIds[row];
        var name = PartyState.Current?.Get(id)?.Name ?? "?";
        if (session == null || !session.IsHost) {
            return;
        }

        if (_kickArmed != row || Time.unscaledTime > _kickArmedUntil) {
            _kickArmed = row;
            _kickArmedUntil = Time.unscaledTime + KickConfirmSeconds;
            ShowPartnersMessage(Lang.F("Pulsa «Expulsar» otra vez para expulsar a {0}", "Press «Kick» again to kick {0}", name));
            return;
        }

        _kickArmed = -1;
        ShowPartnersMessage(session.Kick(id)
            ? Lang.F("Expulsaste a {0}: no podrá volver a esta partida", "You kicked {0}: they can't rejoin this game", name)
            : Lang.F("No se pudo expulsar a {0}", "Couldn't kick {0}", name));
        Refresh();
    }

    /// <summary>Ir junto a ese compañero al quitar la pausa (si el host lo permite).</summary>
    private void GoTo(int row) => Resume(MultiplayerRunner.Instance.Travel.Request(_partnerIds[row]));

    /// <summary>Repetir el jefe de esta sala con la versión del Salón de los Dioses (y se vuelve al juego).</summary>
    private void ReplayBoss() {
        var error = MultiplayerRunner.Instance.BossReplay.Press();
        if (error != null) {
            Notice.Show(error, 4f);
            return;
        }

        Resume(null);
    }

    /// <summary>Salir de la revancha: solo este jugador vuelve a la sala original (y se vuelve al juego).</summary>
    private void LeaveRematch() {
        var error = MultiplayerRunner.Instance.BossReplay.Leave();
        if (error != null) {
            Notice.Show(error, 4f);
            return;
        }

        Resume(null);
    }

    /// <summary>Duelo con ese compañero: retarlo, aceptar su reto o terminarlo (y se vuelve al juego).</summary>
    private void Duel(int row) => Resume(MultiplayerRunner.Instance.Duel.Press(_partnerIds[row]));

    /// <summary>Si la acción se aceptó, vuelve al juego (se hace al quitar la pausa); si no, dice por qué.</summary>
    private void Resume(string error) {
        if (error != null) {
            ShowPartnersMessage(error);
            return;
        }

        UIManager.instance.StartCoroutine(ResumeRoutine());
    }

    private IEnumerator ResumeRoutine() {
        Busy = true;
        var ui = UIManager.instance;
        yield return ui.StartCoroutine(ui.HideMenu(Screen));
        ui.UIGoToPauseMenu();
        Busy = false;
        // Quitar la pausa como con Esc (la acción se hace al volver a jugar). Mientras el menú de pausa termina de
        // aparecer, el juego ignora quitar la pausa (ignoreUnpause): con una espera fija de 0,3 s a veces no había
        // terminado y la partida se quedaba en pausa sin hacer la acción
        yield return new WaitForSecondsRealtime(0.3f);
        var until = Time.unscaledTime + 3f;
        while (Time.unscaledTime < until && IgnoreUnpauseField?.GetValue(ui) is true) {
            yield return null;
        }

        if (GameManager.instance != null && GameManager.instance.isPaused) {
            ui.TogglePauseGame();
        }
    }

    /// <summary>Si el juego ignora ahora quitar la pausa (privado en UIManager).</summary>
    private static readonly System.Reflection.FieldInfo IgnoreUnpauseField = typeof(UIManager).GetField("ignoreUnpause",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    // =====================================================================================================
    // Navegación
    // =====================================================================================================

    private void OpenFromPause() {
        if (Busy || MultiplayerRunner.Instance.Session == null) {
            return;
        }

        _codeVisible = false;
        _addressVisible = false;
        // El motivo de la última vez ("hay una pelea en esta sala") ya no vale al volver a abrir
        _partnersMessage.text = string.Empty;
        Refresh();
        ShowPage(MainPage, instant: true);
        UIManager.instance.StartCoroutine(OpenRoutine());
    }

    private IEnumerator OpenRoutine() {
        Busy = true;
        var ui = UIManager.instance;
        yield return ui.StartCoroutine(ui.HideMenu(ui.pauseMenuScreen));
        ui.currentDynamicMenu = Screen;
        SetMenuState?.Invoke(ui, new object[] { MainMenuState.DYNAMIC_MENU });
        yield return ui.StartCoroutine(ui.ShowMenu(Screen));
        Busy = false;
        SelectFirst();
    }

    protected override void OnBack() {
        if (Busy) {
            return;
        }

        if (IsGroupPage(CurrentPage)) {
            ShowPage(SettingsPage);
            return;
        }

        if (CurrentPage != MainPage) {
            ShowPage(MainPage);
            return;
        }

        UIManager.instance.StartCoroutine(BackToPauseRoutine());
    }

    private IEnumerator BackToPauseRoutine() {
        Busy = true;
        var ui = UIManager.instance;
        yield return ui.StartCoroutine(ui.HideMenu(Screen));
        ui.UIGoToPauseMenu();
        Busy = false;
    }

    protected override void OnPageShowing(int page) => Refresh();

    // =====================================================================================================
    // Contenido
    // =====================================================================================================

    private void Update() {
        FollowLanguage();
        if (Time.unscaledTime >= _nextRefresh) {
            _nextRefresh = Time.unscaledTime + 0.5f;
            Refresh();
        }
    }

    private void Refresh() {
        var session = MultiplayerRunner.Instance?.Session;
        if (session == null) {
            return;
        }

        var world = CoopSaves.ActiveWorld;
        _header.text = session.IsHost
            ? world != null ? Lang.F("Mundo «{0}»", "World \"{0}\"", world.Name) : Lang.T("Partida abierta", "Game open")
            : session.IsActive ? Lang.T("Conectado a la partida", "Connected to the game") : Lang.T("Conectando...", "Connecting...");
        _code.text = _codeVisible
            ? Lang.F("Código de la partida: {0}", "Game code: {0}", MultiplayerRunner.FormatCode(session.RoomCode))
            : Lang.T("Código de la partida: ******", "Game code: ******");
        SetButtonText(_showCode, _codeVisible ? Lang.T("Ocultar código", "Hide code") : Lang.T("Mostrar código", "Show code"));
        var byIp = session.IsHost && session.Port is > 0;
        _address.text = !session.IsHost
            ? string.Empty
            : !byIp
                ? Lang.T("Partida solo por Steam (no se pudo abrir el puerto)", "Steam-only game (the port couldn't be opened)")
                : _addressVisible
                    ? Lang.F("Tu IP: {0}   ·   puerto {1}", "Your IP: {0}   ·   port {1}", MultiplayerRunner.LocalAddresses(), session.Port)
                    : Lang.T("Tu IP está oculta", "Your IP is hidden");
        _showAddress.gameObject.SetActive(byIp);
        _invite.gameObject.SetActive(Steam.SteamLink.Platform is { Lobby: not 0 });
        var replayAvailable = MultiplayerRunner.Instance.BossReplay.IsAvailable();
        _replayBoss.gameObject.SetActive(replayAvailable);
        if (replayAvailable) {
            SetButtonText(_replayBoss, MultiplayerRunner.Instance.BossReplay.ReplayLabel());
        }

        _leaveRematch.gameObject.SetActive(MultiplayerRunner.Instance.BossReplay.CanLeave());
        SetButtonText(_showAddress, _addressVisible ? Lang.T("Ocultar mi IP", "Hide my IP") : Lang.T("Mostrar mi IP", "Show my IP"));

        // De dos en dos por línea (con cuatro jugadores, uno por línea, la página no cabía hasta «Volver») y, desde siete,
        // de tres en tres para que nunca pasen de tres líneas
        var text = new StringBuilder();
        var shown = 0;
        var perLine = session.Players.Count() + TestExtraPlayers > 6 ? 3 : 2;
        foreach (var player in session.Players.OrderBy(p => p.Id)) {
            AppendPlayerSeparator(text, shown++, perLine);
            text.Append(player.Name);
            if (player.IsLocal) {
                text.Append(Lang.T(" (tú)", " (you)"));
            }

            text.Append(player.Id == Session.GameSession.HostPlayerId ? "  ·  host" : $"  ·  {player.Ping} ms");
        }

        for (var i = 1; i <= TestExtraPlayers; i++) {
            AppendPlayerSeparator(text, shown++, perLine);
            text.Append($"Prueba{i}  ·  {20 * i} ms");
        }

        _players.text = text.ToString();

        var leaveText = session.IsHost ? Lang.T("Cerrar partida", "Close game") : Lang.T("Salir de la partida", "Leave game");
        SetButtonText(_leave, leaveText);
        SetButtonText(_leaveConfirm, leaveText);
        _leaveQuestion.text = session.IsHost ? Lang.T("¿Cerrar la partida?", "Close the game?") : Lang.T("¿Salir de la partida?", "Leave the game?");
        _leaveDetail.text = session.IsHost
            ? Lang.T("Los demás jugadores se desconectarán. Tú sigues jugando en tu mundo.", "The other players will be disconnected. You keep playing in your world.")
            : Lang.T("Tu personaje se guarda en el mundo del host y vuelves al menú principal.", "Your character is saved in the host's world and you go back to the main menu.");
        RefreshSettings(session.IsHost);
        RefreshPartners(session);
        RefreshSkins(session);
    }

    /// <summary>Los valores que rigen (en un invitado, los que dice el host) y si se pueden cambiar.</summary>
    private void RefreshSettings(bool editable) {
        var settings = HostSettings.Current;
        foreach (var pair in _settingButtons) {
            SetButtonText(pair.Value, $"{pair.Key.Label}: {pair.Key.Labels[settings.IndexOf(pair.Key)]}");
            SetButtonEnabled(pair.Value, editable);
        }

        var note = editable
            ? Lang.T("Se aplican a todos al momento y se guardan en este mundo", "They apply to everyone right away and are saved in this world")
            : Lang.T("Los decide el host: aquí solo se ven", "The host decides them: here you can only see them");
        foreach (var text in _settingsNotes) {
            text.text = note;
        }
    }

    /// <summary>
    /// El equipo del compañero, bajo su línea: la mejora de su aguijón, las muescas usadas y sus amuletos con el
    /// nombre que les da el juego en el idioma de este PC.
    /// </summary>
    private static void AppendGear(StringBuilder text, Vitals.Entry entry) {
        text.Append(entry.NailLevel > 0 ? Lang.F("Aguijón +{0}", "Nail +{0}", entry.NailLevel) : Lang.T("Aguijón", "Nail"));
        text.Append(Lang.F("  ·  {0} muescas  ·  ", "  ·  {0} notches  ·  ", entry.CharmSlots));
        if (entry.CharmCount == 0) {
            text.Append(Lang.T("sin amuletos", "no charms"));
            return;
        }

        for (var i = 0; i < entry.CharmCount; i++) {
            if (i > 0) {
                text.Append(", ");
            }

            var key = $"CHARM_NAME_{entry.Charms[i]}";
            text.Append(TeamCherry.Localization.Language.Has(key, "UI") ? TeamCherry.Localization.Language.Get(key, "UI")
                : $"#{entry.Charms[i]}");
        }
    }

    private void RefreshLevelRow(Session.GameSession session) {
        var match = MultiplayerRunner.Instance.MatchHost;
        // Sin el permiso del host y sin nada que deshacer, la fila no tiene nada que ofrecer
        var show = !session.IsHost && (HostSettings.Current.AllowMatchHost || match.CanUndo);
        _levelRow.SetActive(show);
        if (!show) {
            return;
        }

        _matchButton.gameObject.SetActive(HostSettings.Current.AllowMatchHost);
        SetButtonText(_matchButton, match.WaitingConfirm ? Lang.T("Confirmar", "Confirm")
            : Lang.T("Ponerme al nivel del host", "Match the host's level"));
        _undoMatchButton.gameObject.SetActive(match.CanUndo);
        // Solo cuando cambia: si no, tapaba los demás mensajes del panel (dar geo, expulsar)
        if (match.Status != _lastMatchStatus) {
            _lastMatchStatus = match.Status;
            ShowPartnersMessage(match.Status);
        }
    }

    /// <summary>
    /// Mensaje de la página de compañeros (dar geo, expulsar, ponerse al nivel). Con tres compañeros no cabe en la página
    /// (el diseño aplastaba las filas y no se veía): sale como aviso en pantalla, que también se ve con el menú abierto.
    /// </summary>
    private void ShowPartnersMessage(string message) {
        if (_shownPartners >= MaxPartnerRows && !string.IsNullOrEmpty(message)) {
            _partnersMessage.text = string.Empty;
            Notice.Show(message, 5f);
            return;
        }

        _partnersMessage.text = message ?? string.Empty;
    }

    /// <summary>
    /// Jugadores de más que se dibujan solo en este menú, para ver cómo queda la página con la partida llena. No existen
    /// en la partida.
    /// </summary>
    public static int TestExtraPlayers { get; set; }

    private static void AppendPlayerSeparator(StringBuilder text, int index, int perLine) {
        if (index > 0) {
            text.Append(index % perLine == 0 ? "\n" : "        ");
        }
    }

    private void RefreshPartners(Session.GameSession session) {
        RefreshLevelRow(session);
        var pd = PlayerData.instance;
        _ownGeo.text = pd != null ? Lang.F("Tu geo: {0}", "Your geo: {0}", pd.geo) : string.Empty;
        SetButtonText(_amountButton, Lang.F("Geo a dar: {0}", "Geo to give: {0}", GeoLabels[_geoIndex]));
        var party = PartyState.Current;
        var vitals = MultiplayerRunner.Instance.Vitals;
        // Los compañeros van de tres en tres: se cuentan todos, se limita la página y se muestran los de la suya
        var total = TestExtraPlayers;
        if (party != null) {
            foreach (var member in party.Members) {
                if (member.Id != session.LocalId) {
                    total++;
                }
            }
        }

        var pages = Math.Max(1, (total + MaxPartnerRows - 1) / MaxPartnerRows);
        _partnerPages = pages;
        if (_partnerPage >= pages) {
            _partnerPage = pages - 1;
        }

        var first = _partnerPage * MaxPartnerRows;
        _pageButton.gameObject.SetActive(pages > 1);
        if (pages > 1) {
            SetButtonText(_pageButton, Lang.F("Compañeros {0}-{1} de {2}", "Partners {0}-{1} of {2}", first + 1,
                Math.Min(first + MaxPartnerRows, total), total));
        }

        var row = 0;
        var index = 0;
        if (party != null) {
            foreach (var member in party.Members) {
                if (member.Id == session.LocalId) {
                    continue;
                }

                // Los de otras páginas no se dibujan
                if (index++ < first || row >= MaxPartnerRows) {
                    continue;
                }

                var entry = vitals.Get(member.Id);
                var text = new StringBuilder(member.Name);
                if (member.Status == PlayerStatus.Downed) {
                    text.Append(Lang.T("  ·  caído", "  ·  down"));
                } else if (member.Paused) {
                    text.Append(Lang.T("  ·  en pausa", "  ·  paused"));
                } else if (entry != null) {
                    text.Append(Lang.F("  ·  {0}/{1} máscaras", "  ·  {0}/{1} masks", entry.Health, entry.MaxHealth));
                    if (entry.Blue > 0) {
                        text.Append(Lang.F(" (+{0} azules)", " (+{0} blue)", entry.Blue));
                    }

                    // Dónde está: en una cinemática la zona es "ninguna" (salía "None"); en un sueño, se dice así
                    text.Append(Lang.F("  ·  {0} de alma  ·  ", "  ·  {0} soul  ·  ", entry.Soul));
                    text.Append(member.Status switch {
                        PlayerStatus.Cutscene => Lang.T("viendo una cinemática", "watching a cutscene"),
                        PlayerStatus.Dream => Lang.T("en un sueño", "in a dream"),
                        PlayerStatus.Joining => Lang.T("entrando en la partida", "joining the game"),
                        _ => entry.Zone == (byte) MapZone.NONE ? Lang.T("cambiando de sala", "changing rooms") : Zones.Name(entry.Zone)
                    });
                }

                _partnerIds[row] = member.Id;
                _gear.Clear();
                if (entry != null) {
                    AppendGear(_gear, entry);
                }

                _partnerTexts[row].text = _gear.Length > 0 ? $"{text}\n<size={GearSize}>{_gear}</size>" : text.ToString();
                _partnerTexts[row].gameObject.SetActive(true);
                _partnerRows[row].SetActive(true);
                SetButtonText(_partnerButtons[row], Lang.F("Dar geo a {0}", "Give geo to {0}", member.Name));
                SetButtonEnabled(_partnerButtons[row], HostSettings.Current.AllowGeoGifts);
                SetButtonText(_goToButtons[row], Lang.F("Ir con {0}", "Go to {0}", member.Name));
                SetButtonEnabled(_goToButtons[row], HostSettings.Current.AllowPartnerTravel);
                SetButtonText(_duelButtons[row], MultiplayerRunner.Instance?.Duel.ButtonText(member.Id) ?? Lang.T("Duelo", "Duel"));
                _kickButtons[row].gameObject.SetActive(MultiplayerRunner.Instance?.Session?.IsHost == true);
                row++;
            }
        }

        for (var fake = 1; fake <= TestExtraPlayers && row < MaxPartnerRows; fake++) {
            if (index++ < first) {
                continue;
            }

            _partnerIds[row] = 0;
            _partnerTexts[row].text = $"Prueba{fake}  ·  5/5 máscaras  ·  33 de alma  ·  Paso del Rey\n" +
                                      $"<size={GearSize}>Aguijón  ·  3 muescas  ·  sin amuletos</size>";
            _partnerTexts[row].gameObject.SetActive(true);
            _partnerRows[row].SetActive(true);
            SetButtonText(_partnerButtons[row], $"Dar geo a Prueba{fake}");
            SetButtonText(_goToButtons[row], $"Ir con Prueba{fake}");
            SetButtonText(_duelButtons[row], Lang.T("Duelo", "Duel"));
            _kickButtons[row].gameObject.SetActive(session.IsHost);
            row++;
        }

        // Con tres compañeros, el título «Ayuda» se quita (sus botones siguen): si no, la página no cabe hasta «Volver».
        // Y el mensaje solo ocupa sitio cuando dice algo
        _shownPartners = row;
        _helpTitle.gameObject.SetActive(row < MaxPartnerRows);
        _benchButton.gameObject.SetActive(HostSettings.Current.BenchReturn);
        _partnersMessage.gameObject.SetActive(!string.IsNullOrEmpty(_partnersMessage.text));

        for (var i = row; i < MaxPartnerRows; i++) {
            _partnerTexts[i].gameObject.SetActive(i == 0);
            _partnerTexts[i].text = i == 0 ? Lang.T("No hay compañeros conectados", "No partners connected") : string.Empty;
            _partnerRows[i].SetActive(false);
        }
    }

    private void CopyCode() {
        var session = MultiplayerRunner.Instance?.Session;
        if (session != null) {
            GUIUtility.systemCopyBuffer = MultiplayerRunner.FormatCode(session.RoomCode);
            Notice.Show(Lang.T("Código copiado", "Code copied"), 2f);
        }
    }

    private void ToggleCode() {
        _codeVisible = !_codeVisible;
        Refresh();
    }

    private void ToggleAddress() {
        _addressVisible = !_addressVisible;
        Refresh();
    }

    private void Leave() {
        var runner = MultiplayerRunner.Instance;
        if (runner.Session is { IsHost: false } && CoopSaves.ActiveWorld != null) {
            // Mundo del host: se guarda el personaje y se vuelve al menú principal
            runner.LeaveFromGame();
            return;
        }

        // Si es el host, antes de cerrar recoge el personaje de cada invitado
        runner.CloseGame();
        UIManager.instance.StartCoroutine(BackToPauseRoutine());
    }

    /// <summary>Abre la pantalla como el botón de la pausa.</summary>
    public void TestOpen() => OpenFromPause();

    /// <summary>Muestra una página: partida, ajustes, ajustes2, compañeros.</summary>
    public bool TestPage(string name) {
        var page = name switch {
            "partida" => MainPage,
            "ajustes" or "ajustes2" => SettingsPage,
            "compañeros" or "companeros" => PartnersPage,
            "skin" or "caballero" => SkinPage,
            _ => SettingsGroups.FirstOrDefault(g => g.Name == name)?.Page ?? -1
        };
        if (page < 0) {
            return false;
        }

        ShowPage(page, instant: true);
        return true;
    }
}
