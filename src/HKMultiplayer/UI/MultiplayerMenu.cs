using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GlobalEnums;
using HKMultiplayer.Game;
using HKMultiplayer.Game.Features;
using HKMultiplayer.Game.World;
using HKMultiplayer.Net.Crypto;
using HKMultiplayer.Util;
using UnityEngine;
using UnityEngine.UI;

namespace HKMultiplayer.UI;

/// <summary>
/// Menú "Multijugador" del menú principal: botón bajo "Iniciar partida" (copia del botón del juego) y pantalla con
/// páginas: inicio (nombre y puerto), hostear (hasta 4 mundos coop, borrar, nuevo), nuevo mundo y unirse.
/// </summary>
internal sealed partial class MultiplayerMenu : GameStyledMenu {
    public static MultiplayerMenu Instance { get; private set; }

    private const int StartPage = 0;
    private const int HostPage = 1;
    private const int NewWorldPage = 2;
    private const int JoinPage = 3;
    private const int DeletePage = 4;
    private const int ReportPage = 6;
    private const int OptionsPage = 7;
    private const int RoomPage = 8;
    private const int RoomSettingsPage = 9;

    /// <summary>Subpáginas de los grupos de ajustes de la sala: una por grupo, desde esta (ver BuildRoomPages).</summary>
    private const int RoomGroupFirstPage = 10;

    private InputField _name;
    private InputField _port;
    private InputField _newWorldName;
    private InputField _address;
    private InputField _code;
    private Text _joinStatus;
    private GameObject _steamList;
    private MenuOptionHorizontal _steamAccess;
    private Text _steamTitle;
    private GameObject _recentList;
    private Text _recentTitle;
    private Text _hostStatus;
    private GameObject _worldList;
    private MenuButton _newWorldButton;
    private Text _limitText;
    private Text _deleteQuestion;
    private CoopWorldInfo _pendingDelete;
    private Text _updateText;
    private MenuButton _updateButton;
    private MenuOptionHorizontal _reviveVolume;
    private string _updateUrl;
    private UpdateAction _updateAction;

    private static readonly string[] YesNo = { "Sí", "No" };
    private static readonly string[] YesNoEnglish = { "Yes", "No" };

    private static MenuButton _mainMenuButton;

    /// <summary>Añade el botón y la pantalla si el menú principal aún no los tiene. Barato: llamar cada frame.</summary>
    public static void EnsureInstalled() {
        if (_mainMenuButton != null) {
            return;
        }

        var ui = UIManager.instance;
        if (ui == null || ui.mainMenuScreen == null || ui.extrasMenuScreen == null) {
            return;
        }

        try {
            Build(ui);
        } catch (Exception e) {
            Log.Error($"No se pudo crear el menú Multijugador: {e}");
            _mainMenuButton = ui.mainMenuButtons.startButton;
        }
    }

    private static void Build(UIManager ui) {
        var startButton = ui.mainMenuButtons.startButton;
        var buttonObject = Instantiate(startButton.gameObject, startButton.transform.parent);
        buttonObject.name = "MultiplayerButton";
        buttonObject.transform.SetSiblingIndex(startButton.transform.GetSiblingIndex() + 1);
        var button = buttonObject.GetComponent<MenuButton>();
        MakeCustom(button, Lang.T("Multijugador", "Multiplayer"), () => Instance?.Open());
        var buttonList = startButton.transform.parent.GetComponent<MenuButtonList>();
        if (buttonList != null) {
            buttonList.AddSelectable(button, 1);
            buttonList.RecalculateNavigation();
        }

        var listRect = (RectTransform) startButton.transform.parent;
        listRect.sizeDelta += new Vector2(0f, ((RectTransform) startButton.transform).sizeDelta.y + 40f);

        Instance = CreateScreen<MultiplayerMenu>(ui, "MultiplayerMenuScreen", Lang.T("Multijugador", "Multiplayer"));
        Instance.BuildPages();
        _mainMenuButton = button;
        Log.Info("Menú Multijugador añadido al menú principal");
    }

    private void BuildPages() {
        var settings = HKMultiplayerMod.Settings;

        var start = NewPage(StartPage);
        AddText(start, Lang.T("Juega con amigos en tu red o por internet.", "Play with friends on your network or over the internet."), 40);
        AddSpace(start, 20);
        _name = AddInput(start, Lang.T("Tu nombre", "Your name"), settings.PlayerName, 24, InputField.ContentType.Standard);
        _port = AddInput(start, Lang.T("Puerto", "Port"), settings.Port.ToString(), 5, InputField.ContentType.IntegerNumber);
        AddSpace(start, 30);
        AddButton(start, Lang.T("Hostear un mundo", "Host a world"), () => ShowPage(HostPage));
        AddButton(start, Lang.T("Unirse a un mundo", "Join a world"), () => ShowPage(JoinPage));
        // Las opciones de este PC y los pasos para reportar en Discord con el registro ya limpio (ver BugReport), en una
        // fila: con las opciones en la portada, el cartel de Discord acababa encima de «Volver»
        var more = AddRow(start, "More", 84, 40);
        FitWidth(AddButton(more, Lang.T("Opciones", "Options"), () => ShowPage(OptionsPage), 34));
        FitWidth(AddButton(more, Lang.T("Reportar un problema", "Report a problem"), () => ShowReportPage(ReportPage), 34));
        AddSpace(start, 10);
        // La versión: una línea, o el botón de la nueva o de las novedades (ver RefreshUpdate)
        _updateText = AddText(start, string.Empty, 40);
        _updateButton = AddButton(start, string.Empty, OnUpdateButton, 44);
        AddSpace(start, 16);
        // El servidor de Discord del proyecto, al final de la página. En una fila centrada: suelto en la página se estiraba
        // a todo el ancho
        AddDiscordBanner(AddRow(start, "Discord", 136, 0), Lang.T("Únete al Discord", "Join the Discord"),
            Lang.T("Ayuda, gente con quien jugar y aviso de cada versión nueva",
                "Help, people to play with and a ping for every new version"), () => BugReport.OpenDiscord());
        UpdateCheck.Changed += RefreshUpdate;
        Updater.Changed += RefreshUpdate;

        BuildOptionsPage();

        var host = NewPage(HostPage);
        AddText(host, Lang.F("Elige un mundo coop (hasta {0}). Tus partidas normales no se tocan.", "Pick a coop world (up to {0}). Your normal saves are not touched.", WorldStore.MaxWorlds), 36);
        AddSpace(host, 10);
        _worldList = new GameObject("Worlds", typeof(RectTransform), typeof(VerticalLayoutGroup));
        _worldList.transform.SetParent(host.transform, false);
        var listLayout = _worldList.GetComponent<VerticalLayoutGroup>();
        listLayout.childControlHeight = true;
        listLayout.childControlWidth = true;
        listLayout.childForceExpandHeight = false;
        AddSpace(host, 10);
        _newWorldButton = AddButton(host, Lang.T("Nuevo mundo", "New world"), () => ShowPage(NewWorldPage));
        _limitText = AddText(host, Lang.F("Ya tienes {0} mundos: borra uno para crear otro.", "You already have {0} worlds: delete one to create another.", WorldStore.MaxWorlds), 34);
        _hostStatus = AddText(host, string.Empty, 34);
        AddSpace(host, 10);
        // Dónde están los mundos: para hacer copias de seguridad o pasarlos a otro PC
        var where = AddText(host, Lang.F("Los mundos se guardan en este PC, en:\n{0}", "Worlds are saved on this PC, in:\n{0}", WorldStore.Root.Replace('/', '\\')), 30);
        where.GetComponent<LayoutElement>().preferredHeight = 30 * 3.4f;
        AddButton(host, Lang.T("Abrir carpeta de los mundos", "Open worlds folder"), OpenWorldsFolder, fontSize: 34);

        var newWorld = NewPage(NewWorldPage);
        AddText(newWorld, Lang.T("Un mundo coop empieza como una partida nueva y lo guarda tu PC.", "A coop world starts like a new game and is saved on your PC."), 38);
        AddSpace(newWorld, 20);
        _newWorldName = AddInput(newWorld, Lang.T("Nombre del mundo", "World name"), string.Empty, 40, InputField.ContentType.Standard);
        AddSpace(newWorld, 10);
        AddOption(newWorld, Lang.T("Modo", "Mode"), ModeNames(), 0, index => {
            _newWorldMode = (CoopWorldMode) index;
            _modeHelp.text = ModeHelp(_newWorldMode);
        });
        _modeHelp = AddText(newWorld, ModeHelp(CoopWorldMode.Classic), 30);
        AddSpace(newWorld, 20);
        AddButton(newWorld, Lang.T("Desde una partida", "From a save file"), () => {
            ShowPage(FromSavePage);
            RefreshSaves();
        });
        AddButton(newWorld, Lang.T("Crear y hostear", "Create and host"), () => {
            var world = WorldStore.Create(_newWorldName.text, _newWorldMode);
            if (world == null) {
                ShowPage(HostPage);
                return;
            }

            _newWorldName.text = string.Empty;
            UIManager.instance.StartCoroutine(HostRoutine(world));
        });

        BuildFromSavePage();
        BuildBackupPages();

        var join = NewPage(JoinPage);
        // Amigos de Steam con una partida abierta: un botón para cada uno (se rellena al abrir la página)
        _steamTitle = AddText(join, Lang.T("Amigos de Steam", "Steam friends"), 40, title: true);
        _steamList = new GameObject("SteamFriends", typeof(RectTransform), typeof(VerticalLayoutGroup));
        _steamList.transform.SetParent(join.transform, false);
        var steamLayout = _steamList.GetComponent<VerticalLayoutGroup>();
        steamLayout.childControlHeight = true;
        steamLayout.childControlWidth = true;
        steamLayout.childForceExpandHeight = false;
        AddSpace(join, 16);
        // Partidas por IP en las que ya entró: un botón para volver sin escribir dirección ni código (issue #12)
        _recentTitle = AddText(join, Lang.T("Partidas recientes", "Recent games"), 40, title: true);
        _recentList = new GameObject("RecentGames", typeof(RectTransform), typeof(VerticalLayoutGroup));
        _recentList.transform.SetParent(join.transform, false);
        var recentLayout = _recentList.GetComponent<VerticalLayoutGroup>();
        recentLayout.childControlHeight = true;
        recentLayout.childControlWidth = true;
        recentLayout.childForceExpandHeight = false;
        AddSpace(join, 16);
        AddText(join, Lang.T("Por IP: pide al host su dirección y el código de la partida.", "By IP: ask the host for their address and the game code."), 38);
        AddSpace(join, 20);
        // Con mando no se puede escribir en los campos (sin el teclado de Steam): lo que el host mandó por el chat se pega.
        // Encima de los campos, para que sea lo primero que se resalta con el mando al abrir la página
        AddButton(join, Lang.T("Pegar dirección y código", "Paste address and code"), PasteInvite);
        _address = AddInput(join, Lang.T("Dirección del host", "Host address"), settings.LastAddress, 64, InputField.ContentType.Standard);
        _code = AddInput(join, Lang.T("Código", "Code"), string.Empty, 9, InputField.ContentType.Custom);
        _code.onValidateInput = (_, _, c) => c == '-' || char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : '\0';
        AddSpace(join, 30);
        AddButton(join, Lang.T("Unirse", "Join"), Join);
        _joinStatus = AddText(join, string.Empty, 34);
        AddText(join, Lang.T("Tu personaje se guarda en el mundo del host, en su PC (al volver a unirte lo recuperas).", "Your character is saved in the host's world, on their PC (you get it back when you join again)."), 28);

        BuildReportPage(ReportPage);

        var delete = NewPage(DeletePage);
        _deleteQuestion = AddText(delete, string.Empty, 44, title: true);
        AddText(delete, Lang.T("Se borra de este PC con todo su progreso y no se puede deshacer.", "It is deleted from this PC with all its progress and cannot be undone."), 36);
        AddSpace(delete, 30);
        AddButton(delete, Lang.T("Cancelar", "Cancel"), () => ShowPage(HostPage));
        AddButton(delete, Lang.T("Borrar para siempre", "Delete forever"), () => {
            if (_pendingDelete != null) {
                if (WorldStore.Settle(_pendingDelete)) {
                    WorldStore.Delete(_pendingDelete.Id);
                }

                _pendingDelete = null;
            }

            ShowPage(HostPage);
        });

        BuildRoomPages();
        RefreshUpdate();
        ShowPage(StartPage, instant: true);
    }

    /// <summary>
    /// «Opciones»: lo de este PC, como en las opciones del juego (una fila con flechas por ajuste), en una columna más
    /// estrecha que la pantalla.
    /// </summary>
    private void BuildOptionsPage() {
        var settings = HKMultiplayerMod.Settings;
        var page = NewPage(OptionsPage);
        AddText(page, Lang.T("Opciones", "Options"), 46, title: true);
        AddText(page, Lang.T("Se guardan en este PC.", "They are saved on this PC."), 34);
        AddSpace(page, 20);
        var column = new GameObject("Options", typeof(RectTransform), typeof(VerticalLayoutGroup));
        column.transform.SetParent(page.transform, false);
        var layout = column.GetComponent<VerticalLayoutGroup>();
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;
        layout.padding = new RectOffset(OptionsInset, OptionsInset, 0, 0);
        layout.spacing = 8f;
        AddOption(column, Lang.T("Buscar actualizaciones", "Check for updates"), Lang.Labels(YesNo, YesNoEnglish),
            settings.CheckForUpdates ? 0 : 1, index => {
                HKMultiplayerMod.Settings.CheckForUpdates = index == 0;
                HKMultiplayerMod.SaveSettings();
                if (index == 0) {
                    UpdateCheck.CheckAgain(UIManager.instance);
                }

                RefreshUpdate();
            });
        // De este PC: también se cambia en la pausa, en «Tu caballero»
        _reviveVolume = AddOption(column, Lang.T("Volumen de revivir", "Revive volume"), ReviveAudio.VolumeLabels(),
            ReviveAudio.VolumeIndex(), index => SetOptionValue(_reviveVolume, ReviveAudio.SetVolume(index)));
        // Quién entra por Steam en las partidas que hosteas (sin Steam, la opción no sale: ver OnPageShowing)
        _steamAccess = AddOption(column, Lang.T("Partidas por Steam", "Steam games"),
            Lang.Labels(new[] { "Amigos", "Solo invitados", "Nadie" }, new[] { "Friends", "Invited only", "Nobody" }),
            Mathf.Clamp(settings.SteamAccess, 0, 2), index => {
                HKMultiplayerMod.Settings.SteamAccess = index;
                HKMultiplayerMod.SaveSettings();
            });
        // Cuántos caben en las partidas que hosteas: más de 4 es experimental
        AddOption(column, Lang.T("Jugadores en tus partidas", "Players in your games"), MaxPlayersLabels(),
            settings.ClampedMaxPlayers - Settings.GlobalSettings.StablePlayers, index => {
                HKMultiplayerMod.Settings.MaxPlayers = Settings.GlobalSettings.StablePlayers + index;
                HKMultiplayerMod.SaveSettings();
            });
    }

    /// <summary>«4», «5 (experimental)»… hasta el máximo.</summary>
    private static string[] MaxPlayersLabels() {
        var labels = new string[Settings.GlobalSettings.MaxPlayersLimit - Settings.GlobalSettings.StablePlayers + 1];
        for (var i = 0; i < labels.Length; i++) {
            var count = Settings.GlobalSettings.StablePlayers + i;
            labels[i] = i == 0 ? count.ToString() : Lang.F("{0} (experimental)", "{0} (experimental)", count);
        }

        return labels;
    }

    /// <summary>
    /// Un botón en una fila de una página del título mide su texto y el aire de los adornos de selección a los lados: sin
    /// ancho propio la fila lo dejaba en nada.
    /// </summary>
    /// <summary>
    /// Baja la letra del texto de un botón hasta que quepa en su ancho: con un nombre de mundo largo y una zona larga
    /// («M3Radiancia · 1 h 25 min · Guarida de las Bestias»), el texto se salía y quedaba debajo de «Copias».
    /// </summary>
    private static void ShrinkToWidth(MenuButton button, float width, int minSize = 26) {
        var label = button.GetComponentInChildren<Text>(true);
        if (label == null) {
            return;
        }

        while (label.fontSize > minSize && label.preferredWidth > width - 40f) {
            label.fontSize -= 2;
        }
    }

    private static void FitWidth(MenuButton button) {
        var label = button.GetComponentInChildren<Text>(true);
        if (label != null) {
            button.GetComponent<LayoutElement>().preferredWidth = Mathf.Ceil(label.preferredWidth) + 140f;
        }
    }

    /// <summary>Margen a cada lado de la columna de «Opciones»: a todo el ancho, etiqueta y valor quedaban muy lejos.</summary>
    private const int OptionsInset = 200;

    // =====================================================================================================
    // Sala de espera (ver WaitingRoom)
    // =====================================================================================================

    private Text _roomTitle;
    private Text _roomCode;
    private Text _roomAddress;
    private GameObject _roomCodeRow;
    private MenuButton _roomShowCode;
    private MenuButton _roomShowAddress;
    private Text _roomPlayers;
    private Text _roomStatus;
    private MenuButton _roomStart;
    private MenuButton _roomReady;
    private MenuButton _roomInvite;
    private bool _roomCodeVisible;
    private bool _roomAddressVisible;
    private bool _roomLocalReady;

    /// <summary>El host ya pulsó «Empezar» con alguien sin marcar «listo»: la segunda vez empieza igual.</summary>
    private bool _roomStartWarned;

    /// <summary>Un error de la sala que se queda en pantalla hasta la próxima acción (null: el texto de siempre).</summary>
    private string _roomMessage;

    /// <summary>Si este PC entró a la sala como host (para volver a su página al cerrarse).</summary>
    private bool _roomAsHost;

    private float _nextRoomRefresh;
    private readonly Dictionary<HostOption, MenuButton> _roomSettingButtons = new();
    private readonly List<Text> _roomSettingsNotes = new();

    /// <summary>
    /// La sala: arriba el mundo y, para el host, el código y la IP (ocultos hasta pulsar «Mostrar»); en medio los jugadores
    /// con su ping y si están listos; abajo «Empezar» (host) o «Estoy listo» (invitado) y los ajustes de la partida, que el
    /// host cambia aquí antes de empezar y el invitado solo ve.
    /// </summary>
    private void BuildRoomPages() {
        var room = NewPage(RoomPage, menu: true);
        _roomTitle = AddText(room, string.Empty, HeadingSize, title: true);
        _roomCode = AddText(room, string.Empty, InfoSize);
        _roomAddress = AddText(room, string.Empty, InfoSize);
        _roomCodeRow = AddMenuRow(room, "Code");
        _roomShowCode = AddButton(_roomCodeRow, Lang.T("Mostrar código", "Show code"), () => {
            _roomCodeVisible = !_roomCodeVisible;
            RefreshRoom();
        });
        AddButton(_roomCodeRow, Lang.T("Copiar código", "Copy code"), CopyRoomCode);
        _roomShowAddress = AddButton(_roomCodeRow, Lang.T("Mostrar mi IP", "Show my IP"), () => {
            _roomAddressVisible = !_roomAddressVisible;
            RefreshRoom();
        });
        AddSection(room);
        AddText(room, Lang.T("Jugadores", "Players"), HeadingSize, title: true);
        // A la izquierda dentro de su columna, como en la pausa: centradas, las líneas no quedaban alineadas
        _roomPlayers = AddParagraph(AddList(room, "Players"), InfoSize, natural: true);
        AddSection(room);
        _roomStatus = AddParagraph(room, InfoSize);
        var buttons = AddMenuRow(room, "Buttons");
        _roomStart = AddButton(buttons, Lang.T("Empezar", "Start"), () => UIManager.instance.StartCoroutine(StartRoomRoutine()));
        _roomReady = AddButton(buttons, ReadyLabel(false), ToggleReady);
        AddButton(buttons, Lang.T("Ajustes de la partida", "Game settings"), () => ShowPage(RoomSettingsPage));
        // Con Steam: invitar a amigos a la sala (los invitados también pueden)
        _roomInvite = AddButton(buttons, Lang.T("Invitar amigos de Steam", "Invite Steam friends"),
            () => Steam.SteamLink.Platform?.OpenInviteDialog());

        // Los mismos grupos que en Pausa › Multijugador › Ajustes de la partida (SessionMenu.SettingsGroups)
        var groups = SessionMenu.SettingsGroups;
        var grouped = groups.SelectMany(g => g.Options).ToHashSet();
        var extra = HostSettings.Options.Where(o => !grouped.Contains(o)).ToArray();
        var settingsPage = NewPage(RoomSettingsPage, menu: true);
        _roomSettingsNotes.Add(AddParagraph(settingsPage, InfoSize));
        AddSection(settingsPage);
        var groupList = AddList(settingsPage, "Groups");
        for (var i = 0; i < groups.Length; i++) {
            var group = groups[i];
            var target = RoomGroupFirstPage + i;
            AddButton(groupList, group.Title(), () => ShowPage(target));

            var groupPage = NewPage(target, menu: true);
            _roomSettingsNotes.Add(AddParagraph(groupPage, InfoSize));
            AddSection(groupPage);
            // Un ajuste sin grupo (si se añade uno a HostSettings.Options) va al último, como en la pausa
            var options = i == groups.Length - 1 ? group.Options.Concat(extra) : group.Options;
            var list = AddList(groupPage, "Options");
            foreach (var option in options) {
                var chosen = option;
                _roomSettingButtons[option] = AddButton(list, string.Empty, () => {
                    HostSettings.Current.Set(chosen, (HostSettings.Current.IndexOf(chosen) + 1) % chosen.Values.Length);
                    RefreshRoomSettings();
                });
            }
        }
    }

    /// <summary>
    /// «Estoy listo: Sí/No», como los ajustes («Ajuste: valor»): el texto casi no cambia de ancho al pulsarlo. Con «Ya no
    /// estoy listo» el botón crecía y el adorno de selección quedaba encima del texto.
    /// </summary>
    private static string ReadyLabel(bool ready) =>
        Lang.F("Estoy listo: {0}", "I'm ready: {0}", ready ? Lang.T("Sí", "Yes") : Lang.T("No", "No"));

    private static bool IsRoomGroupPage(int page) =>
        page >= RoomGroupFirstPage && page < RoomGroupFirstPage + SessionMenu.SettingsGroups.Length;

    /// <summary>Entra en la sala (al abrirla el host o al conectar el invitado).</summary>
    private void EnterRoom(bool asHost) {
        _roomAsHost = asHost;
        _roomLocalReady = false;
        _roomStartWarned = false;
        _roomMessage = null;
        _roomCodeVisible = false;
        _roomAddressVisible = false;
        ShowPage(RoomPage);
    }

    /// <summary>
    /// Sale de la sala con «Volver»: el host la cierra (los invitados vuelven a su página de unirse con el aviso) y el
    /// invitado se va.
    /// </summary>
    private void LeaveRoom() {
        var runner = MultiplayerRunner.Instance;
        Log.Info(_roomAsHost ? "Sala de espera cerrada por el host" : "Fuera de la sala de espera");
        runner?.Leave();
        if (_roomAsHost) {
            _hostStatus.text = string.Empty;
            ShowPage(HostPage);
        } else {
            _joinStatus.text = string.Empty;
            ShowPage(JoinPage);
        }
    }

    private void CopyRoomCode() {
        var session = MultiplayerRunner.Instance?.Session;
        if (session != null) {
            GUIUtility.systemCopyBuffer = MultiplayerRunner.FormatCode(session.RoomCode);
            _roomMessage = Lang.T("Código copiado", "Code copied");
            RefreshRoom();
        }
    }

    private void ToggleReady() {
        var room = MultiplayerRunner.Instance?.Room;
        if (room != null && room.SetReady(!_roomLocalReady)) {
            _roomLocalReady = !_roomLocalReady;
            _roomMessage = null;
        }

        RefreshRoom();
    }

    /// <summary>
    /// «Empezar»: si alguien no marcó «listo», avisa una vez y empieza a la segunda pulsación. Se oculta el menú y el host
    /// carga el mundo; los invitados lo reciben en cuanto está jugando.
    /// </summary>
    private IEnumerator StartRoomRoutine() {
        var runner = MultiplayerRunner.Instance;
        if (Busy || runner == null || !runner.Room.CanStart) {
            yield break;
        }

        var waiting = runner.Room.CountGuests() - runner.Room.CountReady();
        if (waiting > 0 && !_roomStartWarned) {
            _roomStartWarned = true;
            _roomMessage = Lang.F("A {0} jugador(es) les falta marcar que están listos. Pulsa «Empezar» otra vez para empezar igual.",
                "{0} player(s) haven't marked themselves ready. Press \"Start\" again to start anyway.", waiting);
            RefreshRoom();
            yield break;
        }

        if (!CoopSaves.CanStart) {
            _roomMessage = Lang.T("Espera un momento: el juego aún no está listo", "Wait a moment: the game isn't ready yet");
            RefreshRoom();
            yield break;
        }

        Busy = true;
        var ui = UIManager.instance;
        yield return ui.StartCoroutine(ui.HideMenu(Screen));
        Busy = false;
        var error = runner.Room.Start();
        if (error != null) {
            // No se pudo: la sala sigue abierta y se vuelve a ver con el motivo
            _roomMessage = error;
            RefreshRoom();
            yield return ui.StartCoroutine(ui.ShowMenu(Screen));
        }
    }

    /// <summary>
    /// Lo que se ve en la sala, desde la sesión y lo que cuenta el host. Si la partida se cerró o se perdió la conexión,
    /// vuelve a la página de hostear o de unirse con el motivo.
    /// </summary>
    private void RefreshRoom() {
        var runner = MultiplayerRunner.Instance;
        var session = runner?.Session;
        if (session == null || !session.IsActive) {
            var reason = runner?.StatusMessage ?? string.Empty;
            if (_roomAsHost) {
                _hostStatus.text = reason;
                ShowPage(HostPage);
            } else {
                _joinStatus.text = reason;
                ShowPage(JoinPage);
            }

            return;
        }

        var room = runner.Room;
        var view = room.View;
        _roomTitle.text = view.World.Length > 0
            ? Lang.F("Sala de espera: {0}", "Waiting room: {0}", view.World)
            : Lang.T("Sala de espera", "Waiting room");

        // El código y la IP solo los ve el host, ocultos hasta pulsar «Mostrar» (como en la pausa)
        var host = session.IsHost;
        _roomCode.gameObject.SetActive(host);
        _roomCodeRow.SetActive(host);
        _roomAddress.gameObject.SetActive(host);
        if (host) {
            _roomCode.text = _roomCodeVisible
                ? Lang.F("Código de la partida: {0}", "Game code: {0}", MultiplayerRunner.FormatCode(session.RoomCode))
                : Lang.T("Código de la partida: ******", "Game code: ******");
            SetButtonText(_roomShowCode, _roomCodeVisible ? Lang.T("Ocultar código", "Hide code") : Lang.T("Mostrar código", "Show code"));
            var byIp = session.Port is > 0;
            _roomAddress.text = !byIp
                ? Lang.T("Partida solo por Steam (no se pudo abrir el puerto)", "Steam-only game (the port couldn't be opened)")
                : _roomAddressVisible
                    ? Lang.F("Tu IP: {0}   ·   puerto {1}", "Your IP: {0}   ·   port {1}", MultiplayerRunner.LocalAddresses(), session.Port)
                    : Lang.T("Tu IP está oculta", "Your IP is hidden");
            _roomShowAddress.gameObject.SetActive(byIp);
            SetButtonText(_roomShowAddress, _roomAddressVisible ? Lang.T("Ocultar mi IP", "Hide my IP") : Lang.T("Mostrar mi IP", "Show my IP"));
        }

        // Su nombre, el ping con el host y si está listo; uno por línea y, con más de cuatro, de dos en dos para que
        // ocho jugadores no empujen los botones fuera de la pantalla
        var text = new StringBuilder();
        var perLine = session.Players.Count() > 4 ? 2 : 1;
        var shown = 0;
        foreach (var player in session.Players.OrderBy(p => p.Id)) {
            if (shown > 0) {
                text.Append(shown % perLine == 0 ? "\n" : "        ");
            }

            shown++;

            text.Append(player.Name);
            if (player.IsLocal) {
                text.Append(Lang.T(" (tú)", " (you)"));
            }

            if (player.Id == Session.GameSession.HostPlayerId) {
                text.Append(Lang.T("  ·  anfitrión", "  ·  host"));
                continue;
            }

            text.Append("  ·  ").Append(player.Ping).Append(" ms  ·  ");
            text.Append(view.IsReady(player.Id) ? Lang.T("listo", "ready") : Lang.T("esperando", "waiting"));
        }

        _roomPlayers.text = text.ToString();

        _roomStart.gameObject.SetActive(host);
        _roomReady.gameObject.SetActive(!host);
        SetButtonEnabled(_roomStart, room.CanStart);
        SetButtonEnabled(_roomReady, !view.Started);
        SetButtonText(_roomReady, ReadyLabel(_roomLocalReady));
        _roomInvite.gameObject.SetActive(Steam.SteamLink.Platform is { Lobby: not 0 });

        if (_roomMessage != null) {
            _roomStatus.text = _roomMessage;
        } else if (!host && view.Started) {
            var joining = runner.World.JoinStatus;
            _roomStatus.text = Lang.T("La partida ya empezó: entras en el mundo del host.", "The game has already started: you're entering the host's world.") +
                               (joining.Length > 0 ? "\n" + joining : string.Empty);
        } else {
            _roomStatus.text = host
                ? Lang.T("Tus amigos entran con tu código. Cuando estén todos, pulsa «Empezar». «Volver» cierra la sala.",
                    "Your friends join with your code. When everyone is here, press \"Start\". \"Back\" closes the room.")
                : Lang.T("Marca que estás listo. El host empieza la partida cuando estén todos. «Volver» te saca de la sala.",
                    "Mark yourself ready. The host starts the game when everyone is here. \"Back\" takes you out of the room.");
        }

        RefreshRoomSettings();
    }

    /// <summary>Los ajustes que rigen (en el invitado, los que dice el host) y si se pueden cambiar.</summary>
    private void RefreshRoomSettings() {
        var settings = HostSettings.Current;
        var editable = MultiplayerRunner.Instance?.Session is { IsHost: true };
        foreach (var pair in _roomSettingButtons) {
            SetButtonText(pair.Value, $"{pair.Key.Label}: {pair.Key.Labels[settings.IndexOf(pair.Key)]}");
            SetButtonEnabled(pair.Value, editable);
        }

        var note = editable
            ? Lang.T("Se aplican a todos y se guardan en este mundo", "They apply to everyone and are saved in this world")
            : Lang.T("Los decide el host: aquí solo se ven", "The host decides them: here you can only see them");
        foreach (var text in _roomSettingsNotes) {
            text.text = note;
        }
    }

    /// <summary>
    /// Un invitado que entró en una sala sin tener el menú abierto (por Steam, desde la invitación o «Unirse») la ve sola en
    /// el menú principal. Barato: llamar cada frame.
    /// </summary>
    public static void ShowRoomWhenIdle() {
        var menu = Instance;
        var runner = MultiplayerRunner.Instance;
        var ui = UIManager.instance;
        if (menu == null || runner == null || ui == null || menu.Busy || menu.gameObject.activeInHierarchy ||
            runner.Session is not { IsHost: false } || !runner.Room.InRoom || !runner.Room.HasView ||
            runner.Room.View.Started || !CoopSaves.CanStart || ui.menuState != MainMenuState.MAIN_MENU) {
            return;
        }

        Log.Info("Sala de espera: se abre el menú Multijugador para verla");
        menu.EnterRoom(asHost: false);
        ui.StartCoroutine(menu.OpenRoutine());
    }

    // =====================================================================================================
    // Versiones
    // =====================================================================================================

    /// <summary>
    /// Lo que se sabe de las versiones: una nueva para descargar (todos tienen que llevar la misma para jugar juntos),
    /// las novedades de la recién instalada, o que es la más nueva.
    /// </summary>
    private void RefreshUpdate() {
        if (_updateText == null) {
            return;
        }

        var current = HKMultiplayerMod.Version;
        string text;
        string button = null;
        _updateUrl = null;
        _updateAction = UpdateAction.OpenPage;
        var target = Updater.TargetVersion ?? UpdateCheck.Latest;
        if (Updater.Current == Updater.Stage.Downloading) {
            // Sin botón mientras baja: el texto dice cuánto lleva
            text = Lang.F("Actualizando a la {0}… {1} %", "Updating to {0}… {1}%", target, Mathf.RoundToInt(Updater.Progress * 100f));
        } else if (Updater.Current == Updater.Stage.Ready) {
            text = Lang.F("La {0} está instalada: se usará al volver a abrir el juego.", "Version {0} is installed: it'll be used the next time you open the game.", target);
            button = Lang.T("Cerrar el juego", "Close the game");
            _updateAction = UpdateAction.Quit;
        } else if (Updater.Current == Updater.Stage.NeedsInstaller) {
            text = Lang.F("La {0} es para otra versión de Hollow Knight: hace falta el instalador.", "Version {0} is for a different Hollow Knight version: it needs the installer.", target);
            button = Lang.F("Descargar la {0}", "Download {0}", target);
            _updateUrl = UpdateCheck.LatestUrl;
        } else if (Updater.Current == Updater.Stage.Failed) {
            text = Lang.F("No se pudo actualizar: {0}. Tu versión sigue igual.", "Couldn't update: {0}. Your version is unchanged.", Updater.Error);
            button = Lang.F("Descargar la {0}", "Download {0}", target);
            _updateUrl = UpdateCheck.LatestUrl;
        } else if (UpdateCheck.NewerAvailable && Updater.Available) {
            text = Lang.F("Hay una versión nueva: la {0} (tienes la {1}). Para jugar juntos, todos necesitan la misma.", "A new version is out: {0} (you have {1}). To play together, everyone needs the same one.", UpdateCheck.Latest, current);
            button = Lang.F("Actualizar a la {0}", "Update to {0}", UpdateCheck.Latest);
            _updateAction = UpdateAction.Install;
        } else if (UpdateCheck.NewerAvailable) {
            text = Lang.F("Hay una versión nueva: la {0} (tienes la {1}). Para jugar juntos, todos necesitan la misma.", "A new version is out: {0} (you have {1}). To play together, everyone needs the same one.", UpdateCheck.Latest, current);
            button = Lang.F("Descargar la {0}", "Download {0}", UpdateCheck.Latest);
            _updateUrl = UpdateCheck.LatestUrl;
        } else if (UpdateCheck.JustUpdated) {
            text = Lang.F("Actualizado a la {0}.", "Updated to {0}.", current);
            button = Lang.F("Novedades de la {0}", "What's new in {0}", current);
            _updateUrl = UpdateCheck.CurrentNotesUrl;
        } else if (UpdateCheck.Latest != null) {
            text = Lang.F("Tienes la versión más nueva ({0}).", "You have the newest version ({0}).", current);
        } else {
            text = Lang.F("Versión {0}", "Version {0}", current);
        }

        // Recién actualizado basta el botón de las novedades (dice ya la versión): una línea menos en la portada
        _updateText.text = text;
        var showText = !UpdateCheck.JustUpdated || UpdateCheck.NewerAvailable || Updater.Current != Updater.Stage.Idle;
        if (_updateText.gameObject.activeSelf != showText) {
            _updateText.gameObject.SetActive(showText);
        }

        if (button != null) {
            SetButtonText(_updateButton, button);
        }

        if (_updateButton.gameObject.activeSelf != (button != null)) {
            _updateButton.gameObject.SetActive(button != null);
        }
    }

    private enum UpdateAction {
        OpenPage,
        Install,
        Quit
    }

    private void OnUpdateButton() {
        switch (_updateAction) {
            case UpdateAction.Install:
                // En el que no se apaga: el menú se esconde al cerrarlo y cortaría la descarga
                if (MultiplayerRunner.Instance != null) {
                    Updater.Begin(MultiplayerRunner.Instance);
                }

                break;
            case UpdateAction.Quit:
                Log.Info("Actualizar: se cierra el juego para usar la versión nueva");
                Application.Quit();
                break;
            default:
                OpenUpdatePage();
                break;
        }
    }

    private void OpenUpdatePage() {
        if (!string.IsNullOrEmpty(_updateUrl)) {
            Log.Info($"Abriendo {_updateUrl}");
            Application.OpenURL(_updateUrl);
        }
    }

    // =====================================================================================================
    // Navegación
    // =====================================================================================================

    private void Open() {
        if (Busy) {
            return;
        }

        ShowPage(StartPage, instant: true);
        UIManager.instance.StartCoroutine(OpenRoutine());
    }

    /// <summary>Igual que el juego al ir a "Extras": se apaga el título y el menú principal y entra esta pantalla.</summary>
    private IEnumerator OpenRoutine() {
        Busy = true;
        var ui = UIManager.instance;
        var input = GameManager.instance.inputHandler;
        input.StopUIInput();
        ui.StartCoroutine(FadeSprite(ui.gameTitle, 0f));
        ui.subtitleFSM.SendEvent("FADE OUT");
        yield return ui.StartCoroutine(ui.FadeOutCanvasGroup(ui.mainMenuScreen));
        ui.currentDynamicMenu = Screen;
        SetMenuState?.Invoke(ui, new object[] { MainMenuState.DYNAMIC_MENU });
        yield return ui.StartCoroutine(ui.ShowMenu(Screen));
        input.StartUIInput();
        Busy = false;
        SelectFirst();
    }

    protected override void OnBack() {
        if (Busy || BackupsBack()) {
            return;
        }

        switch (CurrentPage) {
            case StartPage:
                SaveFields();
                UIManager.instance.StartCoroutine(LeaveRoutine());
                break;
            case NewWorldPage:
            case DeletePage:
                ShowPage(HostPage);
                break;
            case FromSavePage:
                ShowPage(NewWorldPage);
                break;
            case RoomPage:
                LeaveRoom();
                break;
            case RoomSettingsPage:
                ShowPage(RoomPage);
                break;
            default:
                ShowPage(IsRoomGroupPage(CurrentPage) ? RoomSettingsPage : StartPage);
                break;
        }
    }

    private IEnumerator LeaveRoutine() {
        Busy = true;
        var ui = UIManager.instance;
        yield return ui.StartCoroutine(ui.HideMenu(Screen));
        ui.UIGoToMainMenu();
        Busy = false;
    }

    protected override void OnPageShowing(int page) {
        if (page == OptionsPage) {
            _steamAccess.gameObject.SetActive(Steam.SteamLink.Available);
            SetOptionValue(_reviveVolume, ReviveAudio.VolumeIndex());
        } else if (page == HostPage) {
            RefreshWorlds();
        } else if (page == JoinPage) {
            RefreshRecentGames();
            RefreshSteamFriends();
        } else if (page == RoomPage) {
            RefreshRoom();
        } else if (page == RoomSettingsPage || IsRoomGroupPage(page)) {
            RefreshRoomSettings();
        }
    }

    /// <summary>Amigos de Steam que tienen una partida de HKMultiplayer abierta (sin Steam, la sección no sale).</summary>
    private void RefreshSteamFriends() {
        foreach (Transform child in _steamList.transform) {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }

        var steam = Steam.SteamLink.Platform;
        _steamTitle.gameObject.SetActive(steam != null);
        _steamList.SetActive(steam != null);
        if (steam == null) {
            return;
        }

        System.Collections.Generic.List<Steam.SteamFriendGame> games;
        try {
            games = steam.FriendGames();
        } catch (Exception e) {
            Log.Warn($"No se pudo leer la lista de amigos de Steam: {e.Message}");
            games = new System.Collections.Generic.List<Steam.SteamFriendGame>();
        }

        foreach (var game in games.Take(4)) {
            var lobby = game.Lobby;
            AddButton(_steamList, Lang.F("Unirse a {0}", "Join {0}", game.Name), () => JoinSteam(lobby), 40);
        }

        if (games.Count == 0) {
            AddText(_steamList, Lang.T("Ningún amigo tiene una partida abierta. También pueden invitarte desde Steam.",
                "No friend has a game open. They can also invite you from Steam."), 30);
        }

        SetFirst(JoinPage, null);
    }

    /// <summary>
    /// «Partidas recientes»: un botón por cada una (la más reciente arriba). Si el campo del código está vacío y la dirección
    /// es la de la más reciente, se rellena con su código: el host abre ese mundo siempre con el mismo.
    /// </summary>
    private void RefreshRecentGames() {
        foreach (Transform child in _recentList.transform) {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }

        var recent = (HKMultiplayerMod.Settings.RecentGames ?? new System.Collections.Generic.List<Settings.RecentGame>())
            .Where(g => g != null && !string.IsNullOrEmpty(g.Address) && RoomCode.IsValid(RoomCode.Normalize(g.RoomCode)))
            .Take(Settings.GlobalSettings.MaxRecentGames).ToList();
        _recentTitle.gameObject.SetActive(recent.Count > 0);
        _recentList.SetActive(recent.Count > 0);
        foreach (var game in recent) {
            var target = game;
            var who = string.IsNullOrEmpty(game.HostName) ? game.Address : $"{game.HostName} ({game.Address})";
            AddButton(_recentList, Lang.F("Volver con {0}", "Rejoin {0}", who), () => JoinRecent(target), 40);
        }

        if (recent.Count > 0 && string.IsNullOrEmpty(_code.text) && _address.text == recent[0].Address) {
            _code.text = MultiplayerRunner.FormatCode(RoomCode.Normalize(recent[0].RoomCode));
        }
    }

    private void JoinRecent(Settings.RecentGame game) {
        _address.text = game.Address;
        _port.text = game.Port.ToString();
        _code.text = MultiplayerRunner.FormatCode(RoomCode.Normalize(game.RoomCode));
        Join();
    }

    private void JoinSteam(ulong lobby) {
        SaveFields();
        if (!CoopSaves.CanStart) {
            _joinStatus.text = Lang.T("Únete desde el menú principal", "Join from the main menu");
            return;
        }

        MultiplayerRunner.Instance.JoinSteamLobby(lobby, _name.text);
    }

    private const int FromSavePage = 5;

    /// <summary>Lista de las ranuras del juego en la página «Desde una partida» (se rellena al abrirla).</summary>
    private GameObject _saveList;

    private Text _saveStatus;

    private void BuildFromSavePage() {
        var page = NewPage(FromSavePage);
        AddText(page, Lang.T("Se copia la partida elegida: la original no cambia y lo que juegues en coop se queda en el mundo.",
            "The chosen save is copied: the original doesn't change and what you play in co-op stays in the world."), 34);
        AddSpace(page, 10);
        _saveList = new GameObject("Saves", typeof(RectTransform), typeof(VerticalLayoutGroup));
        _saveList.transform.SetParent(page.transform, false);
        var layout = _saveList.GetComponent<VerticalLayoutGroup>();
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        _saveStatus = AddText(page, string.Empty, 32);
    }

    /// <summary>Las 4 ranuras del juego, cada una con su botón (las vacías o perdidas en Alma de Acero no se ofrecen).</summary>
    private void RefreshSaves() {
        foreach (Transform child in _saveList.transform) {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }

        _saveStatus.text = Lang.T("Leyendo las partidas…", "Reading the save files…");
        var pending = 4;
        for (var slot = 1; slot <= 4; slot++) {
            var number = slot;
            WorldStore.ReadSlot(slot, data => {
                AddSaveButton(number, data);
                if (--pending == 0) {
                    _saveStatus.text = _saveList.transform.childCount == 0
                        ? Lang.T("No hay partidas que copiar.", "There are no save files to copy.")
                        : string.Empty;
                    SetFirst(FromSavePage, null);
                }
            });
        }
    }

    private void AddSaveButton(int slot, SaveGameData data) {
        var pd = data?.playerData;
        if (pd == null || pd.permadeathMode == 2) {
            return;
        }

        var mode = pd.bossRushMode ? Lang.T("  ·  Buscador de Dioses", "  ·  Godseeker")
            : pd.permadeathMode == 1 ? Lang.T("  ·  Alma de Acero", "  ·  Steel Soul")
            : string.Empty;
        var label = Lang.F("Partida {0}", "Save {0}", slot) +
                    $"  ·  {FormatTime(pd.playTime)}  ·  {AreaName(pd.mapZone.ToString())}{mode}";
        var button = AddButton(_saveList, label, () => {
            var name = _newWorldName.text.Trim().Length > 0 ? _newWorldName.text : Lang.F("Partida {0}", "Save {0}", slot);
            var world = WorldStore.CreateFromSave(name, data, slot);
            if (world == null) {
                ShowPage(HostPage);
                return;
            }

            _newWorldName.text = string.Empty;
            UIManager.instance.StartCoroutine(HostRoutine(world));
        }, 38, 1080);
        button.transform.SetSiblingIndex(Mathf.Min(slot - 1, _saveList.transform.childCount - 1));
    }

    /// <summary>Modo elegido para el mundo nuevo y su explicación bajo el selector.</summary>
    private CoopWorldMode _newWorldMode;

    private Text _modeHelp;

    private static string[] ModeNames() => new[] {
        Lang.T("Clásico", "Classic"), Lang.T("Alma de Acero", "Steel Soul"), Lang.T("Buscador de Dioses", "Godseeker")
    };

    private static string ModeHelp(CoopWorldMode mode) => mode switch {
        CoopWorldMode.SteelSoul => Lang.T("Quien cae se puede levantar; si caen todos a la vez, el mundo se pierde.",
            "Downed players can be revived; if everyone goes down at once, the world is lost."),
        CoopWorldMode.Godseeker => Lang.T("Solo Dios Hogar, con todo el equipo desde el principio.",
            "Only Godhome, with all the gear from the start."),
        _ => Lang.T("La partida normal.", "The normal game.")
    };

    /// <summary>Lo que se ve del modo en la lista de mundos.</summary>
    private static string ModeLabel(CoopWorldInfo world) => world.Lost ? Lang.T("  ·  perdido", "  ·  lost")
        : world.Mode switch {
            CoopWorldMode.SteelSoul => Lang.T("  ·  Alma de Acero", "  ·  Steel Soul"),
            CoopWorldMode.Godseeker => Lang.T("  ·  Buscador de Dioses", "  ·  Godseeker"),
            _ => string.Empty
        };

    /// <summary>Si el mundo llegó como copia del de un anfitrión (ver <see cref="WorldSync"/>): de quién.</summary>
    private static string CopyLabel(CoopWorldInfo world) => string.IsNullOrEmpty(world.CopyFrom)
        ? string.Empty
        : "  ·  " + Lang.F("Copia de {0}", "Copy of {0}", world.CopyFrom);

    private void RefreshWorlds() {
        foreach (Transform child in _worldList.transform) {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }

        var all = WorldStore.List();
        var worlds = all.Where(GameBuild.CanOpen).ToList();
        foreach (var world in worlds) {
            var label = (world.IsNew
                ? Lang.F("{0}  ·  nuevo", "{0}  ·  new", world.Name)
                : $"{world.Name}  ·  {FormatTime(world.PlayTime)}  ·  {AreaName(world.Area)}") + ModeLabel(world) + CopyLabel(world);
            var target = world;
            var row = AddRow(_worldList, world.Name, 84, 10);
            var host = AddButton(row, label, () => UIManager.instance.StartCoroutine(HostRoutine(target)), 40, 1080);
            ShrinkToWidth(host, 1080);
            // Un mundo de Alma de Acero perdido ya no se juega: solo se puede borrar.
            host.interactable = !world.Lost;
            // Las copias de seguridad: ver quién hay en cada una y restaurar el mundo o un personaje
            var backups = AddButton(row, Lang.T("Copias", "Backups"), () => OpenBackups(target), 32, 180);
            backups.interactable = !world.IsNew;
            AddButton(row, Lang.T("Borrar", "Delete"), () => {
                _pendingDelete = target;
                _deleteQuestion.text = Lang.F("¿Borrar el mundo «{0}»?", "Delete the world \"{0}\"?", target.Name);
                ShowPage(DeletePage);
            }, 32, 180);
        }

        if (worlds.Count == 0) {
            AddText(_worldList, Lang.T("Aún no tienes mundos coop.", "You don't have any coop worlds yet."), 36);
        }

        // Los de otra versión del juego aquí no se abren (ver GameBuild): se dice cuáles son, para que nadie los dé por perdidos
        foreach (var others in all.Where(w => !GameBuild.CanOpen(w)).GroupBy(GameBuild.Of)) {
            var note = AddText(_worldList, Lang.F("Mundos de Hollow Knight {0}: {1}. Ábrelos con esa versión del juego.",
                "Worlds from Hollow Knight {0}: {1}. Open them with that game version.", others.Key,
                string.Join(", ", others.Select(w => w.Name))), 30);
            note.alignment = TextAnchor.MiddleCenter;
        }

        var full = worlds.Count >= WorldStore.MaxWorlds;
        _newWorldButton.gameObject.SetActive(!full);
        _limitText.gameObject.SetActive(full);
        SetFirst(HostPage, null);
    }

    // =====================================================================================================
    // Acciones
    // =====================================================================================================

    private bool TryPort(out int port) => int.TryParse(_port.text, out port) && port is > 0 and < 65536;

    private IEnumerator HostRoutine(CoopWorldInfo world) {
        if (Busy) {
            yield break;
        }

        SaveFields();
        if (!TryPort(out var port)) {
            _hostStatus.text = Lang.T("El puerto no es válido", "The port is not valid");
            yield break;
        }

        if (!CoopSaves.CanStart) {
            _hostStatus.text = Lang.T("Vuelve al menú principal para abrir un mundo coop", "Go back to the main menu to open a coop world");
            yield break;
        }

        // Se abre la sala de espera: el mundo se carga cuando el host pulsa «Empezar» (ver StartRoomRoutine)
        var runner = MultiplayerRunner.Instance;
        if (!runner.OpenRoom(world, _name.text, port)) {
            _hostStatus.text = runner.StatusMessage;
            ShowPage(HostPage);
            yield break;
        }

        EnterRoom(asHost: true);
    }

    /// <summary>Abre en el explorador la carpeta de los mundos coop (la crea si aún no existe).</summary>
    private static void OpenWorldsFolder() {
        try {
            System.IO.Directory.CreateDirectory(WorldStore.Root);
            Application.OpenURL(new Uri(WorldStore.Root).AbsoluteUri);
        } catch (Exception e) {
            Log.Warn($"No se pudo abrir la carpeta de los mundos ({WorldStore.Root}): {e.Message}");
        }
    }

    private void Join() {
        SaveFields();
        if (!CoopSaves.CanStart) {
            _joinStatus.text = Lang.T("Únete desde el menú principal", "Join from the main menu");
            return;
        }

        if (!TryPort(out var port)) {
            _joinStatus.text = Lang.T("El puerto no es válido", "The port is not valid");
            return;
        }

        MultiplayerRunner.Instance.Join(_address.text, port, _code.text, _name.text);
    }

    /// <summary>
    /// Rellena la dirección, el puerto y el código con lo copiado (p. ej. "203.0.113.7:26950 ABCD-EFGH" del chat): basta
    /// con uno de ellos, y lo que no venga se deja como estaba.
    /// </summary>
    private void PasteInvite() {
        var clipboard = GUIUtility.systemCopyBuffer;
        if (!TryParseInvite(clipboard, out var address, out var port, out var code)) {
            _joinStatus.text = Lang.T("No hay una dirección ni un código copiados", "No address or code copied");
            return;
        }

        if (address != null) {
            _address.text = address;
        }

        if (port is { } value) {
            _port.text = value.ToString();
        }

        if (code != null) {
            _code.text = MultiplayerRunner.FormatCode(code);
        }

        SaveFields();
        _joinStatus.text = code != null && address != null
            ? Lang.T("Dirección y código pegados", "Address and code pasted")
            : code != null
                ? Lang.T("Código pegado", "Code pasted")
                : Lang.T("Dirección pegada", "Address pasted");
        var pasted = new[] { address != null ? "dirección" : null, port != null ? "puerto" : null, code != null ? "código" : null };
        Log.Info($"Pegado del portapapeles: {string.Join(", ", pasted.Where(p => p != null))}");
    }

    /// <summary>
    /// Saca de un texto la dirección del host (con su puerto si lo lleva: "host:puerto" o "[IPv6]:puerto") y el código de
    /// la partida. Cada palabra cuenta como código si tiene su formato y no parece una dirección.
    /// </summary>
    internal static bool TryParseInvite(string text, out string address, out int? port, out string code) {
        address = null;
        port = null;
        code = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 512) {
            return false;
        }

        foreach (var raw in text.Split(new[] { ' ', '\t', '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) {
            var token = raw.Trim();
            var looksLikeAddress = token.IndexOf('.') >= 0 || token.IndexOf(':') >= 0 ||
                                   token.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            var normalized = Net.Crypto.RoomCode.Normalize(token);
            if (!looksLikeAddress && code == null && Net.Crypto.RoomCode.IsValid(normalized)) {
                code = normalized;
                continue;
            }

            if (!looksLikeAddress || address != null) {
                continue;
            }

            var host = token;
            var portText = (string) null;
            if (token.StartsWith("[", StringComparison.Ordinal)) {
                // IPv6 con puerto: [::1]:26950
                var close = token.IndexOf(']');
                if (close > 1) {
                    host = token.Substring(1, close - 1);
                    if (close + 1 < token.Length && token[close + 1] == ':') {
                        portText = token.Substring(close + 2);
                    }
                }
            } else if (token.IndexOf(':') == token.LastIndexOf(':') && token.IndexOf(':') > 0) {
                // host:puerto (con varios ":" es una IPv6 sin puerto)
                var colon = token.IndexOf(':');
                host = token.Substring(0, colon);
                portText = token.Substring(colon + 1);
            }

            if (host.Length == 0 || host.Length > 64) {
                continue;
            }

            address = host;
            if (portText != null && int.TryParse(portText, out var value) && value is > 0 and < 65536) {
                port = value;
            }
        }

        return address != null || code != null;
    }

    private void Update() {
        FollowLanguage();
        if (CurrentPage == JoinPage && _joinStatus != null && MultiplayerRunner.Instance != null) {
            var runner = MultiplayerRunner.Instance;
            var status = runner.Session is { IsActive: true } && runner.World.JoinStatus.Length > 0
                ? runner.World.JoinStatus
                : runner.StatusMessage;
            if (_joinStatus.text != status) {
                _joinStatus.text = status;
            }

            // Conectado y con la sala del host: se pasa a verla (también si la partida ya empezó, con «ya empezó»)
            if (!Busy && runner.Session is { IsHost: false } && runner.Room.InRoom && runner.Room.HasView) {
                EnterRoom(asHost: false);
            }
        } else if (CurrentPage == RoomPage && !Busy && Time.unscaledTime >= _nextRoomRefresh) {
            _nextRoomRefresh = Time.unscaledTime + 0.25f;
            // Con el mundo del host ya cargándose no se toca nada: el menú se va solo
            if (CoopSaves.ActiveWorld == null) {
                RefreshRoom();
            }
        }
    }

    private void SaveFields() {
        var settings = HKMultiplayerMod.Settings;
        if (!string.IsNullOrWhiteSpace(_name.text)) {
            settings.PlayerName = _name.text.Trim();
        }

        settings.LastAddress = _address.text.Trim();
        if (TryPort(out var port)) {
            settings.Port = port;
        }

        HKMultiplayerMod.SaveSettings();
    }

    // =====================================================================================================
    // Textos
    // =====================================================================================================

    private static IEnumerator FadeSprite(SpriteRenderer sprite, float target) {
        if (sprite == null) {
            yield break;
        }

        var color = sprite.color;
        var start = color.a;
        for (var t = 0f; t < 1f; t += Time.unscaledDeltaTime * 3.2f) {
            color.a = Mathf.Lerp(start, target, t);
            sprite.color = color;
            yield return null;
        }

        color.a = target;
        sprite.color = color;
    }

    private static string FormatTime(float seconds) {
        var minutes = (int) (seconds / 60);
        return minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{minutes} min";
    }

    /// <summary>Nombre de la zona en el idioma del juego si existe, si no el interno.</summary>
    public static string AreaName(string mapZone) {
        if (string.IsNullOrEmpty(mapZone)) {
            return "-";
        }

        try {
            var localized = Language.Language.Get(mapZone, "Map Zones");
            return string.IsNullOrEmpty(localized) || localized.StartsWith("#!#") ? mapZone : localized;
        } catch (Exception) {
            return mapZone;
        }
    }

    /// <summary>Abre el menú.</summary>
    public void TestOpen() => Open();}
