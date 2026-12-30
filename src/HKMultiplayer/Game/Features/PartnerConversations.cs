using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Lo que un compañero lee al hablar con un personaje (el cuadro de diálogo normal del juego) lo leen también los demás de
/// su sala, en un panel tipo subtítulo abajo de la pantalla. No bloquea nada: pueden moverse y jugar mientras tanto, y nadie
/// se pierde la historia aunque no sea quien habla.
/// <para>
/// El cuadro <c>DialogueBox</c> solo se abre en el PC de quien habla, así que cada página que muestra se envía a la sala con
/// la hoja y la clave del texto y el número de página (el texto no viaja: cada PC lo saca de su propio idioma, y solo si la
/// clave existe en el juego). Al acabar la conversación se envía la página 0, que significa «fin». El panel también se
/// oculta al cambiar de sala o si pasan unos segundos sin página nueva, por si el fin se pierde.
/// </para>
/// <para>
/// Quien la vio cuenta como si la hubiera oído: lo que el juego apunta de esa conversación en quien habla (por dónde va
/// con ese personaje: <see cref="World.CharacterData.HeardByWatchers"/>) se envía a la sala y se pone en los que vieron
/// sus páginas, para que el personaje no se la repita. Las elecciones de cada uno y lo que comenta de algo propio de quien
/// habla no pasan. Quien no estaba la oye entera cuando le hable.
/// </para>
/// </summary>
internal sealed class PartnerConversations {
    /// <summary>Una página de conversación de un compañero (→ la sala): hoja, clave, página y total; página 0 = fin.</summary>
    public const MessageType PartnerConversationPage = (MessageType) 132;

    /// <summary>Un campo de conversación que cambió en quien habla (→ la sala): campo y valor nuevo.</summary>
    public const MessageType ConversationHeard = (MessageType) 133;

    /// <summary>Cada cuánto se mira si cambió algún campo de conversación del jugador local.</summary>
    private const float DialogueCheckInterval = 0.25f;

    /// <summary>
    /// Segundos antes de abrirse o después de cerrarse la conversación en los que un cambio cuenta como de ella: el juego
    /// suele apuntarlo justo antes de subir el cuadro o justo al bajarlo.
    /// </summary>
    private const float HeardWindow = 3f;

    private const int MaxDialogueValue = 1000;

    /// <summary>Segundos sin página nueva tras los que el panel se oculta solo.</summary>
    private const float IdleTimeout = 12f;

    private const int MaxPage = 60;

    private static readonly Regex PageSplit = new("<page>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LineBreak = new("<br\\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AnyTag = new("<[^>]*>", RegexOptions.Compiled);

    /// <summary>Hoja y clave de la conversación que tiene cada cuadro de diálogo de este PC.</summary>
    private static readonly Dictionary<DialogueBox, (string Sheet, string Key)> Conversations = new();

    private static bool _hooked;
    private static PartnerConversations _active;
    private static FieldInfo _textMeshField;
    private static PropertyInfo _textInfoProperty;
    private static FieldInfo _pageCountField;

    private readonly MessageHandler _onPage;
    private readonly MessageHandler _onHeard;
    private static readonly Dictionary<string, FieldInfo> DialogueFieldInfos = new();
    private readonly Dictionary<string, int> _dialogueSnapshot = new();
    private PlayerData _snapshotOwner;
    private float _nextDialogueCheck;

    /// <summary>Cuándo se cerró la última conversación local (para los cambios que el juego apunta al bajar el cuadro).</summary>
    private float _localClosedAt = -100f;

    /// <summary>Cambios propios fuera de una conversación: se envían si se abre una enseguida.</summary>
    private readonly List<(string Field, int Value, float At)> _unsent = new();

    /// <summary>Cuándo se vio la última página de cada compañero.</summary>
    private readonly Dictionary<ushort, float> _lastPageFrom = new();

    /// <summary>Campos oídos que llegaron antes que la primera página vista de ese compañero.</summary>
    private readonly List<(ushort From, string Field, int Value, float At)> _unapplied = new();
    private GameSession _session;

    /// <summary>El jugador local tiene un cuadro de diálogo propio abierto: el panel de un compañero no se muestra.</summary>
    private bool _localOpen;

    private DialogueBox _sentBox;
    private int _lastSentPage;
    private bool _panelShown;
    private string _panelScene;
    private float _panelAt;

    /// <summary>Sala en la que subió el cuadro de diálogo local que sigue arriba (null si no hay ninguno).</summary>
    private string _boxScene;

    /// <summary>Sala que se vio en el último frame y desde cuándo, para dejar que la sala nueva arranque antes de mirar.</summary>
    private string _seenScene;

    private float _seenSceneSince;
    private float _nextBoxCheck;
    private PlayMakerFSM[] _boxFsms;

    /// <summary>FSM de los cuadros del juego (en <c>DialogueManager</c>) y el evento que baja cada uno.</summary>
    private static readonly (string Fsm, string DownEvent)[] BoxFsms = {
        ("Box Open", "BOX DOWN"), ("Box Open YN", "BOX DOWN YN"), ("Box Open Dream", "BOX DOWN DREAM")
    };

    /// <summary>Segundos que la sala nueva lleva cargada antes de dar por perdido un cuadro que venía de otra.</summary>
    private const float StrandedBoxDelay = 1.5f;

    static PartnerConversations() {
        MessageRoutes.Register(PartnerConversationPage, Route.SameScene, ReliableChannel.Social);
        MessageRoutes.Register(ConversationHeard, Route.SameScene, ReliableChannel.Social);
    }

    public PartnerConversations() {
        _onPage = OnPage;
        _onHeard = OnHeard;
    }

    public int Sent { get; private set; }
    public int Shown { get; private set; }

    public void Attach(GameSession session) {
        _session = session;
        _active = this;
        session.On(PartnerConversationPage, _onPage);
        session.On(ConversationHeard, _onHeard);
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.DialogueBox.SetConversation += (orig, self, convName, sheetName) => {
            orig(self, convName, sheetName);
            if (_active != null) {
                Conversations[self] = (sheetName, convName);
                _active._boxScene = GameManager.instance != null ? GameManager.instance.sceneName : null;
                _active._localOpen = true;
                _active.HidePanel();
                _active.SendUnsent();
            }
        };
        On.DialogueBox.ShowPage += (orig, self, pageNum) => {
            // Una página fuera de rango hace que el juego dé por acabada la conversación
            var count = _active != null ? PageCount(self) : 0;
            var outOfRange = count > 0 && (pageNum < 1 || pageNum > count);
            orig(self, pageNum);
            if (_active == null) {
                return;
            }

            if (outOfRange) {
                _active.SendEnd(self);
            } else {
                _active.SendPage(self, pageNum);
            }
        };
        On.DialogueBox.HideText += (orig, self) => {
            orig(self);
            _active?.SendEnd(self);
        };
    }

    public void Detach() {
        _session?.On(PartnerConversationPage, null);
        _session?.On(ConversationHeard, null);
        _session = null;
        _snapshotOwner = null;
        _dialogueSnapshot.Clear();
        _unsent.Clear();
        _unapplied.Clear();
        _lastPageFrom.Clear();
        if (_active == this) {
            _active = null;
        }

        Conversations.Clear();
        _localOpen = false;
        _sentBox = null;
        _lastSentPage = 0;
        HidePanel();
    }

    /// <summary>Cada frame: oculta el panel al cambiar de sala o si el compañero lleva rato sin página nueva.</summary>
    public void Update(string scene) {
        UpdateHeard(scene);
        CloseStrandedBoxes(scene);
        if (!_panelShown) {
            return;
        }

        if (scene != _panelScene || Time.unscaledTime - _panelAt > IdleTimeout) {
            HidePanel();
        }
    }

    /// <summary>Envía a la sala la página que acaba de mostrar un cuadro de diálogo de este PC.</summary>
    private void SendPage(DialogueBox box, int page) {
        if (_session == null || !_session.CanSend || page < 1 || page > MaxPage ||
            !Conversations.TryGetValue(box, out var conversation)) {
            return;
        }

        var scene = GameManager.instance != null ? GameManager.instance.sceneName : "";
        if (string.IsNullOrEmpty(scene) || string.IsNullOrEmpty(conversation.Sheet) || string.IsNullOrEmpty(conversation.Key)) {
            return;
        }

        // La misma página dos veces seguidas no se reenvía
        if (_sentBox == box && _lastSentPage == page) {
            return;
        }

        _localOpen = true;
        _sentBox = box;
        _lastSentPage = page;
        Write(scene, conversation.Sheet, conversation.Key, page, Math.Max(PageCount(box), page));
        Sent++;
        Log.Info($"Página de conversación enviada a la sala: {conversation.Sheet}/{conversation.Key} página {page}");
    }

    /// <summary>Envía el fin de la conversación, solo si de ese cuadro se había enviado alguna página.</summary>
    private void SendEnd(DialogueBox box) {
        if (_sentBox != box) {
            // Otro cuadro (o ninguno) no cambia la conversación en curso; si no había ninguna, el flag queda limpio
            if (_sentBox == null) {
                _localOpen = false;
            }

            return;
        }

        _sentBox = null;
        _lastSentPage = 0;
        _localOpen = false;
        _localClosedAt = Time.unscaledTime;
        var scene = GameManager.instance != null ? GameManager.instance.sceneName : "";
        if (_session != null && _session.CanSend && !string.IsNullOrEmpty(scene)) {
            Write(scene, "", "", 0, 0);
            Log.Info("Fin de la conversación enviado a la sala");
        }
    }

    private void Write(string scene, string sheet, string key, int page, int total) {
        var writer = _session.Begin(PartnerConversationPage);
        writer.WriteString(scene);
        writer.WriteString(sheet);
        writer.WriteString(key);
        writer.WriteByte((byte) page);
        writer.WriteByte((byte) Math.Min(total, MaxPage));
        _session.End();
    }

    private void OnPage(SessionPlayer from, PacketReader reader) {
        var scene = reader.ReadString(128);
        var sheet = reader.ReadString(64);
        var key = reader.ReadString(128);
        int page = reader.ReadByte();
        reader.ReadByte();
        var gm = GameManager.instance;
        if (from.IsLocal || gm == null || gm.sceneName != scene || page > MaxPage) {
            return;
        }

        if (page == 0) {
            HidePanel();
            return;
        }

        if (_localOpen || !TeamCherry.Localization.Language.Has(key, sheet)) {
            return;
        }

        var text = PageText(TeamCherry.Localization.Language.Get(key, sheet), page);
        if (text.Length == 0) {
            return;
        }

        ConversationSubtitle.Show(from.Name, text);
        _panelShown = true;
        _panelScene = scene;
        _panelAt = Time.unscaledTime;
        _lastPageFrom[from.Id] = _panelAt;
        ApplyUnapplied(from);
        Shown++;
        Log.Info($"Conversación de {from.Name}: {sheet}/{key} página {page}");
    }

    // =====================================================================================================
    // Cuadro que quedó arriba al cambiar de sala
    // =====================================================================================================

    /// <summary>
    /// Si el mod lleva a este jugador a otra sala a mitad de una conversación (ir con el anfitrión, entrar juntos a un sueño
    /// o a un Panteón), el personaje con quien hablaba desaparece con su sala sin bajar el cuadro: el marco se queda
    /// arriba vacío y el HUD fuera, porque solo vuelve cuando el cuadro baja. Un rato después de llegar, si sigue arriba
    /// un cuadro que subió en otra sala, se cierra como lo haría el juego y se devuelven el HUD, la pausa y el control.
    /// </summary>
    private void CloseStrandedBoxes(string scene) {
        var now = Time.unscaledTime;
        if (scene != _seenScene) {
            _seenScene = scene;
            _seenSceneSince = now;
        }

        var gm = GameManager.instance;
        if (now < _nextBoxCheck || gm == null || gm.IsInSceneTransition || now - _seenSceneSince < StrandedBoxDelay) {
            return;
        }

        _nextBoxCheck = now + DialogueCheckInterval;
        var fsms = BoxFsmsOf();
        if (fsms == null) {
            return;
        }

        var anyUp = false;
        for (var i = 0; i < fsms.Length; i++) {
            anyUp |= fsms[i] != null && fsms[i].ActiveStateName == "Box Up";
        }

        if (!anyUp) {
            _boxScene = null;
            return;
        }

        // Un cuadro que subió sin pasar por SetConversation se da por subido aquí
        _boxScene ??= scene;
        if (_boxScene == scene) {
            return;
        }

        Log.Warn($"Cuadro de diálogo abierto en {_boxScene} seguía arriba en {scene}: se cierra y vuelve el HUD");
        CloseBoxes(fsms, _session);
    }

    /// <summary>
    /// "Desatascar" del panel: si queda arriba un cuadro del juego (de diálogo, de sí/no o de sueño), se cierra como en
    /// <see cref="CloseStrandedBoxes"/>, con el HUD, la pausa y el control de vuelta. Para un cuadro que se queda pegado
    /// sin que nada lo baje (como el sí/no vacío del peaje de un compañero, arreglado en la 0.53.1): antes solo se salía
    /// reiniciando el juego. Devuelve si había alguno.
    /// </summary>
    public static bool CloseOpenBoxes() {
        var fsms = _active != null ? _active.BoxFsmsOf() : FindBoxFsms();
        if (fsms == null) {
            return false;
        }

        // También la pregunta del sí/no sin su marco (con la 0.53.0 se reprodujo así: el texto, el precio y Sí/No quedaban
        // en pantalla con "Box Open YN" abajo)
        var anyUp = YesNoOpen(YesNoPageControl());
        for (var i = 0; i < fsms.Length; i++) {
            anyUp |= fsms[i] != null && fsms[i].ActiveStateName == "Box Up";
        }

        if (!anyUp) {
            return false;
        }

        Log.Info("Desatascar: había un cuadro de diálogo arriba; se cierra y vuelven el HUD, la pausa y el control");
        // Primero el personaje de la charla cortada: si no, quedaba sin volver a hablar y con su nombre en pantalla
        LocalConversation.ReleaseTalkingNpcs();
        CloseBoxes(fsms, _active?._session);
        return true;
    }

    /// <summary>Baja los cuadros que están arriba, borra su texto y devuelve el HUD, la pausa y el control.</summary>
    private static void CloseBoxes(PlayMakerFSM[] fsms, GameSession session) {
        if (_active != null) {
            _active._boxScene = null;
        }

        foreach (var box in new List<DialogueBox>(Conversations.Keys)) {
            if (box != null) {
                box.HideText();
            }
        }

        var dialogueText = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("DialogueText")?.Value;
        var pageControl = dialogueText != null ? PlayMakerFSM.FindFsmOnGameObject(dialogueText, "Dialogue Page Control") : null;
        if (pageControl != null) {
            pageControl.SendEvent("CONVO CANCEL");
        }

        // La pregunta del sí/no se cierra como cuando golpean al caballero mientras está abierta (su "Hero Damaged": borra
        // el texto y apaga el precio y los botones de Sí/No)
        var yesNo = YesNoPageControl();
        if (YesNoOpen(yesNo)) {
            yesNo.SendEvent("HERO DAMAGED");
        }

        for (var i = 0; i < fsms.Length; i++) {
            if (fsms[i] != null && fsms[i].ActiveStateName == "Box Up") {
                fsms[i].SendEvent(BoxFsms[i].DownEvent);
            }
        }

        GiveControlBack(session);
    }

    /// <summary>Devuelve la pausa y el control al caballero (si no está caído).</summary>
    internal static void GiveControlBack(GameSession session) {
        if (PlayerData.instance != null) {
            PlayerData.instance.disablePause = false;
        }

        var hero = Knight.Instance;
        if (hero != null && hero.controlReqlinquished && (session == null || !PartyState.IsDown(session.LocalId))) {
            hero.RegainControl();
            hero.StartAnimationControl();
        }
    }

    /// <summary>"Dialogue Page Control" del texto del sí/no (<c>DialogueManager/Text YN</c>).</summary>
    internal static PlayMakerFSM YesNoPageControl() {
        var text = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("DialogueTextYN")?.Value;
        return text != null ? PlayMakerFSM.FindFsmOnGameObject(text, "Dialogue Page Control") : null;
    }

    /// <summary>Si la pregunta del sí/no está en pantalla: su control salió del reposo ("Idle", o "Init" al empezar).</summary>
    internal static bool YesNoOpen(PlayMakerFSM pageControl) =>
        pageControl != null && pageControl.ActiveStateName is not ("Idle" or "Init" or "" or null);

    private PlayMakerFSM[] BoxFsmsOf() {
        if (_boxFsms != null && _boxFsms[0] != null) {
            return _boxFsms;
        }

        _boxFsms = FindBoxFsms();
        return _boxFsms;
    }

    private static PlayMakerFSM[] FindBoxFsms() {
        var dialogueManager = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("DialogueManager")?.Value;
        if (dialogueManager == null) {
            return null;
        }

        var fsms = new PlayMakerFSM[BoxFsms.Length];
        for (var i = 0; i < BoxFsms.Length; i++) {
            fsms[i] = PlayMakerFSM.FindFsmOnGameObject(dialogueManager, BoxFsms[i].Fsm);
        }

        return fsms;
    }

    // =====================================================================================================
    // Conversación oída por quien la vio
    // =====================================================================================================

    /// <summary>
    /// Cada frame: los campos de conversación propios que cambian durante una conversación (o justo antes o después) se
    /// envían a la sala; lo oído de un compañero que llegó antes que su primera página caduca a los pocos segundos.
    /// </summary>
    private void UpdateHeard(string scene) {
        var playerData = PlayerData.instance;
        if (_session == null || playerData == null) {
            return;
        }

        var now = Time.unscaledTime;
        // A mano y no con RemoveAll: su lambda captura `now` y creaba memoria nueva en cada frame
        for (var i = _unapplied.Count - 1; i >= 0; i--) {
            if (now - _unapplied[i].At > HeardWindow * 2f) {
                _unapplied.RemoveAt(i);
            }
        }

        for (var i = _unsent.Count - 1; i >= 0; i--) {
            if (now - _unsent[i].At > HeardWindow) {
                _unsent.RemoveAt(i);
            }
        }
        if (playerData != _snapshotOwner) {
            // Partida recién cargada: lo que hay es la referencia, no un cambio
            _snapshotOwner = playerData;
            _dialogueSnapshot.Clear();
            _unsent.Clear();
            foreach (var name in World.CharacterData.HeardByWatchers) {
                _dialogueSnapshot[name] = ReadDialogue(playerData, name);
            }

            return;
        }

        if (now < _nextDialogueCheck) {
            return;
        }

        _nextDialogueCheck = now + DialogueCheckInterval;
        foreach (var name in World.CharacterData.HeardByWatchers) {
            var value = ReadDialogue(playerData, name);
            if (!_dialogueSnapshot.TryGetValue(name, out var before) || before == value) {
                _dialogueSnapshot[name] = value;
                continue;
            }

            _dialogueSnapshot[name] = value;
            if (_localOpen || now - _localClosedAt <= HeardWindow) {
                SendHeard(scene, name, value);
            } else {
                _unsent.Add((name, value, now));
            }
        }
    }

    /// <summary>Al abrirse una conversación local: lo que el juego apuntó justo antes también es de ella.</summary>
    private void SendUnsent() {
        var scene = GameManager.instance != null ? GameManager.instance.sceneName : "";
        foreach (var entry in _unsent) {
            SendHeard(scene, entry.Field, entry.Value);
        }

        _unsent.Clear();
    }

    private void SendHeard(string scene, string field, int value) {
        if (_session == null || !_session.CanSend || string.IsNullOrEmpty(scene)) {
            return;
        }

        var writer = _session.Begin(ConversationHeard);
        writer.WriteString(scene);
        writer.WriteString(field);
        writer.WriteInt(value);
        _session.End();
        Log.Info($"Conversación oída por la sala: {field}={value}");
    }

    private void OnHeard(SessionPlayer from, PacketReader reader) {
        var scene = reader.ReadString(128);
        var field = reader.ReadString(64);
        var value = reader.ReadInt();
        var gm = GameManager.instance;
        if (from.IsLocal || gm == null || gm.sceneName != scene || value < 0 || value > MaxDialogueValue ||
            !World.CharacterData.HeardByWatchers.Contains(field)) {
            return;
        }

        // Solo quien vio sus páginas la oyó; si este campo llega antes que la primera página, espera un momento
        var now = Time.unscaledTime;
        if (_lastPageFrom.TryGetValue(from.Id, out var seenAt) && now - seenAt <= IdleTimeout) {
            ApplyHeard(from, field, value);
        } else {
            _unapplied.Add((from.Id, field, value, now));
        }
    }

    private void ApplyUnapplied(SessionPlayer from) {
        for (var i = _unapplied.Count - 1; i >= 0; i--) {
            if (_unapplied[i].From == from.Id) {
                ApplyHeard(from, _unapplied[i].Field, _unapplied[i].Value);
                _unapplied.RemoveAt(i);
            }
        }
    }

    /// <summary>Pone lo oído solo si adelanta (un sí, o un contador mayor): nunca hace volver atrás una conversación.</summary>
    private void ApplyHeard(SessionPlayer from, string field, int value) {
        var playerData = PlayerData.instance;
        var info = FieldOf(field);
        if (playerData == null || info == null) {
            return;
        }

        var current = ReadDialogue(playerData, field);
        if (value <= current) {
            return;
        }

        if (info.FieldType == typeof(bool)) {
            info.SetValue(playerData, value != 0);
        } else if (info.FieldType == typeof(int)) {
            info.SetValue(playerData, value);
        } else {
            return;
        }

        _dialogueSnapshot[field] = value;
        Log.Info($"Conversación de {from.Name} oída aquí: {field} {current} → {value}");
    }

    private static int ReadDialogue(PlayerData playerData, string field) =>
        FieldOf(field)?.GetValue(playerData) switch {
            bool flag => flag ? 1 : 0,
            int number => number,
            _ => 0
        };

    private static FieldInfo FieldOf(string field) {
        if (!DialogueFieldInfos.TryGetValue(field, out var info)) {
            info = typeof(PlayerData).GetField(field, BindingFlags.Public | BindingFlags.Instance);
            DialogueFieldInfos[field] = info;
        }

        return info;
    }

    private void HidePanel() {
        if (_panelShown) {
            _panelShown = false;
            ConversationSubtitle.Hide();
        }
    }

    /// <summary>La página pedida (desde 1, acotada) del texto, sin etiquetas: <c>&lt;br&gt;</c> pasa a salto de línea.</summary>
    internal static string PageText(string full, int page) {
        var pages = PageSplit.Split(full ?? "");
        var chosen = pages[Math.Max(1, Math.Min(page, pages.Length)) - 1];
        chosen = LineBreak.Replace(chosen, "\n");
        return AnyTag.Replace(chosen, "").Trim();
    }

    /// <summary>
    /// Número de páginas que ve el juego en un cuadro. Su <c>TextMeshPro</c> es privado, así que se lee por reflexión (sin
    /// referenciar TMPro). 0 si no se sabe.
    /// </summary>
    private static int PageCount(DialogueBox box) {
        try {
            _textMeshField ??= typeof(DialogueBox).GetField("textMesh", BindingFlags.Instance | BindingFlags.NonPublic);
            var textMesh = _textMeshField?.GetValue(box);
            if (textMesh == null) {
                return 0;
            }

            _textInfoProperty ??= textMesh.GetType().GetProperty("textInfo", BindingFlags.Instance | BindingFlags.Public);
            var info = _textInfoProperty?.GetValue(textMesh, null);
            if (info == null) {
                return 0;
            }

            _pageCountField ??= info.GetType().GetField("pageCount", BindingFlags.Instance | BindingFlags.Public);
            return _pageCountField?.GetValue(info) is int count ? count : 0;
        } catch (Exception e) {
            Log.Warn($"No se pudo leer el número de páginas del cuadro de diálogo: {e.Message}");
            return 0;
        }
    }
}
