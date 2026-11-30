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
/// </summary>
internal sealed class PartnerConversations {
    /// <summary>Una página de conversación de un compañero (→ la sala): hoja, clave, página y total; página 0 = fin.</summary>
    public const MessageType PartnerConversationPage = (MessageType) 132;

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
    private GameSession _session;

    /// <summary>El jugador local tiene un cuadro de diálogo propio abierto: el panel de un compañero no se muestra.</summary>
    private bool _localOpen;

    private DialogueBox _sentBox;
    private int _lastSentPage;
    private bool _panelShown;
    private string _panelScene;
    private float _panelAt;

    static PartnerConversations() {
        MessageRoutes.Register(PartnerConversationPage, Route.SameScene, ReliableChannel.Social);
    }

    public PartnerConversations() {
        _onPage = OnPage;
    }

    public int Sent { get; private set; }
    public int Shown { get; private set; }

    public void Attach(GameSession session) {
        _session = session;
        _active = this;
        session.On(PartnerConversationPage, _onPage);
        if (_hooked) {
            return;
        }

        _hooked = true;
        On.DialogueBox.SetConversation += (orig, self, convName, sheetName) => {
            orig(self, convName, sheetName);
            if (_active != null) {
                Conversations[self] = (sheetName, convName);
                _active._localOpen = true;
                _active.HidePanel();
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
        _session = null;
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
        Shown++;
        Log.Info($"Conversación de {from.Name}: {sheet}/{key} página {page}");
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
