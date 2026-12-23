using HKMultiplayer.Util;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using UnityEngine;
using UnityEngine.UI;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// HUD de los compañeros, con uGUI y el estilo del juego:
/// <list type="bullet">
/// <item>En la esquina superior derecha, alineado a la derecha y uno debajo de otro: su nombre con la letra del juego y
/// debajo sus máscaras (los sprites del HUD del juego, a unos 2/3 del tamaño de las propias, también las azules) con un
/// orbe de alma pequeño a su izquierda; debajo, su estado (caído, o la zona si está en otra).</item>
/// <item>Sus máscaras sobre su cabeza (más o menos la mitad que las del HUD), encima de su nombre, unos segundos cuando le
/// cambia la vida.</item>
/// <item>Flechas en el borde de la pantalla hacia los compañeros de la sala que no se ven, y hacia los cuerpos de los
/// caídos.</item>
/// </list>
/// Todo se crea al principio; cada frame solo se mueve y se enciende o apaga, y los textos se rehacen solo al cambiar.
/// </summary>
internal sealed class PartnerHud {
    /// <summary>Compañeros que caben (el máximo de jugadores menos uno mismo).</summary>
    private const int MaxPartners = Settings.GlobalSettings.MaxPlayersLimit - 1;

    private const int MaxMasks = 20;

    /// <summary>Una flecha por compañero y otra por cuerpo caído.</summary>
    private const int MaxArrows = 2 * MaxPartners;

    /// <summary>Compañeros que caben en el panel de la esquina, a tamaño normal; el resto solo cuenta en la línea «+N».</summary>
    private const int PanelSize = 3;

    /// <summary>Cada cuánto se rehace la elección de los que se muestran (salvo que entre un caído).</summary>
    private const float ReselectSeconds = 1f;

    /// <summary>Lo que se queda en el panel quien entra, aunque otro tenga menos vida, para que no parpadee.</summary>
    private const float MinStaySeconds = 3f;

    /// <summary>Marca de un candidato elegido para el panel que aún no tiene fila.</summary>
    private const int Chosen = -2;

    /// <summary>Compañeros ficticios que se pueden pedir a la vez (solo para pruebas).</summary>
    private const int MaxFakes = 8;

    /// <summary>Reales más ficticios.</summary>
    private const int MaxCandidates = MaxPartners + MaxFakes;

    /// <summary>Prioridad de cada grupo al elegir: los caídos, luego los de la sala, luego el resto; dentro, la menor vida.</summary>
    private const float SameRoomKey = 100f;

    private const float OtherRoomKey = 200f;

    /// <summary>Lo que se ven sus máscaras sobre su cabeza tras cambiarle la vida.</summary>
    private const float OverheadSeconds = 3f;

    /// <summary>Alto de las máscaras del mini-HUD (unos 2/3 de las del HUD propio, ~48 a 1080 de alto) y de las de encima.</summary>
    private const float MaskHeight = 58f;

    private const float SmallMaskHeight = 44f;

    /// <summary>Separación con el borde de la pantalla (como el HUD propio) y entre compañeros.</summary>
    private static readonly Vector2 Margin = new(64f, 52f);

    private const float SlotHeight = 118f;

    /// <summary>Zona de las salas de paso (cinemáticas del juego): no se muestra.</summary>
    private const byte NoZone = (byte) GlobalEnums.MapZone.NONE;
    private static readonly Color DimMask = new(0.35f, 0.35f, 0.4f, 0.6f);
    private static readonly Color BlueTint = new(0.45f, 0.75f, 1f, 1f);

    /// <summary>Fila de máscaras ya creada (se encienden las que hacen falta).</summary>
    private sealed class MaskRow {
        public RectTransform Root;
        public readonly Image[] Masks = new Image[MaxMasks];

        /// <summary>Alto de cada máscara; el ancho sale de la proporción del sprite.</summary>
        public float Height;

        /// <summary>Alineadas a la derecha de su raíz (mini-HUD) o centradas en ella (sobre la cabeza).</summary>
        public bool AlignRight;

        /// <summary>Ancho total de la fila dibujada.</summary>
        public float Width;

        // Lo último dibujado
        public int Health = -1;
        public int Max = -1;
        public int Blue = -1;
    }

    private sealed class Slot {
        public ushort Id;
        public RectTransform Panel;
        public Image Orb;
        public Image OrbFill;
        public Text Name;
        public Text Status;
        public MaskRow Masks;
        public string ShownName;
        public int StatusKey = -1;

        /// <summary>Idioma con el que se escribió el estado: al cambiarlo se vuelve a escribir.</summary>
        public TeamCherry.Localization.LanguageCode StatusLanguage;

        public int Soul = -1;
    }

    /// <summary>Máscaras sobre la cabeza de un compañero real: van para todos, quepan o no en el panel.</summary>
    private sealed class OverheadSlot {
        public ushort Id;
        public MaskRow Row;
    }

    /// <summary>Un compañero que opta al panel (real o ficticio), con lo que hace falta para ordenarlo.</summary>
    private sealed class Candidate {
        public ushort Id;
        public PartyState.Member Member;
        public Vitals.Entry Vitals;
        public bool Fake;
        public bool Downed;
        public bool SameRoom;

        /// <summary>Menor es antes: grupo (caídos, sala, resto) más la vida relativa.</summary>
        public float Key;

        /// <summary>Posición ya asignada durante la elección (-1 si ninguna).</summary>
        public int Pos;
    }

    private sealed class Arrow {
        public RectTransform Root;
        public RectTransform Pointer;
        public Text Label;
        public string ShownLabel;
        public bool ShownBody;
    }

    private readonly Slot[] _slots = new Slot[PanelSize];
    private readonly OverheadSlot[] _overheads = new OverheadSlot[MaxPartners];
    private readonly Arrow[] _arrows = new Arrow[MaxArrows];
    private readonly Candidate[] _candidates = new Candidate[MaxCandidates];
    private int _candidateCount;

    /// <summary>Quién ocupa cada posición del panel (0 = libre), desde cuándo, y cuántas hay ocupadas.</summary>
    private readonly ushort[] _panelIds = new ushort[PanelSize];
    private readonly float[] _panelSince = new float[PanelSize];
    private int _panelCount;

    // Lo mismo, de trabajo mientras se rehace la elección (no se crea nada por fotograma)
    private readonly ushort[] _newIds = new ushort[PanelSize];
    private readonly float[] _newSince = new float[PanelSize];
    private float _nextSelectAt;
    private int _lastCandidateCount = -1;

    private RectTransform _root;
    private Text _more;
    private int _moreShown = -1;
    private TeamCherry.Localization.LanguageCode _moreLanguage;
    private bool _visible;
    private GameSession _session;
    private PartyState _party;
    private Vitals _vitals;
    private PlayerSync _players;
    private Revive _revive;

    public PartnerHud() {
        for (var i = 0; i < MaxCandidates; i++) {
            _candidates[i] = new Candidate();
        }
    }

    public void Attach(GameSession session, PartyState party, Vitals vitals, PlayerSync players, Revive revive) {
        _session = session;
        _party = party;
        _vitals = vitals;
        _players = players;
        _revive = revive;
    }

    public void Detach() {
        _session = null;
        SetVisible(false);
    }

    private void Build() {
        _root = HudCanvas.NewGroup("Compañeros");
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.one;
        _root.offsetMin = _root.offsetMax = Vector2.zero;
        for (var i = 0; i < PanelSize; i++) {
            var slot = new Slot();
            slot.Panel = HudCanvas.NewGroup($"Compañero {i + 1}", _root);
            slot.Panel.anchorMin = slot.Panel.anchorMax = Vector2.one;
            slot.Panel.anchoredPosition = new Vector2(-Margin.x, -Margin.y - i * SlotHeight);

            slot.Name = HudCanvas.NewText("Nombre", slot.Panel, 30, TextAnchor.MiddleRight, title: true);
            slot.Name.rectTransform.pivot = new Vector2(1f, 0.5f);
            slot.Name.rectTransform.anchoredPosition = new Vector2(0f, -18f);

            slot.Masks = NewMaskRow(slot.Panel, MaskHeight, alignRight: true);
            slot.Masks.Root.anchoredPosition = new Vector2(0f, -56f);

            slot.Orb = HudCanvas.NewImage("Orbe", slot.Panel, HudCanvas.Circle, new Vector2(40f, 40f),
                new Color(0.05f, 0.05f, 0.08f, 0.8f));
            slot.OrbFill = HudCanvas.NewImage("Alma", slot.Orb.rectTransform, HudCanvas.Circle, new Vector2(34f, 34f),
                new Color(0.92f, 0.92f, 0.95f, 0.95f));
            var fillRect = slot.OrbFill.rectTransform;
            fillRect.anchorMin = fillRect.anchorMax = new Vector2(0.5f, 0.5f);
            fillRect.anchoredPosition = Vector2.zero;
            slot.OrbFill.type = Image.Type.Filled;
            slot.OrbFill.fillMethod = Image.FillMethod.Vertical;
            slot.OrbFill.fillOrigin = (int) Image.OriginVertical.Bottom;
            slot.OrbFill.fillAmount = 0f;

            slot.Status = HudCanvas.NewText("Estado", slot.Panel, 24, TextAnchor.MiddleRight);
            slot.Status.rectTransform.pivot = new Vector2(1f, 0.5f);
            slot.Status.rectTransform.anchoredPosition = new Vector2(0f, -92f);
            slot.Status.color = new Color(1f, 1f, 1f, 0.8f);

            slot.Panel.gameObject.SetActive(false);
            _slots[i] = slot;
        }

        for (var i = 0; i < MaxPartners; i++) {
            var overhead = new OverheadSlot { Row = NewMaskRow(_root, SmallMaskHeight, alignRight: false) };
            overhead.Row.Root.anchorMin = overhead.Row.Root.anchorMax = Vector2.zero;
            overhead.Row.Root.gameObject.SetActive(false);
            _overheads[i] = overhead;
        }

        // «+N» debajo de la tercera ranura, con el estilo del estado
        var moreGroup = HudCanvas.NewGroup("Más compañeros", _root);
        moreGroup.anchorMin = moreGroup.anchorMax = Vector2.one;
        moreGroup.anchoredPosition = new Vector2(-Margin.x, -Margin.y - PanelSize * SlotHeight - 22f);
        _more = HudCanvas.NewText("Más", moreGroup, 24, TextAnchor.MiddleRight);
        _more.rectTransform.pivot = new Vector2(1f, 0.5f);
        _more.rectTransform.anchoredPosition = Vector2.zero;
        _more.color = new Color(1f, 1f, 1f, 0.8f);
        _more.gameObject.SetActive(false);

        for (var i = 0; i < MaxArrows; i++) {
            var arrow = new Arrow { Root = HudCanvas.NewGroup($"Flecha {i + 1}", _root) };
            var pointer = HudCanvas.NewImage("Punta", arrow.Root, HudCanvas.Arrow, new Vector2(36f, 36f),
                new Color(1f, 1f, 1f, 0.9f));
            arrow.Pointer = pointer.rectTransform;
            arrow.Label = HudCanvas.NewText("Nombre", arrow.Root, 24, TextAnchor.MiddleCenter);
            arrow.Root.gameObject.SetActive(false);
            _arrows[i] = arrow;
        }

        _root.gameObject.SetActive(false);
    }

    private static MaskRow NewMaskRow(RectTransform parent, float height, bool alignRight) {
        var row = new MaskRow { Root = HudCanvas.NewGroup("Máscaras", parent), Height = height, AlignRight = alignRight };
        for (var i = 0; i < MaxMasks; i++) {
            var mask = HudCanvas.NewImage($"Máscara {i + 1}", row.Root, HudSprites.FullMask, new Vector2(height, height),
                Color.white);
            mask.preserveAspect = false;
            mask.gameObject.SetActive(false);
            row.Masks[i] = mask;
        }

        return row;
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

    /// <summary>Los dibujos y el panel, en frames distintos y con la pantalla en negro: al salir por primera vez se notaban.</summary>
    private bool _spritesReady;

    private void Prepare() {
        if (_root != null || _session == null || Knight.Instance == null || FrameCost.IsVisible()) {
            return;
        }

        if (!_spritesReady) {
            _spritesReady = HudSprites.TryLoad();
        } else if (HudSprites.TryLoad()) {
            Build();
        }
    }

    /// <summary>Llamar en LateUpdate, después de dibujar a los remotos.</summary>
    public void Update(string scene) {
        Prepare();
        var gm = GameManager.instance;
        var playing = _session != null && _party != null && scene.Length > 0 && gm != null && !gm.isPaused &&
                      !UI.HudCanvas.GameHudHidden() &&
                      gm.gameState == GlobalEnums.GameState.PLAYING && Knight.Instance != null;
        if (!playing) {
            SetVisible(false);
            return;
        }

        if (_root == null) {
            var step = FrameCost.Now;
            if (!HudSprites.TryLoad()) {
                return;
            }

            step = FrameCost.Step("dibujos del panel", step);
            Build();
            FrameCost.Step("montar el panel", step);
        }

        SetVisible(true);
        var settings = HostSettings.Current;
        var camera = GameCameras.instance != null ? GameCameras.instance.mainCamera : null;
        CollectCandidates(scene);
        SelectPanel(Time.unscaledTime);
        var show = settings.ShowPartnerHealth;
        for (var i = 0; i < PanelSize; i++) {
            var candidate = show && i < _panelCount ? FindCandidate(_panelIds[i]) : null;
            if (candidate != null) {
                UpdateSlot(_slots[i], candidate, scene);
            } else {
                HideSlot(_slots[i]);
            }
        }

        UpdateMore(show ? _candidateCount - _panelCount : 0);
        UpdateOverheads(scene, show, camera);
        UpdateArrows(scene, settings.ShowArrows, camera);
    }

    // ---- Quién se muestra en el panel ----

    /// <summary>
    /// Junta los compañeros (reales en el orden de la partida y luego los ficticios de las pruebas) con su grupo y su
    /// vida relativa. Reutiliza los objetos: no crea memoria.
    /// </summary>
    private void CollectCandidates(string scene) {
        var count = 0;
        foreach (var member in _party.Members) {
            if (member.Id == _session.LocalId || count >= MaxPartners) {
                continue;
            }

            var candidate = _candidates[count++];
            candidate.Fake = false;
            candidate.Member = member;
            candidate.Vitals = _vitals.Get(member.Id);
            candidate.SameRoom = member.Player?.Scene == scene;
            FillKey(candidate);
        }

        for (var i = 0; i < _fakeCount && count < MaxCandidates; i++) {
            var candidate = _candidates[count++];
            candidate.Fake = true;
            candidate.Member = _fakeMembers[i];
            candidate.Vitals = _fakeVitals[i];
            candidate.SameRoom = _fakeSameRoom[i];
            FillKey(candidate);
        }

        _candidateCount = count;
    }

    private static void FillKey(Candidate candidate) {
        candidate.Id = candidate.Member.Id;
        candidate.Downed = candidate.Member.Status == PlayerStatus.Downed;
        candidate.Pos = -1;
        // Sin vida conocida cuenta como llena; con azules se pasa de 1, y se acota para no mezclar los grupos
        var vitals = candidate.Vitals;
        var relative = vitals != null && vitals.MaxHealth > 0 ? (vitals.Health + vitals.Blue) / (float) vitals.MaxHealth : 1f;
        var group = candidate.Downed ? 0f : candidate.SameRoom ? SameRoomKey : OtherRoomKey;
        candidate.Key = group + Mathf.Min(relative, 50f);
    }

    private Candidate FindCandidate(ushort id) {
        for (var i = 0; i < _candidateCount; i++) {
            if (_candidates[i].Id == id) {
                return _candidates[i];
            }
        }

        return null;
    }

    private bool IsInPanel(ushort id) {
        for (var i = 0; i < _panelCount; i++) {
            if (_panelIds[i] == id) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Elige los (como mucho) tres que se muestran. Con tres o menos, todos y en el orden de la partida. Con más, la
    /// elección se rehace cada segundo, quien entra se queda un mínimo de tiempo, y un caído que no se muestra entra al
    /// momento (también si cambia el número de compañeros o se va uno de los mostrados).
    /// </summary>
    private void SelectPanel(float now) {
        if (_candidateCount <= PanelSize) {
            for (var i = 0; i < PanelSize; i++) {
                var id = i < _candidateCount ? _candidates[i].Id : (ushort) 0;
                if (_panelIds[i] != id) {
                    _panelIds[i] = id;
                    _panelSince[i] = now;
                }
            }

            _panelCount = _candidateCount;
            _lastCandidateCount = _candidateCount;
            return;
        }

        var reselect = now >= _nextSelectAt || _candidateCount != _lastCandidateCount || _panelCount < PanelSize;
        for (var i = 0; i < _candidateCount && !reselect; i++) {
            var candidate = _candidates[i];
            reselect = candidate.Downed && !IsInPanel(candidate.Id);
        }

        for (var i = 0; i < _panelCount && !reselect; i++) {
            reselect = FindCandidate(_panelIds[i]) == null;
        }

        if (!reselect) {
            return;
        }

        _nextSelectAt = now + ReselectSeconds;
        _lastCandidateCount = _candidateCount;

        // 1. Los que llevan poco en el panel se quedan donde están
        for (var i = 0; i < PanelSize; i++) {
            _newIds[i] = 0;
            var kept = i < _panelCount ? FindCandidate(_panelIds[i]) : null;
            if (kept != null && now - _panelSince[i] < MinStaySeconds) {
                _newIds[i] = kept.Id;
                _newSince[i] = _panelSince[i];
                kept.Pos = i;
            }
        }

        // 2. Los huecos, con los de mejor prioridad (a igualdad, el primero de la lista). Primero se eligen todos y después
        // se colocan: los que ya estaban siguen en su fila y los nuevos ocupan las que quedan, para que nadie salte de puesto
        var freeCount = 0;
        for (var i = 0; i < PanelSize; i++) {
            if (_newIds[i] == 0) {
                freeCount++;
            }
        }

        for (var n = 0; n < freeCount; n++) {
            Candidate best = null;
            for (var i = 0; i < _candidateCount; i++) {
                var candidate = _candidates[i];
                if (candidate.Pos == -1 && (best == null || candidate.Key < best.Key)) {
                    best = candidate;
                }
            }

            if (best == null) {
                break;
            }

            best.Pos = Chosen;
        }

        for (var i = 0; i < _candidateCount; i++) {
            var candidate = _candidates[i];
            var old = candidate.Pos == Chosen ? PanelIndex(candidate.Id) : -1;
            if (old >= 0 && _newIds[old] == 0) {
                Place(candidate, old, now);
            }
        }

        for (var i = 0; i < _candidateCount; i++) {
            var candidate = _candidates[i];
            if (candidate.Pos == Chosen) {
                Place(candidate, FirstFree(), now);
            }
        }

        // 3. Un caído que no entró (los que se quedaron lo ocupaban) sustituye al de menor prioridad
        for (var i = 0; i < _candidateCount; i++) {
            var downed = _candidates[i];
            if (!downed.Downed || downed.Pos >= 0) {
                continue;
            }

            Candidate worst = null;
            for (var j = 0; j < _candidateCount; j++) {
                var candidate = _candidates[j];
                if (candidate.Pos >= 0 && (worst == null || candidate.Key > worst.Key)) {
                    worst = candidate;
                }
            }

            if (worst == null || worst.Downed) {
                break;
            }

            var position = worst.Pos;
            worst.Pos = -1;
            Place(downed, position, now);
        }

        var shown = 0;
        for (var i = 0; i < PanelSize; i++) {
            _panelIds[i] = _newIds[i];
            _panelSince[i] = _newSince[i];
            if (_newIds[i] != 0) {
                shown++;
            }
        }

        _panelCount = shown;
    }

    private int FirstFree() {
        for (var i = 0; i < PanelSize; i++) {
            if (_newIds[i] == 0) {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Fila que ocupaba en el panel anterior, o -1.</summary>
    private int PanelIndex(ushort id) {
        for (var i = 0; i < PanelSize; i++) {
            if (id != 0 && _panelIds[i] == id) {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Lo pone en esa fila; si ya estaba en el panel conserva su hora de entrada.</summary>
    private void Place(Candidate candidate, int position, float now) {
        var old = PanelIndex(candidate.Id);
        var since = old >= 0 ? _panelSince[old] : now;
        candidate.Pos = position;
        _newIds[position] = candidate.Id;
        _newSince[position] = since;
    }

    private void HideSlot(Slot slot) {
        if (slot.Panel.gameObject.activeSelf) {
            slot.Panel.gameObject.SetActive(false);
        }

        slot.Id = 0;
    }

    /// <summary>La línea «+N» con los compañeros que no caben; solo se reescribe al cambiar el número o el idioma.</summary>
    private void UpdateMore(int hidden) {
        var active = hidden > 0;
        if (_more.gameObject.activeSelf != active) {
            _more.gameObject.SetActive(active);
        }

        if (!active) {
            return;
        }

        var language = TeamCherry.Localization.Language.CurrentLanguage();
        if (hidden != _moreShown || language != _moreLanguage) {
            _moreShown = hidden;
            _moreLanguage = language;
            _more.text = Lang.F("+{0} más", "+{0} more", hidden);
        }
    }

    private void UpdateSlot(Slot slot, Candidate candidate, string scene) {
        var member = candidate.Member;
        var vitals = candidate.Vitals;
        if (slot.Id != member.Id) {
            slot.Id = member.Id;
            slot.ShownName = null;
            slot.StatusKey = -1;
            slot.Soul = -1;
            slot.Masks.Health = -1;
        }

        if (!slot.Panel.gameObject.activeSelf) {
            slot.Panel.gameObject.SetActive(true);
        }

        if (!ReferenceEquals(slot.ShownName, member.Name)) {
            slot.ShownName = member.Name;
            slot.Name.text = member.Name;
        }

        // Estado: caído, o la zona si está en otra (el texto solo se rehace al cambiar)
        var downed = member.Status == PlayerStatus.Downed;
        var localZone = (int) Vitals.CurrentZone();
        var elsewhere = !candidate.SameRoom;
        // En pausa se dice aunque esté en la misma sala: su caballero se queda quieto y parecía que se había trabado
        var statusKey = downed ? 1000
            : member.Paused ? 1004
            : elsewhere && member.Status == PlayerStatus.Cutscene ? 1001
            : elsewhere && member.Status == PlayerStatus.Dream ? 1002
            : elsewhere && member.Status == PlayerStatus.StagTravel ? 1003
            : member.Status == PlayerStatus.Joining ? 1005
            // Sin zona (salas de paso como las cinemáticas del juego): nada, no "en None"
            : vitals != null && vitals.Zone != localZone && elsewhere && vitals.Zone != NoZone ? vitals.Zone : -2;
        // El texto también depende del idioma ("en Bocasucia" / "in Dirtmouth"): antes se quedaba en el de antes del
        // cambio hasta que el compañero cambiara de zona
        var language = TeamCherry.Localization.Language.CurrentLanguage();
        if (statusKey != slot.StatusKey || language != slot.StatusLanguage) {
            slot.StatusKey = statusKey;
            slot.StatusLanguage = language;
            slot.Status.text = statusKey switch {
                1000 => Lang.T("caído", "down"),
                1001 => Lang.T("viendo una cinemática", "watching a cutscene"),
                1002 => Lang.T("en un sueño", "in a dream"),
                1003 => Lang.T("viajando en ciervo", "riding the stag"),
                1005 => Lang.T("entrando", "joining"),
                1004 => Lang.T("en pausa", "paused"),
                >= 0 => Lang.F("en {0}", "in {0}", Zones.Name((byte) statusKey)),
                _ => string.Empty
            };
        }

        if (vitals == null) {
            SetMasks(slot.Masks, 0, 0, 0);
            PlaceOrb(slot);
            return;
        }

        if (SetMasks(slot.Masks, downed ? 0 : vitals.Health, vitals.MaxHealth, downed ? 0 : vitals.Blue)) {
            PlaceOrb(slot);
        }

        if (vitals.Soul != slot.Soul) {
            slot.Soul = vitals.Soul;
            slot.OrbFill.fillAmount = vitals.MaxSoul > 0 ? Mathf.Clamp01((float) vitals.Soul / vitals.MaxSoul) : 0f;
        }

    }

    /// <summary>
    /// Sus máscaras sobre su cabeza, unos segundos tras cambiarle la vida. Van para todos los compañeros reales, estén o no
    /// en el panel (los ficticios de las pruebas no las tienen).
    /// </summary>
    private void UpdateOverheads(string scene, bool show, Camera camera) {
        var real = 0;
        for (var i = 0; i < _candidateCount; i++) {
            if (_candidates[i].Fake) {
                continue;
            }

            var candidate = _candidates[i];
            var overheadSlot = _overheads[real++];
            if (overheadSlot.Id != candidate.Id) {
                overheadSlot.Id = candidate.Id;
                overheadSlot.Row.Health = -1;
            }

            var vitals = candidate.Vitals;
            var point = Vector2.zero;
            var overhead = show && vitals != null && !candidate.Downed && camera != null &&
                           Time.unscaledTime - vitals.HealthChangedAt < OverheadSeconds && candidate.SameRoom &&
                           _players.TryGetAvatarPosition(candidate.Id, out var position) &&
                           HudCanvas.WorldToCanvas(camera, position + new Vector3(0f, 2.3f, 0f), out point);
            if (overhead != overheadSlot.Row.Root.gameObject.activeSelf) {
                overheadSlot.Row.Root.gameObject.SetActive(overhead);
            }

            if (overhead) {
                overheadSlot.Row.Root.anchoredPosition = point;
                SetMasks(overheadSlot.Row, vitals.Health, vitals.MaxHealth, vitals.Blue);
            }
        }

        for (var i = real; i < MaxPartners; i++) {
            var overheadSlot = _overheads[i];
            overheadSlot.Id = 0;
            if (overheadSlot.Row.Root.gameObject.activeSelf) {
                overheadSlot.Row.Root.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>El orbe de alma, a la izquierda de las máscaras.</summary>
    private static void PlaceOrb(Slot slot) {
        slot.Orb.rectTransform.anchoredPosition = new Vector2(-slot.Masks.Width - 30f, -56f);
    }

    /// <summary>Al cambiar los sprites se vuelven a poner.</summary>
    public void RefreshSprites() {
        foreach (var slot in _slots) {
            if (slot != null) {
                slot.Masks.Health = -1;
            }
        }

        foreach (var overhead in _overheads) {
            if (overhead != null) {
                overhead.Row.Health = -1;
            }
        }
    }

    // ---- Compañeros ficticios (solo para pruebas) ----

    private static int _fakeCount;
    private static PartyState.Member[] _fakeMembers = new PartyState.Member[0];
    private static Vitals.Entry[] _fakeVitals = new Vitals.Entry[0];
    private static bool[] _fakeSameRoom = new bool[0];

    /// <summary>Zona de la ficticia que está en otra (no es la del jugador; solo cambia lo que dice su estado).</summary>
    private const byte FakeOtherZone = 6;

    /// <summary>
    /// Compañeros de más que se dibujan solo en el panel, para ver cómo queda con la partida llena (con vida variada, el
    /// tercero en otra zona). No existen en la partida: ni flechas ni máscaras sobre la cabeza. 0 los quita.
    /// </summary>
    internal static int TestExtraPartners {
        get => _fakeCount;
        set {
            var count = Mathf.Clamp(value, 0, MaxFakes);
            _fakeMembers = new PartyState.Member[count];
            _fakeVitals = new Vitals.Entry[count];
            _fakeSameRoom = new bool[count];
            for (var i = 0; i < count; i++) {
                var max = (byte) (5 + i * 2 % 5);
                _fakeMembers[i] = new PartyState.Member { Id = (ushort) (60001 + i), Name = $"Prueba{i + 1}" };
                _fakeVitals[i] = new Vitals.Entry {
                    Id = (ushort) (60001 + i),
                    MaxHealth = max,
                    Health = (byte) (1 + (i * 3 + 2) % max),
                    Soul = (byte) (20 + i * 11 % 80),
                    MaxSoul = 99,
                    Zone = i == 2 ? FakeOtherZone : NoZone,
                    Known = true
                };
                _fakeSameRoom[i] = i != 2;
            }

            _fakeCount = count;
        }
    }

    /// <summary>Cambia la vida de la ficticia <paramref name="index"/> (1 a n).</summary>
    internal static bool TestSetFakeHealth(int index, int health) {
        if (index < 1 || index > _fakeCount) {
            return false;
        }

        var vitals = _fakeVitals[index - 1];
        vitals.Health = (byte) Mathf.Clamp(health, 0, vitals.MaxHealth);
        vitals.HealthChangedAt = Time.unscaledTime;
        return true;
    }

    /// <summary>Pone caída o en pie a la ficticia <paramref name="index"/> (1 a n).</summary>
    internal static bool TestSetFakeDowned(int index, bool downed) {
        if (index < 1 || index > _fakeCount) {
            return false;
        }

        _fakeMembers[index - 1].Status = downed ? PlayerStatus.Downed : PlayerStatus.Standing;
        return true;
    }

    /// <summary>Los nombres que muestra el panel ahora, en orden, y el texto de la línea «+N» (para las pruebas).</summary>
    internal string DescribeShown() {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < _panelCount; i++) {
            var candidate = FindCandidate(_panelIds[i]);
            text.Append(i == 0 ? string.Empty : ", ").Append(candidate?.Member.Name ?? "?");
        }

        var more = _more != null && _more.gameObject.activeSelf ? _more.text : string.Empty;
        return $"panel=[{text}] más=\"{more}\"";
    }

    /// <summary>
    /// Máscaras llenas, huecos de las perdidas y azules detrás. Solo cambia lo que cambió; devuelve si cambió (para
    /// recolocar lo que va al lado).
    /// </summary>
    private static bool SetMasks(MaskRow row, int health, int max, int blue) {
        if (row.Health == health && row.Max == max && row.Blue == blue) {
            return false;
        }

        row.Health = health;
        row.Max = max;
        row.Blue = blue;
        var total = Mathf.Min(max + blue, MaxMasks);
        var width = row.Height * HudSprites.FullAspect;
        var step = width + row.Height * 0.12f;
        row.Width = total > 0 ? step * total - (step - width) : 0f;
        for (var i = 0; i < MaxMasks; i++) {
            var mask = row.Masks[i];
            var active = i < total;
            if (mask.gameObject.activeSelf != active) {
                mask.gameObject.SetActive(active);
            }

            if (!active) {
                continue;
            }

            // Desde la izquierda de la fila; centro de cada máscara
            var x = i * step + width / 2f - (row.AlignRight ? row.Width : row.Width / 2f);
            mask.rectTransform.anchoredPosition = new Vector2(x, 0f);
            if (i >= max) {
                // Azules: la del juego si existe; si no, la normal teñida
                HudSprites.Apply(mask, HudSprites.BlueMask != null ? HudSprites.Kind.Blue : HudSprites.Kind.Full, row.Height);
                mask.color = HudSprites.BlueMask != null ? Color.white : BlueTint;
            } else if (i < health) {
                HudSprites.Apply(mask, HudSprites.Kind.Full, row.Height);
                mask.color = Color.white;
            } else {
                HudSprites.Apply(mask, HudSprites.EmptyMask != null ? HudSprites.Kind.Empty : HudSprites.Kind.Full, row.Height);
                mask.color = HudSprites.EmptyMask != null ? Color.white : DimMask;
            }
        }

        return true;
    }

    // ---- Flechas del borde ----

    private void UpdateArrows(string scene, bool show, Camera camera) {
        var used = 0;
        if (show && camera != null) {
            foreach (var member in _party.Members) {
                if (used >= MaxArrows) {
                    break;
                }

                if (member.Id == _session.LocalId || member.Status == PlayerStatus.Downed || member.Player?.Scene != scene ||
                    !_players.TryGetAvatarPosition(member.Id, out var position)) {
                    continue;
                }

                if (PlaceArrow(_arrows[used], camera, position, member.Name)) {
                    used++;
                }
            }

            foreach (var pair in _revive.Bodies) {
                if (used >= MaxArrows) {
                    break;
                }

                if (pair.Key == _session.LocalId) {
                    continue;
                }

                if (PlaceArrow(_arrows[used], camera, pair.Value.Position, _party.Get(pair.Key)?.Name, body: true)) {
                    used++;
                }
            }
        }

        for (var i = used; i < MaxArrows; i++) {
            if (_arrows[i].Root.gameObject.activeSelf) {
                _arrows[i].Root.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>Si el punto está fuera de pantalla, pone la flecha en el borde apuntando hacia él.</summary>
    private static bool PlaceArrow(Arrow arrow, Camera camera, Vector3 world, string name, bool body = false) {
        var behind = !HudCanvas.WorldToCanvas(camera, world, out var point);
        var size = HudCanvas.Size;
        if (!behind && point.x >= 0f && point.x <= size.x && point.y >= 0f && point.y <= size.y) {
            return false;
        }

        var center = size / 2f;
        var direction = point - center;
        if (behind) {
            direction = -direction;
        }

        if (direction.sqrMagnitude < 1f) {
            return false;
        }

        direction.Normalize();
        const float margin = 56f;
        var half = new Vector2(center.x - margin, center.y - margin);
        var scale = Mathf.Min(half.x / Mathf.Max(Mathf.Abs(direction.x), 0.0001f),
            half.y / Mathf.Max(Mathf.Abs(direction.y), 0.0001f));
        var at = center + direction * scale;
        if (!arrow.Root.gameObject.activeSelf) {
            arrow.Root.gameObject.SetActive(true);
        }

        arrow.Root.anchoredPosition = at;
        arrow.Pointer.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
        arrow.Label.rectTransform.anchoredPosition = -direction * 44f;
        var label = name ?? "?";
        if (!ReferenceEquals(arrow.ShownLabel, label) || arrow.ShownBody != body) {
            arrow.ShownLabel = label;
            arrow.ShownBody = body;
            arrow.Label.text = body ? $"† {label}" : label;
            arrow.Label.color = body ? new Color(1f, 0.85f, 0.85f, 1f) : Color.white;
        }

        return true;
    }
}
