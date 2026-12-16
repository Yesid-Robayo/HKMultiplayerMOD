using System.Collections;
using System.Collections.Generic;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// «Repetir jefe»: en la sala original de un jefe ya derrotado, la pausa › Multijugador ofrece pelearlo otra vez con la
/// versión del jefe del Salón de los Dioses (nivel Atado, dificultad normal). Lo pidió un jugador que entró tarde a la
/// partida y no pudo pelear con un jefe que el grupo ya había vencido.
/// <para>
/// No toca el mundo: ni la marca de derrota ni nada de la partida cambian, y el combate no da ni apunta nada (no hay
/// estatua que completar). Se entra como en una estatua (<see cref="PantheonTogether.TravelToBossRoom"/>), pero la sala y
/// la puerta de vuelta son las de la sala original: la puerta es la más cercana al caballero al pulsar. Quien pulsa avisa a
/// su sala y cada compañero libre entra también. Dentro, morir es como en el Salón de los Dioses: sin sombra y sin perder
/// geo, y se vuelve a la sala original.
/// </para>
/// </summary>
internal sealed class BossReplay {
    /// <summary>Un jugador pulsó «Repetir jefe» en esta sala (→ la sala): la sala original del jefe.</summary>
    public const MessageType ReplayStart = (MessageType) 143;

    /// <summary>Entrada por la que el juego devuelve a la sala original al morir en la sala de un jefe del Salón.</summary>
    private const string DreamReturnGate = "door_dreamReturn";

    /// <summary>Lo más que se espera a que se cierre la pausa antes de empezar (el menú tarda en irse).</summary>
    private const float ResumeMaxWait = 5f;

    /// <summary>Tiempo en el que una entrada ya empezada cuenta como en curso (si el viaje falla, no queda bloqueada).</summary>
    private const float TravelMaxSeconds = 20f;

    /// <summary>Un jefe repetible: su sala original, su sala del Salón de los Dioses y sus marcas de derrota.</summary>
    private sealed class Entry {
        public string Room;
        public string BossScene;
        public string EnglishName;
        public string NameSheet;
        public string NameKey;
        public string[] Flags;
    }

    /// <summary>
    /// <paramref name="sheet"/> y <paramref name="key"/> son los del nombre del jefe en la estatua del Salón de los Dioses
    /// (<c>BossStatue.bossDetails</c>), con la traducción del propio juego; el nombre en inglés es el respaldo.
    /// </summary>
    private static Entry Row(string room, string bossScene, string englishName, string sheet, string key, params string[] flags) =>
        new() { Room = room, BossScene = bossScene, EnglishName = englishName, NameSheet = sheet, NameKey = key, Flags = flags };

    /// <summary>El nombre del jefe en el idioma del jugador, con las traducciones del propio juego.</summary>
    private static string BossName(Entry entry) =>
        Lang.GameText(entry.NameSheet, entry.NameKey, entry.EnglishName, entry.EnglishName);

    /// <summary>
    /// Solo jefes «físicos» con su sala del Salón de los Dioses. Las marcas son del mundo (se comparten con todos los
    /// jugadores, también con los que entran tarde). Rey Vengamosca y Madre Gruz llevan dos marcas porque la derrota del
    /// diario (<c>killed*</c>) y la de la sala (<c>giant*Defeated</c>) no se pudieron distinguir leyendo el juego: vale
    /// cualquiera.
    /// </summary>
    private static readonly Dictionary<string, Entry> Table = BuildTable();

    private static Dictionary<string, Entry> BuildTable() {
        var rows = new[] {
            Row("Crossroads_10", "GG_False_Knight", "False Knight", "Journal", "NAME_FALSEKNIGHT", "falseKnightDefeated"),
            Row("Crossroads_04", "GG_Gruz_Mother", "Gruz Mother", "Journal", "NAME_BIGFLY", "killedBigFly", "giantFlyDefeated"),
            Row("Crossroads_09", "GG_Brooding_Mawlek", "Brooding Mawlek", "Journal", "NAME_MAWLEK", "killedMawlek"),
            Row("Fungus1_04", "GG_Hornet_1", "Hornet Protector", "CP3", "NAME_HORNET_1", "hornet1Defeated"),
            Row("Fungus1_20_v02", "GG_Vengefly", "Vengefly King", "Journal", "NAME_BIGBUZZER", "killedBigBuzzer", "giantBuzzerDefeated"),
            Row("Fungus1_29", "GG_Mega_Moss_Charger", "Massive Moss Charger", "Journal", "NAME_MEGA_MOSS_CHARGER", "megaMossChargerDefeated"),
            Row("Fungus2_15", "GG_Mantis_Lords", "Mantis Lords", "Journal", "NAME_MANTIS_LORD", "defeatedMantisLords"),
            Row("Ruins1_23", "GG_Mage_Knight", "Soul Warrior", "Journal", "NAME_MAGE_KNIGHT", "killedMageKnight"),
            Row("Ruins1_24", "GG_Soul_Master", "Soul Master", "Journal", "NAME_MAGE_LORD", "mageLordDefeated"),
            Row("Waterways_05", "GG_Dung_Defender", "Dung Defender", "Journal", "NAME_DUNG_DEFENDER", "defeatedDungDefender"),
            Row("Waterways_12", "GG_Flukemarm", "Flukemarm", "Journal", "NAME_FLUKE_MOTHER", "killedFlukeMother"),
            Row("Abyss_19", "GG_Broken_Vessel", "Broken Vessel", "Journal", "NAME_INFECTED_KNIGHT", "killedInfectedKnight"),
            Row("Mines_18", "GG_Crystal_Guardian", "Crystal Guardian", "CP3", "NAME_MEGA_BEAM_MINER_1", "defeatedMegaBeamMiner"),
            Row("Mines_32", "GG_Crystal_Guardian_2", "Enraged Guardian", "CP3", "NAME_MEGA_BEAM_MINER_2", "defeatedMegaBeamMiner2"),
            Row("Ruins2_03", "GG_Watcher_Knights", "Watcher Knights", "Journal", "NAME_BLACK_KNIGHT", "killedBlackKnight"),
            Row("Ruins2_11", "GG_Collector", "The Collector", "Journal", "NAME_JAR_COLLECTOR", "collectorDefeated"),
            Row("Fungus3_archive_02", "GG_Uumuu", "Uumuu", "Journal", "NAME_MEGA_JELLYFISH", "defeatedMegaJelly"),
            Row("Deepnest_32", "GG_Nosk", "Nosk", "Journal", "NAME_MIMIC_SPIDER", "killedMimicSpider"),
            Row("Fungus3_23", "GG_Traitor_Lord", "Traitor Lord", "Journal", "NAME_TRAITOR_LORD", "killedTraitorLord"),
            Row("Hive_05", "GG_Hive_Knight", "Hive Knight", "Journal", "NAME_HIVE_KNIGHT", "killedHiveKnight"),
            Row("Deepnest_East_Hornet", "GG_Hornet_2", "Hornet Sentinel", "CP3", "NAME_HORNET_2", "hornetOutskirtsDefeated")
        };
        var table = new Dictionary<string, Entry>(rows.Length);
        foreach (var row in rows) {
            table[row.Room] = row;
        }

        return table;
    }

    private static BossReplay _active;
    private static bool _hooked;

    // La entrada en curso: sala original, sala del jefe y puerta de vuelta (vacíos si no hay ninguna)
    private static string _origin;
    private static string _bossScene;
    private static string _gate;
    private static float _startedAt;

    // La vuelta en curso: sala original y puerta por la que se entra (para apartar al caballero de la puerta al llegar)
    private static string _returnRoom;
    private static string _returnGate;
    private static float _returnMarkedAt;
    private static float _returnArrivedAt = -1f;
    private static float _returnControlSince = -1f;
    private static bool _returnMoved;
    private static bool _leaving;

    /// <summary>Segundos tras cargar la sala original antes de apartar al caballero de la puerta.</summary>
    private const float ReturnSettle = 0.15f;

    /// <summary>Segundos con el control antes de quitar un blanco o un negro que siga puesto.</summary>
    private const float BlankerSettle = 1f;

    /// <summary>Si la vuelta no termina en este tiempo, se olvida (el jugador puede tardar en levantarse).</summary>
    private const float ReturnTimeout = 300f;

    /// <summary>Distancia de la puerta a la que acaba el paseo de entrada de un caballero que cruza una puerta lateral.</summary>
    private const float GateWalkIn = 2.7f;

    /// <summary>Última razón registrada para el botón (para anotar solo los cambios, no cada vez que se mira).</summary>
    private static string _lastWhy = string.Empty;

    private GameSession _session;
    private readonly MessageHandler _onStart;

    public BossReplay() {
        _onStart = OnStart;
    }

    static BossReplay() {
        MessageRoutes.Register(ReplayStart, Route.SameScene, reliable: true);
    }

    public void Attach(GameSession session) {
        _session = session;
        _active = this;
        session.On(ReplayStart, _onStart);
    }

    public void Detach() {
        _session?.On(ReplayStart, null);
        _session = null;
        if (_active == this) {
            _active = null;
        }

        Clear();
    }

    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        // La vuelta a la sala original. Ganando, el juego vuelve por la puerta de bossReturnEntryGate; muriendo, entra por
        // "door_dreamReturn", que solo cambia por esa puerta en el Salón de los Dioses (zona GODS_GLORY): en una sala
        // normal, sin esa puerta, el juego pondría al caballero en una puerta cualquiera. Aquí se cambia por la elegida
        On.GameManager.BeginSceneTransition += (orig, self, info) => {
            _active?.OnTransition(self, info);
            orig(self, info);
        };
    }

    /// <summary>
    /// Cada fotograma tras volver de una revancha. Dos cosas:
    /// <list type="number">
    /// <item>Al volver muriendo o ganando, el juego pone al caballero tumbado justo en la puerta (que está dentro de la
    /// pared) en vez de hacerlo caminar hacia dentro como al cruzarla: quedaba medio fuera de la pantalla y, en algunas
    /// salas, caía al ácido de debajo. Nada más cargar la sala se le pone en el suelo firme donde acabaría el paseo.</item>
    /// <item>Red de seguridad: si el caballero ya tiene el control y el blanco o el negro del HUD siguen puestos (una caída
    /// al ácido, por ejemplo, corta la FSM de levantarse antes de su FADE OUT), se les manda FADE OUT.</item>
    /// </list>
    /// </summary>
    public static void Update(string scene) {
        if (_returnRoom == null) {
            return;
        }

        var now = Time.unscaledTime;
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        if (now - _returnMarkedAt > ReturnTimeout) {
            _returnRoom = null;
            return;
        }

        if (scene != _returnRoom || gm == null || hero == null || gm.IsInSceneTransition ||
            gm.gameState != GlobalEnums.GameState.PLAYING) {
            _returnArrivedAt = -1f;
            _returnControlSince = -1f;
            return;
        }

        if (_returnArrivedAt < 0f) {
            _returnArrivedAt = now;
        }

        if (!_returnMoved) {
            if (now - _returnArrivedAt >= ReturnSettle) {
                _returnMoved = true;
                MoveAwayFromGate(hero, gm);
            }

            return;
        }

        // Con el control un momento (si sigue tumbado esperando un botón, el juego quita el blanco él mismo)
        if (gm.gameState != GlobalEnums.GameState.PLAYING || !hero.acceptingInput || hero.controlReqlinquished ||
            hero.cState.dead) {
            _returnControlSince = -1f;
            return;
        }

        if (_returnControlSince < 0f) {
            _returnControlSince = now;
        }

        if (now - _returnControlSince < BlankerSettle) {
            return;
        }

        FadeOutLeftover("HUD Blanker White");
        FadeOutLeftover("HUD Blanker");
        _returnRoom = null;
    }

    private static void MoveAwayFromGate(HeroController hero, GameManager gm) {
        var gates = TransitionPoint.TransitionPoints;
        for (var i = 0; i < gates.Count; i++) {
            var gate = gates[i];
            if (gate == null || gate.name != _returnGate) {
                continue;
            }

            var position = gate.GetGatePosition();
            var side = position == GlobalEnums.GatePosition.left ? 1f : position == GlobalEnums.GatePosition.right ? -1f : 0f;
            var gatePoint = gate.transform.position;
            var target = gatePoint.x + side * GateWalkIn;
            var current = hero.transform.position;
            // Solo si está dentro de la zona de la puerta (no si ya anda por la sala)
            if (side == 0f || (current.x - gatePoint.x) * side >= GateWalkIn - 0.5f) {
                return;
            }

            // Suelo firme debajo del punto de llegada (terreno, como el juego al poner al caballero en el suelo): sin él no se
            // mueve, para no dejarlo en el aire o sobre un peligro
            var from = new Vector2(target, gatePoint.y);
            if (Physics2D.Raycast(from, Vector2.down, 20f, 1 << 8).collider == null) {
                Log.Warn($"Repetir jefe: sin suelo firme junto a la puerta {_returnGate}: el caballero no se mueve");
                return;
            }

            var ground = hero.FindGroundPoint(from);
            hero.transform.position = ground;
            var body = hero.GetComponent<Rigidbody2D>();
            if (body != null) {
                body.linearVelocity = Vector2.zero;
            }

            if (gm.cameraCtrl != null) {
                gm.cameraCtrl.PositionToHero(false);
            }

            Log.Info($"Repetir jefe: el caballero se aparta de la puerta {_returnGate} ({current.x:0.00}, {current.y:0.00} → " +
                     $"{ground.x:0.00}, {ground.y:0.00})");
            return;
        }
    }

    /// <summary>Si ese tapador de pantalla del HUD sigue puesto (estado «Fade In», esperando su FADE OUT), lo quita.</summary>
    private static void FadeOutLeftover(string name) {
        var blanker = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject(name)?.Value;
        var control = blanker != null ? PlayMakerFSM.FindFsmOnGameObject(blanker, "Blanker Control") : null;
        if (control == null || control.ActiveStateName != "Fade In") {
            return;
        }

        control.SendEvent("FADE OUT");
        Log.Warn($"Repetir jefe: {name} seguía puesto con el caballero ya con control: se quita");
    }

    private static void Clear() {
        _origin = null;
        _bossScene = null;
        _gate = null;
    }

    private void OnTransition(GameManager gm, GameManager.SceneLoadInfo info) {
        if (_bossScene == null || info == null || gm.sceneName != _bossScene || info.SceneName != _origin) {
            return;
        }

        var swapped = info.EntryGateName == DreamReturnGate;
        if (swapped) {
            info.EntryGateName = _gate;
        }

        // La puerta ya se usó: no queda apuntada para otro viaje
        PlayerData.instance?.SetString("bossReturnEntryGate", string.Empty);
        Log.Info($"Repetir jefe: vuelta a {_origin} por {info.EntryGateName}" +
                 (swapped ? " (al morir el juego entraba por la puerta de los sueños)" : string.Empty));
        // La sala del jefe saca el HUD y solo lo devuelve la puerta de la estatua del Salón de los Dioses, que no existe en
        // la sala original: se devuelve al levantarse
        ForcedTravelLeftovers.MarkHudReturn();
        _returnRoom = _origin;
        _returnGate = info.EntryGateName;
        _returnMarkedAt = Time.unscaledTime;
        _returnArrivedAt = -1f;
        _returnControlSince = -1f;
        // Saliendo por el botón el caballero cruza la puerta caminando como siempre: no hay que apartarlo
        _returnMoved = _leaving;
        _leaving = false;
        Clear();
    }

    /// <summary>Si este jugador está dentro de la sala del jefe de una revancha (ya cargada).</summary>
    public static bool InRematch {
        get {
            var gm = GameManager.instance;
            return _bossScene != null && gm != null && gm.sceneName == _bossScene;
        }
    }

    /// <summary>Si la entrada empezada hace poco sigue en curso.</summary>
    private static bool Starting => _bossScene != null && Time.unscaledTime - _startedAt < TravelMaxSeconds;

    private static bool Defeated(Entry entry, PlayerData pd) {
        foreach (var flag in entry.Flags) {
            if (pd.GetBool(flag)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Por qué no se puede repetir el jefe de esta sala ahora (null si se puede). Los motivos son textos fijos, que no
    /// crean memoria. Con <paramref name="pauseAllowed"/>, estar en pausa no cuenta (el botón está en el menú de pausa).
    /// </summary>
    private string WhyNot(bool pauseAllowed, out Entry entry) {
        entry = null;
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        var pd = PlayerData.instance;
        var runner = MultiplayerRunner.Instance;
        if (_session == null || !_session.CanSend || gm == null || hero == null || pd == null || runner == null) {
            return "sin partida";
        }

        if (!Table.TryGetValue(gm.sceneName ?? string.Empty, out entry)) {
            return "esta sala no tiene jefe repetible";
        }

        if (!Defeated(entry, pd)) {
            return "el jefe no está derrotado";
        }

        if (Scene.EnemySync.BossInRoom) {
            return "el jefe sigue vivo en la sala";
        }

        if (Starting) {
            return "ya entra en la sala del jefe";
        }

        if (BossSequenceController.IsInSequence || BossSceneController.IsBossScene) {
            return "está en un combate del Salón de los Dioses";
        }

        if (!Application.CanStreamedLevelBeLoaded(entry.BossScene)) {
            return "no existe la sala del jefe";
        }

        if (PartyState.IsDown(_session.LocalId) || runner.Revive.IsDowned || runner.Revive.IsReviving || runner.Revive.IsTraveling) {
            return "caído o reviviendo";
        }

        if (runner.Cutscenes.Watching) {
            return "en una cinemática";
        }

        if (runner.Dreams.InDream) {
            return "en un sueño";
        }

        if (hero.cState.dead || hero.cState.transitioning || gm.IsInSceneTransition) {
            return "cambiando de sala";
        }

        if (pd.atBench && hero.controlReqlinquished) {
            return "sentado en un banco";
        }

        if (!pauseAllowed && gm.isPaused) {
            return "en pausa";
        }

        return hero.controlReqlinquished ? "ocupado" : null;
    }

    /// <summary>
    /// El texto del botón «Repetir jefe» con el nombre del jefe de esta sala (en el idioma del jugador). Se calcula una vez
    /// por sala e idioma, para no crear texto cada vez que se mira el menú.
    /// </summary>
    public string ReplayLabel() {
        var gm = GameManager.instance;
        if (gm == null || !Table.TryGetValue(gm.sceneName ?? string.Empty, out var entry)) {
            return Lang.T("Repetir jefe", "Replay boss");
        }

        var language = Lang.Current;
        if (_labelRoom != entry.Room || _labelLanguage != language) {
            _labelRoom = entry.Room;
            _labelLanguage = language;
            _label = Lang.F("Repetir jefe: {0}", "Replay boss: {0}", BossName(entry));
        }

        return _label;
    }

    private static string _labelRoom;
    private static TeamCherry.Localization.LanguageCode _labelLanguage;
    private static string _label = string.Empty;

    /// <summary>
    /// Si el botón «Repetir jefe» aplica ahora en esta sala (lo mira el menú de pausa). Anota en el registro cuando cambia
    /// el motivo en una sala con jefe.
    /// </summary>
    public bool IsAvailable() {
        var why = WhyNot(true, out var entry);
        if (entry != null && !ReferenceEquals(why, _lastWhy)) {
            _lastWhy = why;
            Log.Info(why == null
                ? $"Repetir jefe: disponible en {entry.Room} ({entry.BossScene})"
                : $"Repetir jefe: no disponible en {entry.Room} ({why})");
        } else if (entry == null) {
            _lastWhy = string.Empty;
        }

        return why == null;
    }

    /// <summary>
    /// Pulsar «Repetir jefe». Devuelve el texto del error si no se puede, o null si se acepta: el combate empieza al volver
    /// al juego (con la pausa quitada) y avisa a la sala.
    /// </summary>
    public string Press() {
        var why = WhyNot(true, out var entry);
        if (why != null) {
            Log.Info($"Repetir jefe: no se pudo pulsar ({why})");
            return Lang.T("Ahora no se puede repetir el jefe", "You can't replay the boss right now");
        }

        var gate = NearestGate(Knight.Instance.transform.position, out var distance);
        if (gate == null) {
            Log.Warn($"Repetir jefe: {entry.Room} no tiene ninguna puerta por la que volver");
            return Lang.T("Ahora no se puede repetir el jefe", "You can't replay the boss right now");
        }

        Log.Info($"Repetir jefe: este jugador lo pulsa en {entry.Room} ({entry.BossScene}); vuelve por {gate} (a {distance:0.0})");
        GameManager.instance.StartCoroutine(BeginWhenResumed(entry, gate));
        return null;
    }

    /// <summary>
    /// Pulsar «Salir de la revancha»: solo para quien lo pulsa. Vuelve a la sala original por la puerta elegida, de pie y
    /// sin morir (sin sombra ni geo perdido); los demás siguen peleando. Devuelve el texto del error, o null si se acepta.
    /// </summary>
    public string Leave() {
        var why = WhyNotLeave(true);
        if (why != null) {
            Log.Info($"Repetir jefe: no se pudo salir de la revancha ({why})");
            return Lang.T("Ahora no se puede salir de la revancha", "You can't leave the rematch right now");
        }

        Log.Info($"Repetir jefe: este jugador sale de la revancha en {_bossScene}; vuelve a {_origin} por {_gate}");
        GameManager.instance.StartCoroutine(LeaveWhenResumed());
        return null;
    }

    /// <summary>Si el botón «Salir de la revancha» aplica ahora (dentro de una revancha).</summary>
    public bool CanLeave() => InRematch;

    private static string WhyNotLeave(bool pauseAllowed) {
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        var runner = MultiplayerRunner.Instance;
        if (!InRematch || gm == null || hero == null || runner == null || string.IsNullOrEmpty(_origin)) {
            return "no está en una revancha";
        }

        if (PartyState.IsDown(runner.Session?.LocalId ?? 0) || runner.Revive.IsDowned || runner.Revive.IsReviving ||
            runner.Revive.IsTraveling) {
            return "caído o reviviendo";
        }

        if (hero.cState.dead || hero.cState.transitioning || gm.IsInSceneTransition) {
            return "cambiando de sala";
        }

        if (!pauseAllowed && gm.isPaused) {
            return "en pausa";
        }

        return null;
    }

    private static IEnumerator LeaveWhenResumed() {
        var gm = GameManager.instance;
        var until = Time.unscaledTime + ResumeMaxWait;
        while (gm != null && gm.isPaused && Time.unscaledTime < until) {
            yield return null;
        }

        yield return null;
        var why = WhyNotLeave(false);
        if (why != null) {
            Log.Info($"Repetir jefe: no sale ({why})");
            Notice.Show(Lang.T("Ahora no se puede salir de la revancha", "You can't leave the rematch right now"), 4f);
            yield break;
        }

        _leaving = true;
        // Como cruzar una puerta de la sala: sin muerte, sin sombra ni pérdida de geo. OnTransition apunta la puerta y
        // devuelve el HUD
        gm.BeginSceneTransition(new GameManager.SceneLoadInfo {
            SceneName = _origin,
            EntryGateName = _gate,
            EntryDelay = 0f,
            PreventCameraFadeOut = false,
            WaitForSceneTransitionCameraFade = true,
            AlwaysUnloadUnusedAssets = false
        });
    }

    /// <summary>Espera a que se quite la pausa y empieza (el botón está dentro del menú de pausa).</summary>
    private IEnumerator BeginWhenResumed(Entry entry, string gate) {
        var gm = GameManager.instance;
        var until = Time.unscaledTime + ResumeMaxWait;
        while (gm != null && gm.isPaused && Time.unscaledTime < until) {
            yield return null;
        }

        yield return null;
        var why = WhyNot(false, out _);
        if (why != null) {
            Log.Info($"Repetir jefe: no empieza ({why})");
            Notice.Show(Lang.T("Ahora no se puede repetir el jefe", "You can't replay the boss right now"), 4f);
            yield break;
        }

        SendStart(entry);
        Begin(entry, gate);
    }

    /// <summary>
    /// Lo mismo que elegir el nivel Atado en una estatua (<c>BossChallengeUI.LoadBoss</c> y la FSM <c>GG Boss UI</c>), sin
    /// apuntar ningún nivel completado: la sala a la que se vuelve, la puerta, el nivel 0 y el viaje. Tampoco se registra la
    /// sala en <c>BossStatueLoadManager</c>: eso solo decide si se descargan los recursos al cambiar de estatua.
    /// </summary>
    private static void Begin(Entry entry, string gate) {
        var pd = PlayerData.instance;
        _origin = entry.Room;
        _bossScene = entry.BossScene;
        _gate = gate;
        _startedAt = Time.unscaledTime;
        StaticVariableList.SetValue("bossSceneToLoad", entry.BossScene);
        pd.SetString("bossReturnEntryGate", gate);
        pd.SetString("dreamReturnScene", entry.Room);
        BossSceneController.SetupEvent = self => {
            self.BossLevel = 0;
            self.DreamReturnEvent = "DREAM RETURN";
            self.OnBossSceneComplete += () => self.DoDreamReturn();
        };
        Log.Info($"Repetir jefe: entra en {entry.BossScene} (nivel 0), vuelve a {entry.Room} por {gate}");
        PantheonTogether.TravelToBossRoom(entry.BossScene);
    }

    private void SendStart(Entry entry) {
        if (_session == null || !_session.CanSend || !AnyoneElseHere()) {
            return;
        }

        Log.Info($"Repetir jefe: los compañeros de {entry.Room} entran también");
        var writer = _session.Begin(ReplayStart);
        writer.WriteString(entry.Room);
        _session.End();
    }

    private bool AnyoneElseHere() {
        var scene = GameManager.instance != null ? GameManager.instance.sceneName : null;
        foreach (var player in _session.Players) {
            if (!player.IsLocal && player.Scene == scene) {
                return true;
            }
        }

        return false;
    }

    private void OnStart(SessionPlayer from, PacketReader reader) {
        var room = reader.ReadString(128);
        var gm = GameManager.instance;
        if (gm == null || gm.sceneName != room) {
            return;
        }

        if (!Table.ContainsKey(room) || from.Scene != room) {
            Log.Warn($"Repetir jefe: aviso de {from.Name} descartado (sala {room}, él está en {from.Scene})");
            return;
        }

        var why = WhyNot(false, out var entry);
        string gate = null;
        if (why == null) {
            gate = NearestGate(Knight.Instance.transform.position, out _);
            if (gate == null) {
                why = "la sala no tiene puertas";
            }
        }

        if (why != null) {
            Log.Info($"Repetir jefe: {from.Name} lo empezó en {room}; este jugador no entra ({why})");
            Notice.Show(Lang.F("{0} repite a {1}", "{0} is replaying {1}", from.Name, BossName(Table[room])), 4f);
            return;
        }

        Log.Info($"Repetir jefe: {from.Name} lo empezó en {room}; este jugador entra con él (vuelve por {gate})");
        Begin(entry, gate);
        Notice.Show(Lang.F("Revancha contra {0} con {1}", "{1} started a rematch against {0}", BossName(entry), from.Name), 4f);
    }

    /// <summary>
    /// La puerta real de la sala más cercana a <paramref name="from"/>: con destino, activa y que no sea de sueño (la
    /// puerta de los sueños de algunas salas no sirve para llegar). Primero las de los lados: las de «Entrar», arriba y
    /// abajo solo si no hay ninguna. La más cercana a la arena de la Madre Gruz era door1, una puerta de una zona secreta
    /// bajo la arena: al volver, cada jugador veía la pantalla negra (el tapador del secreto) hasta salir caminando, y se
    /// le descubría un secreto que quizá no había encontrado. Null si no hay ninguna.
    /// </summary>
    private static string NearestGate(Vector3 from, out float distance) {
        string best = null;
        var bestSquared = float.MaxValue;
        var gates = TransitionPoint.TransitionPoints;
        for (var pass = 0; pass < 2 && best == null; pass++) {
            for (var i = 0; i < gates.Count; i++) {
                var gate = gates[i];
                if (gate == null || !gate.isActiveAndEnabled || string.IsNullOrEmpty(gate.targetScene) ||
                    string.IsNullOrEmpty(gate.entryPoint) || gate.name.IndexOf("dream", System.StringComparison.OrdinalIgnoreCase) >= 0) {
                    continue;
                }

                var position = gate.GetGatePosition();
                if (pass == 0 && position != GlobalEnums.GatePosition.left && position != GlobalEnums.GatePosition.right) {
                    continue;
                }

                var squared = ((Vector2) (gate.transform.position - from)).sqrMagnitude;
                if (squared < bestSquared) {
                    bestSquared = squared;
                    best = gate.name;
                }
            }
        }

        distance = best != null ? Mathf.Sqrt(bestSquared) : -1f;
        return best;
    }

    /// <summary>Para la prueba <c>rematchinfo</c>: si el botón aplica aquí, la fila de la tabla y la puerta de vuelta.</summary>
    public string Describe() {
        var why = WhyNot(true, out var entry);
        var hero = Knight.Instance;
        var gate = hero != null ? NearestGate(hero.transform.position, out _) : null;
        var row = entry != null ? $"{entry.Room} → {entry.BossScene} ({string.Join("|", entry.Flags)})" : "ninguna";
        return $"aplica={why == null} motivo={why ?? "-"} fila={row} puerta de vuelta={gate ?? "-"}";
    }
}
