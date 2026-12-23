using System;
using System.IO;
using System.Text;
using HKMultiplayer.Game.World;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.Features;

/// <summary>Un ajuste de la partida: sus valores posibles (con su texto) y cuál es el de por defecto.</summary>
internal sealed class HostOption {
    public readonly int Index;
    public readonly string Key;
    public readonly float[] Values;
    public readonly int Default;

    private readonly string _label;
    private readonly string _labelEnglish;
    private readonly string[] _labels;
    private readonly string[] _labelsEnglish;

    /// <summary>
    /// Textos en español y en inglés (los de los valores en inglés pueden faltar: son los mismos, como "2 s"). Se elige
    /// al mostrarlos, con el idioma del juego.
    /// </summary>
    public HostOption(int index, string key, string label, string labelEnglish, float[] values, string[] labels,
        string[] labelsEnglish, int defaultIndex) {
        Index = index;
        Key = key;
        _label = label;
        _labelEnglish = labelEnglish;
        Values = values;
        _labels = labels;
        _labelsEnglish = labelsEnglish ?? labels;
        Default = defaultIndex;
    }

    public string Label => UI.Lang.T(_label, _labelEnglish);

    public string[] Labels => UI.Lang.Labels(_labels, _labelsEnglish);

    /// <summary>Posición del valor más parecido (para leer valores guardados).</summary>
    public int Nearest(float value) {
        var best = Default;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < Values.Length; i++) {
            var distance = Math.Abs(Values[i] - value);
            if (distance < bestDistance) {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }
}

/// <summary>
/// Ajustes de la partida que decide el host: dificultad, revivir, lo que se ve en pantalla y permisos. Se guardan por
/// mundo (<c>settings.json</c> en su carpeta) y se envían a todos con <see cref="HostSettingsMessage"/> al cambiar y a
/// quien entra. Los invitados los ven sin poder cambiarlos. Sin partida rigen los de por defecto.
/// </summary>
internal sealed class HostSettings {
    /// <summary>Ajustes de la partida (host → todos), con la versión de su formato delante.</summary>
    public const MessageType HostSettingsMessage = (MessageType) 73;

    /// <summary>
    /// Versión del formato del mensaje: un invitado con otra la ignora (sigue con los de por defecto). La 2 añadió las
    /// barras de enemigos y "ir con un compañero" (y cambió el orden); la 3, los compañeros en el mapa; la 4, viajar
    /// juntos en ciervo; la 5, el mapa compartido; la 6, la vida extra para toda la partida (y corrió el orden).
    /// </summary>
    // 7: la vida de los jefes gana 1,75× entre 1,5× y 2× (las posiciones de la lista cambian; se guardan por valor)
    // 8: «Compartir objetos» al final; 9: «PvP» al final; 10: «Curar al compañero» al final; 11: «Copia del mundo» al final
    private const byte FormatVersion = 11;

    private const string FileName = "settings.json";

    private static readonly string[] YesNo = { "Sí", "No" };
    private static readonly string[] YesNoEnglish = { "Yes", "No" };
    private static readonly float[] YesNoValues = { 1f, 0f };

    // ---- Dificultad ----
    public static readonly HostOption BossHealthOption = new(0, "bossHealth", "Vida de los jefes", "Boss health",
        new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f, 4f }, new[] { "1×", "1,25×", "1,5×", "1,75×", "2×", "2,5×", "3×", "4×" },
        new[] { "1×", "1.25×", "1.5×", "1.75×", "2×", "2.5×", "3×", "4×" }, 2);

    public static readonly HostOption EnemyHealthOption = new(1, "enemyHealth", "Vida de los enemigos", "Enemy health",
        new[] { 1f, 1.25f, 1.5f, 2f }, new[] { "1×", "1,25×", "1,5×", "2×" }, new[] { "1×", "1.25×", "1.5×", "2×" }, 0);

    public static readonly HostOption PartnerInRoomOption = new(2, "onlyWithPartner", "Más vida solo con compañero en la sala", "Extra health only with a partner in the room",
        YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Si la vida extra cuenta a toda la partida (Sí, por defecto) o solo a los de la sala. Con Sí, jefes y enemigos tienen
    /// siempre la misma vida y el daño de cada golpe no cambia: da igual dónde esté cada uno, si alguien cae o si se separan.
    /// Con No cuentan los compañeros de la sala (los caídos también) y rige "Más vida solo con compañero en la sala".
    /// </summary>
    public static readonly HostOption WholePartyOption = new(3, "wholeParty", "Vida extra igual para toda la partida",
        "Same extra health for the whole party", YesNoValues, YesNo, YesNoEnglish, 0);

    public static readonly HostOption DamageTakenOption = new(4, "damageTaken", "Daño recibido", "Damage taken",
        new[] { 0.5f, 1f, 1.5f, 2f }, new[] { "0,5×", "1×", "1,5×", "2×" }, new[] { "0.5×", "1×", "1.5×", "2×" }, 1);

    // ---- Revivir ----
    public static readonly HostOption ReviveOption = new(5, "revive", "Revivir", "Revive", YesNoValues, YesNo, YesNoEnglish, 0);

    public static readonly HostOption ReviveSecondsOption = new(6, "reviveSeconds", "Tiempo para revivir", "Time to revive",
        new[] { 1f, 2f, 3f, 5f }, new[] { "1 s", "2 s", "3 s", "5 s" }, null, 1);

    public static readonly HostOption ReviveSoulOption = new(7, "reviveSoul", "Alma para revivir", "Soul to revive",
        new[] { 0f, 33f, 66f, 99f }, new[] { "0", "33", "66", "99" }, null, 1);

    public static readonly HostOption ReviveMasksOption = new(8, "reviveMasks", "Máscaras al revivir", "Masks on revive",
        new[] { 1f, 2f, 3f, 0f }, new[] { "1", "2", "3", "Todas" }, new[] { "1", "2", "3", "All" }, 0);

    public static readonly HostOption ReviveInvulnerableOption = new(9, "reviveInvulnerable", "Invulnerable al revivir", "Invulnerable after revive",
        new[] { 1f, 2f, 3f, 5f }, new[] { "1 s", "2 s", "3 s", "5 s" }, null, 1);

    public static readonly HostOption ReviveAtBenchOption = new(10, "reviveAtBench", "Revivir en el banco del compañero", "Revive at a partner's bench",
        YesNoValues, YesNo, YesNoEnglish, 0);

    // ---- Pantalla ----
    public static readonly HostOption ShowNamesOption = new(11, "showNames", "Nombres", "Names", YesNoValues, YesNo, YesNoEnglish, 0);

    public static readonly HostOption ShowPartnerHealthOption = new(12, "showPartnerHealth", "Vida del compañero", "Partner health",
        YesNoValues, YesNo, YesNoEnglish, 0);

    public static readonly HostOption ShowArrowsOption = new(13, "showArrows", "Flechas hacia el compañero", "Arrows to partners",
        YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>Cada compañero sale en el mapa abierto como una brújula de otro color (si los dos llevan el Wayward Compass equipado).</summary>
    public static readonly HostOption ShowPartnerOnMapOption = new(14, "showPartnerOnMap", "Compañeros en el mapa", "Partners on the map",
        YesNoValues, YesNo, YesNoEnglish, 0);

    public static readonly HostOption ShowNoticesOption = new(15, "showNotices", "Avisos", "Notices", YesNoValues, YesNo, YesNoEnglish, 0);

    public static readonly HostOption ShowBossBarOption = new(16, "showBossBar", "Barra del jefe", "Boss bar", YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>Barra de vida pequeña sobre los enemigos heridos (no los jefes, que tienen la suya). Desactivada por defecto.</summary>
    public static readonly HostOption ShowEnemyBarsOption = new(17, "showEnemyBars", "Barras de enemigos", "Enemy bars", YesNoValues,
        YesNo, YesNoEnglish, 1);

    // ---- Permisos ----
    public static readonly HostOption GeoGiftsOption = new(18, "geoGifts", "Regalar geo", "Gift geo", YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>Si cada jugador puede ir junto a un compañero desde el panel ("Ir con ...") para desatascarse.</summary>
    public static readonly HostOption PartnerTravelOption = new(19, "partnerTravel", "Permitir ir con un compañero", "Allow going to a partner",
        YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Cómo se salta una cinemática compartida: cuando todos los que la ven votan saltarla, o en cuanto la salta
    /// cualquiera (para todos).
    /// </summary>
    public static readonly HostOption SkipCutscenesOption = new(20, "skipCutscenes", "Saltar cinemáticas", "Skip cutscenes",
        new[] { 0f, 1f }, new[] { "Votación", "Cualquiera" }, new[] { "Vote", "Anyone" }, 0);

    /// <summary>
    /// Quien viaja se lleva a los compañeros que están cerca: en ciervo (<see cref="StagTogether"/>) y con el Portal Onírico
    /// (<see cref="DreamGateTogether"/>). Se llamaba «Viajar juntos en ciervo»; la clave sigue siendo la misma.
    /// </summary>
    public static readonly HostOption StagTogetherOption = new(21, "stagTogether", "Viajar juntos", "Travel together",
        YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Si las salas visitadas y dibujadas del mapa son del mundo (lo que explora uno sale en el mapa de todos) o de cada
    /// jugador (cada uno ve dónde estuvo él). Lo pidió un jugador (issue #8). Compartido por defecto, como antes. Al volver a
    /// compartirlo, los mapas de los conectados se juntan (ver <see cref="World.SharedProgress"/>).
    /// </summary>
    public static readonly HostOption SharedMapOption = new(22, "sharedMap", "Mapa compartido", "Shared map",
        YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Cuando caen todos, los invitados reaparecen en el banco del host en vez de cada uno en el suyo: el grupo no queda
    /// repartido por el mapa (ver <see cref="Revive"/>). Sí por defecto.
    /// </summary>
    public static readonly HostOption RespawnWithHostOption = new(23, "respawnWithHost", "Reaparecer con el host",
        "Respawn with the host", YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Si los invitados pueden ponerse al nivel del host desde un banco (<see cref="MatchHostLevel"/>). Sí por defecto; con
    /// No, el host juega su mundo sin esa ayuda para nadie.
    /// </summary>
    public static readonly HostOption AllowMatchHostOption = new(24, "allowMatchHost", "Ponerse al nivel del host",
        "Match the host's level", YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Si los compañeros salen en el mapa sin llevar la Brújula Caprichosa (ver <see cref="PartnerMap"/>). No por defecto:
    /// verlos siempre era demasiado fácil, y con el amuleto se gana como en el juego.
    /// </summary>
    public static readonly HostOption PartnerMapWithoutCompassOption = new(25, "partnerMapNoCompass",
        "Compañeros en el mapa sin brújula", "Partners on the map without compass", YesNoValues, YesNo, YesNoEnglish, 1);

    /// <summary>
    /// Si abrir la pausa para el juego en el PC de quien la abre (como jugando solo). Con No (por defecto), el mundo sigue:
    /// el caballero se queda quieto con el menú abierto, pero los enemigos lo alcanzan y le hacen daño real, así que pausar
    /// en combate ya no deja a salvo ni da invulnerabilidad.
    /// </summary>
    public static readonly HostOption PauseStopsGameOption = new(26, "pauseStopsGame", "La pausa para el juego",
        "Pause stops the game", YesNoValues, YesNo, YesNoEnglish, 1);

    /// <summary>
    /// Lo que recoge uno (habilidades, amuletos, llaves, fragmentos...) lo reciben todos (ver <see cref="World.SharedItems"/>).
    /// Lo pidió un jugador en Discord. No por defecto: sin él, cada personaje recoge lo suyo, como siempre.
    /// </summary>
    public static readonly HostOption SharedItemsOption = new(27, "sharedItems", "Compartir objetos", "Shared items",
        YesNoValues, YesNo, YesNoEnglish, 1);

    /// <summary>
    /// Los jugadores pueden herirse entre ellos en cualquier momento, sin duelo (ver <see cref="FriendlyDuel"/>). No por
    /// defecto: el coop es para jugar juntos, y el duelo amistoso sigue estando aparte.
    /// </summary>
    public static readonly HostOption PvpOption = new(28, "pvp", "PvP (daño entre jugadores)", "PvP (players can hurt each other)",
        YesNoValues, YesNo, YesNoEnglish, 1);

    /// <summary>
    /// Mantener Focus pegado a un compañero herido le cura a él: gasta el alma de curarse y la máscara va al compañero
    /// (ver <see cref="HealPartner"/>). Lo pidió un jugador. No por defecto: sin él, Focus cura solo a quien lo hace.
    /// </summary>
    public static readonly HostOption HealPartnerOption = new(29, "healPartner", "Curar al compañero con Focus",
        "Heal partners with Focus", YesNoValues, YesNo, YesNoEnglish, 1);

    /// <summary>
    /// Si cada invitado recibe y guarda una copia del mundo mientras juega, para poder hostearlo si el anfitrión no está
    /// (ver <see cref="World.WorldSync"/>). Sí por defecto; quien no quiera que su mundo salga de su PC lo apaga.
    /// </summary>
    public static readonly HostOption ShareWorldCopyOption = new(30, "shareWorldCopy", "Copia del mundo para los invitados",
        "World copy for guests", YesNoValues, YesNo, YesNoEnglish, 0);

    /// <summary>
    /// Si cada uno puede volver a su último banco desde el panel (ver <see cref="Features.BenchReturn"/>). Lo pidió un
    /// jugador. No por defecto: a algunos grupos les quita dificultad.
    /// </summary>
    public static readonly HostOption BenchReturnOption = new(31, "benchReturn", "Volver al último banco",
        "Return to last bench", YesNoValues, YesNo, YesNoEnglish, 1);

    /// <summary>Todos, en el orden del mensaje y del panel (su posición es su <see cref="HostOption.Index"/>).</summary>
    public static readonly HostOption[] Options = {
        BossHealthOption, EnemyHealthOption, PartnerInRoomOption, WholePartyOption, DamageTakenOption,
        ReviveOption, ReviveSecondsOption, ReviveSoulOption, ReviveMasksOption, ReviveInvulnerableOption, ReviveAtBenchOption,
        ShowNamesOption, ShowPartnerHealthOption, ShowArrowsOption, ShowPartnerOnMapOption, ShowNoticesOption, ShowBossBarOption,
        ShowEnemyBarsOption, GeoGiftsOption, PartnerTravelOption, SkipCutscenesOption, StagTogetherOption, SharedMapOption,
        RespawnWithHostOption, AllowMatchHostOption, PartnerMapWithoutCompassOption, PauseStopsGameOption, SharedItemsOption,
        PvpOption, HealPartnerOption, ShareWorldCopyOption, BenchReturnOption
    };

    /// <summary>Posición elegida de cada ajuste.</summary>
    private readonly int[] _index = new int[Options.Length];

    /// <summary>Los que rigen ahora (los del host en su PC; los recibidos en el de un invitado).</summary>
    public static HostSettings Current { get; } = new();

    /// <summary>Cambiaron los ajustes que rigen (en el host al tocarlos; en el invitado al recibirlos).</summary>
    public static event Action Changed;

    private HostSettings() {
        _onSettings = OnSettings;
        ResetToDefaults();
    }

    public void ResetToDefaults() {
        foreach (var option in Options) {
            _index[option.Index] = option.Default;
        }
    }

    public int IndexOf(HostOption option) => _index[option.Index];

    public float Value(HostOption option) => option.Values[_index[option.Index]];

    public bool Flag(HostOption option) => Value(option) > 0.5f;

    // ---- Accesos con nombre ----
    public float BossHealth => Value(BossHealthOption);
    public float EnemyHealth => Value(EnemyHealthOption);
    public bool OnlyWithPartnerInRoom => Flag(PartnerInRoomOption);

    /// <summary>La vida extra cuenta a toda la partida, no solo a los de la sala.</summary>
    public bool WholeParty => Flag(WholePartyOption);
    public float DamageTaken => Value(DamageTakenOption);
    public bool ReviveEnabled => Flag(ReviveOption);
    public float ReviveSeconds => Value(ReviveSecondsOption);
    public int ReviveSoul => (int) Value(ReviveSoulOption);

    /// <summary>Máscaras con las que vuelve el revivido (0: todas).</summary>
    public int ReviveMasks => (int) Value(ReviveMasksOption);

    public float ReviveInvulnerable => Value(ReviveInvulnerableOption);
    public bool ReviveAtBench => Flag(ReviveAtBenchOption);
    public bool ShowNames => Flag(ShowNamesOption);
    public bool ShowPartnerHealth => Flag(ShowPartnerHealthOption);
    public bool ShowArrows => Flag(ShowArrowsOption);
    public bool ShowPartnerOnMap => Flag(ShowPartnerOnMapOption);
    public bool ShowNotices => Flag(ShowNoticesOption);
    public bool ShowBossBar => Flag(ShowBossBarOption);
    public bool ShowEnemyBars => Flag(ShowEnemyBarsOption);
    public bool AllowGeoGifts => Flag(GeoGiftsOption);

    /// <summary>Si se puede ir junto a un compañero desde el panel.</summary>
    public bool AllowPartnerTravel => Flag(PartnerTravelOption);

    /// <summary>Una cinemática compartida se salta en cuanto la salta cualquiera (si no, votan todos).</summary>
    public bool AnyoneSkipsCutscenes => Flag(SkipCutscenesOption);

    /// <summary>Si quien viaja (ciervo, Portal Onírico) se lleva a los compañeros que están cerca.</summary>
    public bool StagTogether => Flag(StagTogetherOption);

    /// <summary>Si, al caer todos, los invitados reaparecen en el banco del host.</summary>
    public bool RespawnWithHost => Flag(RespawnWithHostOption);

    /// <summary>Si los invitados pueden ponerse al nivel del host desde un banco.</summary>
    public bool AllowMatchHost => Flag(AllowMatchHostOption);

    /// <summary>Si los compañeros salen en el mapa aunque no se lleve la Brújula Caprichosa.</summary>
    public bool PartnerMapWithoutCompass => Flag(PartnerMapWithoutCompassOption);

    /// <summary>Si abrir la pausa para el juego en ese PC.</summary>
    public bool PauseStopsGame => Flag(PauseStopsGameOption);

    /// <summary>Si lo que recoge uno lo reciben todos.</summary>
    public bool SharedItems => Flag(SharedItemsOption);

    /// <summary>Si cada invitado recibe una copia del mundo para poder hostearlo.</summary>
    public bool ShareWorldCopy => Flag(ShareWorldCopyOption);

    /// <summary>Si cada uno puede volver a su último banco desde el panel.</summary>
    public bool BenchReturn => Flag(BenchReturnOption);

    /// <summary>Si los jugadores pueden herirse entre ellos sin duelo.</summary>
    public bool Pvp => Flag(PvpOption);

    /// <summary>Si mantener Focus junto a un compañero herido le cura a él.</summary>
    public bool HealPartner => Flag(HealPartnerOption);

    /// <summary>Si el mapa (salas visitadas y dibujadas) es del mundo; si no, de cada jugador.</summary>
    public bool SharedMap => Flag(SharedMapOption);

    // =====================================================================================================
    // Red
    // =====================================================================================================

    private GameSession _session;
    private readonly MessageHandler _onSettings;

    /// <summary>Mundo del que se cargaron los ajustes (el host los vuelve a leer al cambiar de mundo).</summary>
    private string _loadedWorld;

    static HostSettings() {
        MessageRoutes.Register(HostSettingsMessage, Route.Server, reliable: true);
    }

    /// <summary>Si este PC puede cambiarlos (es el host).</summary>
    public bool Editable => _session == null || _session.IsHost;

    public void Attach(GameSession session) {
        _session = session;
        session.On(HostSettingsMessage, _onSettings);
        session.PlayerJoined += OnPlayerJoined;
        _loadedWorld = null;
        if (session.IsHost) {
            LoadForWorld();
        } else {
            // Hasta que lleguen los del host, los de por defecto
            ResetToDefaults();
            Changed?.Invoke();
        }
    }

    public void Detach() {
        if (_session != null) {
            _session.On(HostSettingsMessage, null);
            _session.PlayerJoined -= OnPlayerJoined;
            _session = null;
        }

        _loadedWorld = null;
        ResetToDefaults();
        Changed?.Invoke();
    }

    /// <summary>Llamar cada frame (barato): el host carga los del mundo que acaba de abrir.</summary>
    public void Update() {
        if (_session == null || !_session.IsHost) {
            return;
        }

        var world = HostWorld?.Id ?? string.Empty;
        if (world != _loadedWorld) {
            LoadForWorld();
        }
    }

    /// <summary>El host cambia un ajuste: se guarda en el mundo y se envía a todos.</summary>
    public void Set(HostOption option, int index) {
        if (!Editable || index < 0 || index >= option.Values.Length || _index[option.Index] == index) {
            return;
        }

        _index[option.Index] = index;
        Log.Info($"Ajuste de la partida: {option.Label} = {option.Labels[index]}");
        Save();
        Broadcast();
        Changed?.Invoke();
    }

    private void OnPlayerJoined(SessionPlayer player) {
        if (_session != null && _session.IsHost && player.Connection != null) {
            SendTo(player);
        }
    }

    private void Broadcast() {
        if (_session == null || !_session.IsHost) {
            return;
        }

        foreach (var player in _session.Players) {
            if (player.Connection != null) {
                SendTo(player);
            }
        }
    }

    private void SendTo(SessionPlayer target) {
        var writer = _session.BeginTo(target, HostSettingsMessage);
        writer.WriteByte(FormatVersion);
        writer.WriteByte((byte) Options.Length);
        foreach (var option in Options) {
            writer.WriteByte((byte) _index[option.Index]);
        }

        _session.EndTo();
    }

    private void OnSettings(SessionPlayer from, PacketReader reader) {
        if (_session == null || _session.IsHost || from.Id != GameSession.HostPlayerId) {
            return;
        }

        var version = reader.ReadByte();
        if (version != FormatVersion) {
            Log.Warn($"Ajustes del host con otro formato ({version}): se ignoran");
            return;
        }

        var count = reader.ReadByte();
        for (var i = 0; i < count; i++) {
            var index = reader.ReadByte();
            if (i < Options.Length && index < Options[i].Values.Length) {
                _index[i] = index;
            }
        }

        Log.Info("Ajustes de la partida recibidos del host");
        Changed?.Invoke();
    }

    // =====================================================================================================
    // Guardado (por mundo)
    // =====================================================================================================

    /// <summary>Clave del formato del archivo de ajustes; sin ella es el formato 1 (hasta la 0.47.1).</summary>
    private const string FormatKey = "format";

    /// <summary>Formato 2: «La pausa para el juego» guardada es una elección del host, no el viejo valor por defecto.</summary>
    private const int CurrentFormat = 2;

    /// <summary>
    /// El mundo del host al que pertenecen los ajustes: el que juega o, en la sala de espera, el que va a abrir (así se
    /// pueden cambiar antes de empezar).
    /// </summary>
    private static CoopWorldInfo HostWorld => CoopSaves.ActiveWorld != null
        ? CoopSaves.IsHostWorld ? CoopSaves.ActiveWorld : null
        : WaitingRoom.PendingWorld;

    private static string PathFor(string worldId) => Path.Combine(Path.Combine(WorldStore.Root, worldId), FileName);

    private void LoadForWorld() {
        var world = HostWorld?.Id ?? string.Empty;
        _loadedWorld = world;
        ResetToDefaults();
        if (world.Length > 0) {
            // El último, su copia anterior o el .tmp: un apagón puede dejar el último vacío (issue #19)
            foreach (var candidate in SafeFile.Candidates(PathFor(world))) {
                try {
                    if (!File.Exists(candidate)) {
                        continue;
                    }

                    var json = JObject.Parse(File.ReadAllText(candidate));
                    var format = json[FormatKey] is JValue { Type: JTokenType.Integer } stored ? (int) stored : 1;
                    foreach (var option in Options) {
                        // Hasta la 0.46.0 «La pausa para el juego» era Sí por defecto y se guardaba con todo lo demás, así
                        // que un mundo de entonces lo tiene en Sí aunque el host nunca lo eligiera: toma el valor por
                        // defecto de ahora (No). Lo que se cambie desde ahora se guarda con el formato nuevo y se respeta
                        if (format < 2 && option == PauseStopsGameOption) {
                            continue;
                        }

                        if (json[option.Key] is JValue { Type: JTokenType.Float or JTokenType.Integer } value) {
                            _index[option.Index] = option.Nearest((float) value);
                        }
                    }

                    Log.Info($"Ajustes de la partida leídos del mundo {HostWorld?.Name} ({Path.GetFileName(candidate)})");
                    break;
                } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                    Log.Warn($"No se pudieron leer los ajustes del mundo ({Path.GetFileName(candidate)}): {e.Message}");
                }
            }
        }

        Broadcast();
        Changed?.Invoke();
    }

    /// <summary>
    /// Un ajuste tal como lo tiene guardado un mundo (el de por defecto si no hay archivo o no lo trae), sin cargarlo: para
    /// lo que se hace al abrirlo, antes de que rijan los suyos. Ver <see cref="LoadForWorld"/>.
    /// </summary>
    public static bool StoredFlag(string worldId, HostOption option) {
        var value = option.Values[option.Default];
        foreach (var candidate in SafeFile.Candidates(PathFor(worldId))) {
            try {
                if (File.Exists(candidate) && JObject.Parse(File.ReadAllText(candidate))[option.Key] is JValue {
                        Type: JTokenType.Float or JTokenType.Integer
                    } stored) {
                    value = option.Values[option.Nearest((float) stored)];
                    break;
                }
            } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {
                // Se prueba con la copia anterior; sin nada legible, el de por defecto
            }
        }

        return value > 0.5f;
    }

    private void Save() {
        var world = _loadedWorld;
        if (string.IsNullOrEmpty(world)) {
            return;
        }

        var json = new JObject { [FormatKey] = CurrentFormat };
        foreach (var option in Options) {
            json[option.Key] = Value(option);
        }

        try {
            // Aparte, forzado al disco y luego en su sitio: si el juego se cerraba a mitad de escribirlo, el mundo volvía a
            // los ajustes por defecto
            SafeFile.Write(PathFor(world), json.ToString(Formatting.Indented));
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Warn($"No se pudieron guardar los ajustes del mundo: {e.Message}");
        }
    }

    /// <summary>Resumen en texto de su estado.</summary>
    public string Describe() {
        var text = new StringBuilder();
        foreach (var option in Options) {
            text.Append($"{option.Key}={option.Labels[_index[option.Index]]} ");
        }

        return text.ToString();
    }
}
