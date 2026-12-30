using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Game.World;
using HKMultiplayer.Net;
using HKMultiplayer.Net.Crypto;
using HKMultiplayer.Net.Transport;
using HKMultiplayer.Session;
using HKMultiplayer.Steam;
using HKMultiplayer.Testing;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game;

/// <summary>
/// Objeto persistente del mod: abre y cierra la partida, mueve la red cada frame, sigue la sala del jugador local y
/// sincroniza a los jugadores. Todo en LateUpdate, en este orden: estado local → red (recibir y enviar) → dibujar a los
/// remotos; así lo que se dibuja es lo más reciente y lo que se envía sale en el mismo frame.
/// <para>Orden tardío: su LateUpdate va después del de tk2d, que avanza ahí la animación; si no, cuando un cuadro cambiaba
/// de colección, la skin se ponía sobre la hoja anterior y se veía un frame con la otra.</para>
/// </summary>
[DefaultExecutionOrder(10000)]
internal sealed class MultiplayerRunner : MonoBehaviour {
    public static MultiplayerRunner Instance { get; private set; }

    public GameSession Session { get; private set; }

    public PlayerSync Players { get; } = new();

    public WorldSync World { get; } = new();

    public SharedProgress Progress { get; } = new();

    /// <summary>Detección de desincronía: solo diagnóstico en el registro (ver <see cref="DesyncCheck"/>).</summary>
    public DesyncCheck Desync { get; } = new();

    public Scene.SceneObjectSync SceneObjects { get; } = new();

    public Scene.EnemySync Enemies { get; } = new();

    public Scene.FsmStateSync MovingObjects { get; } = new();

    /// <summary>Personajes de misión: se van o cambian también aquí cuando otro avanza su misión.</summary>
    public QuestNpcSync QuestNpcs { get; } = new();

    /// <summary>Puertas de llave: su apertura se ve en todos, la llave se gasta en todos y la reja de la Ciudad espera a todos.</summary>
    public KeyDoors KeyDoors { get; } = new();

    public Scene.BreakableSync Breakables { get; } = new();

    public Scene.HazardSync Hazards { get; } = new();

    // ---- Funciones del coop ----

    /// <summary>Estado de cada jugador (en pie, caído...): lo decide el host.</summary>
    public Features.PartyState Party { get; } = new();

    public Features.Vitals Vitals { get; } = new();

    public Features.Revive Revive { get; } = new();

    public Features.ShadeSync Shades { get; } = new();

    public Features.PartnerHud Hud { get; } = new();

    /// <summary>Aviso de conexión inestable o perdida y de ping alto (ver <see cref="Features.ConnectionHud"/>).</summary>
    public Features.ConnectionHud ConnectionHud { get; } = new();

    public Features.BossBar BossBar { get; } = new();

    /// <summary>Barras de vida sobre los enemigos heridos (si el host las activa).</summary>
    public Features.EnemyBars EnemyBars { get; } = new();

    public Features.PartyActions Actions { get; } = new();

    /// <summary>"Ir con ..." del panel: aparecer junto a un compañero.</summary>
    public Features.PartnerTravel Travel { get; } = new();

    /// <summary>«Volver al último banco» del panel.</summary>
    public Features.BenchReturn BenchReturn { get; } = new();

    /// <summary>Finales, créditos y Mr. Mushroom a la vez para todos.</summary>
    public Features.SharedCutscenes Cutscenes { get; } = new();

    /// <summary>Presentaciones de jefe: los dos caballeros quietos a la vez.</summary>
    public Features.BossPresentation Presentations { get; } = new();

    /// <summary>Sueños compartidos: entrar y salir con los compañeros de la sala.</summary>
    public Features.DreamSync Dreams { get; } = new();

    /// <summary>Grimmchild para todos si uno lo recibe.</summary>
    public Features.GrimmchildGift Grimmchild { get; } = new();

    /// <summary>Repara la misión de la chamana de Espíritu Vengativo en personajes de antes de la 0.52.2.</summary>
    public Features.ShamanQuestRepair ShamanQuest { get; } = new();

    /// <summary>Saca al Forjador de su sala a quien tiene las 4 mejoras sin su última charla.</summary>
    public Features.NailsmithDeparture Nailsmith { get; } = new();

    /// <summary>Estaciones y peajes: si paga un compañero, a quien tenía la pregunta abierta no se le cobra.</summary>
    public Features.TollOnce Tolls { get; } = new();

    /// <summary>Viajar juntos en ciervo desde la misma estación.</summary>
    public Features.StagTogether Stag { get; } = new();

    /// <summary>Viajar juntos con el Portal Onírico.</summary>
    public Features.DreamGateTogether DreamGateTravel { get; } = new();

    /// <summary>Entrar juntos a una prueba del Coliseo: la reja se abre para todos los de la entrada.</summary>
    public Features.ColosseumEntry Colosseum { get; } = new();

    /// <summary>Entrar juntos en un Panteón desde su puerta del Atrio.</summary>
    public Features.PantheonTogether Pantheons { get; } = new();

    /// <summary>Repetir un jefe ya derrotado con la versión del Salón de los Dioses, juntos.</summary>
    public Features.BossReplay BossReplay { get; } = new();

    /// <summary>El Menderbug sale en todos si sale en uno.</summary>
    public Scene.MenderBugSync MenderBug { get; } = new();

    /// <summary>Skins: la propia y las de los demás.</summary>
    public Features.Skins Skins { get; } = new();

    /// <summary>Color de la capa: el propio y el de los demás.</summary>
    public Features.KnightColors Colors { get; } = new();

    /// <summary>Duelo amistoso entre dos compañeros que lo aceptan.</summary>
    public Features.FriendlyDuel Duel { get; } = new();

    /// <summary>Curar al compañero con Focus (ajuste del host).</summary>
    public Features.HealPartner HealPartner { get; } = new();

    /// <summary>Sala de espera: quién está y quién está listo antes de que el host empiece.</summary>
    public Features.WaitingRoom Room { get; } = new();

    /// <summary>Compañeros en el mapa abierto.</summary>
    public Features.PartnerMap PartnerMap { get; } = new();

    /// <summary>Mensajes rápidos y marcas para el compañero.</summary>
    public Features.QuickChat QuickChat { get; } = new();

    /// <summary>Chat de texto (se abre con Enter).</summary>
    public Features.PartyChat Chat { get; } = new();

    /// <summary>Las marcas del mapa de cada jugador, también en el de los demás.</summary>
    public Features.SharedMapMarkers MapMarkers { get; } = new();

    /// <summary>La sala del Hollow Knight: su presentación al entrar con el combate empezado y su cuerpo, siempre en la arena.</summary>
    public Features.FinalBossRoom FinalBossRoom { get; } = new();

    /// <summary>«Ponerme al nivel del host» para los invitados.</summary>
    public Features.MatchHostLevel MatchHost { get; } = new();

    /// <summary>Dónde se juega y con cuántos, en la presencia de Steam.</summary>
    public Features.SteamPresence Presence { get; } = new();

    /// <summary>Resumen de la partida al acabar.</summary>
    public Features.SessionSummary Summary { get; } = new();

    /// <summary>Los pensamientos del aguijón onírico de los compañeros.</summary>
    public Features.PartnerDreamThoughts DreamThoughts { get; } = new();
    public Features.PartnerConversations Conversations { get; } = new();

    /// <summary>El Portal Onírico de cada compañero, visible en su sala.</summary>
    public Features.PartnerDreamGates DreamGates { get; } = new();

    public PartyAbilities PartyAbilities { get; } = new();
    public SharedItems SharedItems { get; } = new();
    public ItemChangerSync ItemChangerSync { get; } = new();

    /// <summary>El jugador salió de un mundo ajeno: al llegar al menú se deja la partida.</summary>
    private bool _leaveOnMenu;

    /// <summary>Último mensaje para el panel (errores al conectar, desconexiones...).</summary>
    public string StatusMessage { get; private set; } = string.Empty;

    /// <summary>Al hostear, el código se anuncia en pantalla en cuanto el jugador entra a jugar.</summary>
    private bool _announceCode;

    /// <summary>Sesión que terminó durante su propia actualización (se cierra al acabar).</summary>
    private GameSession _closing;

    /// <summary>Sala de la última carga terminada.</summary>
    private string _lastLoadedScene = string.Empty;

    /// <summary>
    /// Se volvió a cargar la misma sala (morir y reaparecer en ella, por ejemplo): sus objetos son otros aunque el nombre
    /// sea el mismo. Durante un frame se juega "fuera de sala": así cada sincronización vuelve a buscar los objetos y el
    /// servidor ve salir y entrar al jugador, de modo que el dueño de la sala le envía lo que ya pasó en ella.
    /// </summary>
    private bool _sceneReloaded;

    /// <summary>Ya se recogieron los personajes y se guardó: el juego puede cerrarse.</summary>
    private bool _quitReady;

    /// <summary>Lo más que espera el host los personajes de los invitados antes de cerrar.</summary>
    private const float CollectTimeout = 4f;

    /// <summary>Duración de un frame a partir de la que se registra que el juego estuvo parado.</summary>
    private const float LongFrameSeconds = 1.5f;

    /// <summary>Desde cuánto (ms) se apunta qué mensaje de la red tardó, por si el frame acaba siendo un tirón.</summary>
    private const double SlowMessageMs = 5.0;

    /// <summary>Partida a la que se unió el invitado por última vez (a la que se reconecta).</summary>
    /// <summary>
    /// Apunta la partida por IP en la que acaba de entrar este invitado en «Partidas recientes» (la primera de la lista;
    /// la misma dirección y puerto se sustituye). Por Steam no hace falta: los amigos salen solos.
    /// </summary>
    private void RememberRecentGame(GameSession session) {
        var target = _lastJoin;
        if (session.IsHost || target == null || target.SteamHost != 0 || string.IsNullOrEmpty(target.Address)) {
            return;
        }

        try {
            var host = session.Players.FirstOrDefault(p => p.Id == GameSession.HostPlayerId);
            var list = HKMultiplayerMod.Settings.RecentGames ??= new System.Collections.Generic.List<Settings.RecentGame>();
            list.RemoveAll(g => g == null || g.Address == target.Address && g.Port == target.Port);
            list.Insert(0, new Settings.RecentGame {
                Address = target.Address, Port = target.Port, RoomCode = HKMultiplayer.Net.Crypto.RoomCode.Normalize(target.RoomCode),
                HostName = host?.Name ?? string.Empty, LastPlayed = DateTime.UtcNow
            });
            while (list.Count > Settings.GlobalSettings.MaxRecentGames) {
                list.RemoveAt(list.Count - 1);
            }

            HKMultiplayerMod.SaveSettings();
        } catch (Exception e) {
            Log.Warn($"No se pudo apuntar la partida en las recientes: {e.Message}");
        }
    }

    private sealed class JoinTarget {
        public string Address;
        public int Port;
        public string RoomCode;
        public string Name;

        /// <summary>Por Steam: la cuenta del host (0: por IP) y su sala.</summary>
        public ulong SteamHost;

        public ulong Lobby;
    }

    // Datos de la sala de Steam del host: con ellos el que entra sabe a quién conectarse y con qué código
    private const string LobbyKeyMod = "hkmp";
    private const string LobbyKeyVersion = "version";
    private const string LobbyKeyCode = "code";
    private const string LobbyKeyHost = "host";
    private const string LobbyKeyName = "name";

    /// <summary>Sala de Steam a la que pidió unirse estando en otra partida o en el juego: se entra al volver al menú.</summary>
    private ulong _pendingLobby;

    private ISteamPlatform _steamWatched;
    private bool _commandLineChecked;

    private JoinTarget _lastJoin;

    /// <summary>
    /// Reconexión automática del invitado que perdió la conexión con el host: cuántos intentos van (0: no se está
    /// reconectando). Cada intento espera a estar en el menú principal, donde se puede volver a cargar el mundo.
    /// </summary>
    private int _reconnectAttempts;

    private float _nextReconnectAt;

    private const int MaxReconnectAttempts = 12;

    /// <summary>Pausa entre un intento fallido y el siguiente (cada intento espera además hasta 10 s al host).</summary>
    private const float ReconnectDelay = 5f;

    /// <summary>Si se está intentando volver a la partida del host.</summary>
    public bool IsReconnecting => _reconnectAttempts > 0;

    private void Awake() {
        Instance = this;
        UpdateCheck.Begin(this);
        // Llamado cuando la sala nueva ya está lista y la anterior descargada
        On.GameManager.OnNextLevelReady += (orig, self) => {
            orig(self);
            var scene = self.sceneName ?? string.Empty;
            if (scene.Length > 0 && scene == _lastLoadedScene) {
                _sceneReloaded = true;
            }

            _lastLoadedScene = scene;
        };
        CoopSaves.Install();
        Progress.RemoteFieldChanged = (field, before, isBool, origin) => {
            QuestNpcs.OnRemoteChange(field, before, isBool, origin);
            KeyDoors.OnRemoteChange(field, before, isBool, origin);
            HKMultiplayer.Game.World.AbsentEssence.OnRemoteChange(field, before, isBool, origin);
        };
        // Ganchos de las funciones del coop ya al cargar el mod (después, el juego ya podría haber compilado lo que los
        // llama con el método enganchado copiado dentro)
        Features.Revive.InstallHooks();
        Features.HealPartner.InstallHooks();
        Features.ShadeSync.InstallHooks();
        Features.BossBar.InstallHooks();
        Features.ArenaCamera.InstallHooks();
        Features.EnemyBars.InstallHooks();
        Features.Difficulty.Install();
        Scene.SceneLoads.Install();
        HKMultiplayer.Game.World.PartyAbilities.InstallHooks();
        HKMultiplayer.Game.World.SharedItems.InstallHooks();
        HKMultiplayer.Game.World.ModData.Install();
        Features.SharedCutscenes.InstallHooks();
        Features.BossPresentation.InstallHooks();
        Features.DreamSync.InstallHooks();
        Features.PantheonTogether.InstallHooks();
        Features.ArrivalGuard.InstallHooks();
        Features.BossReplay.InstallHooks();
        Features.PauseKeepsRunning.Install();
        Scene.DropSeeds.InstallHooks();
        Scene.ScenePaths.InstallHooks();
        QuestNpcSync.InstallHooks();
        CoopSaves.ExitedWorld += () => {
            // Se salió del mundo coop al menú principal (los personajes ya se recogieron o se enviaron al guardar): la
            // partida se cierra. También el invitado que sale con "Salir al menú" del juego (no con el botón del mod):
            // antes seguía conectado en el menú, contaba como "en pie" (el host caía en vez de morir y nadie lo revivía)
            // y, si luego cargaba una partida suya, el mod seguía actuando sobre ella
            if (_leaveOnMenu || Session != null) {
                _leaveOnMenu = false;
                Leave();
            }
        };
        World.FoundItems = ItemChangerSync.Merge;
        World.WorldRejected += reason => {
            Log.Warn($"No se pudo entrar en el mundo del host: {reason}");
            Notice.Show(reason, 6f);
            Leave();
        };

        // El host vuelve al menú: antes recoge el personaje de cada invitado
        On.GameManager.ReturnToMainMenu += (orig, self, saveMode, callback) => {
            ModData.Leaving = true;
            return CollectGuestsThen(orig(self, saveMode, callback));
        };

        // Cerrar el juego siendo host con invitados: se recogen sus personajes, se guarda el mundo y entonces se cierra
        Application.wantsToQuit += () => {
            if (_quitReady) {
                return true;
            }

            if (!World.HasGuestsToSave) {
                SaveHostWorldAlone();
                return true;
            }

            StartCoroutine(CollectGuestsAndQuit());
            return false;
        };
        if (TestDriver.IsEnabled()) {
            gameObject.AddComponent<TestDriver>();
        }
    }

    private void Update() {
        FrameCost.Start();
        try {
            UpdateParts();
        } finally {
            FrameCost.Lap(FrameCost.Part.Update);
        }
    }

    /// <summary>Lo que lleva el menú principal a la vista antes de preparar el código del mod (ver <see cref="Warmup"/>).</summary>
    private float _menuSeconds;

    private void UpdateParts() {
        // En el menú, para que esté listo al conectarse, y un poco después de salir: al salir se montan sus botones y las dos
        // cosas a la vez lo paraban. Con la partida ya empezada no: se notaría
        if (!Warmup.Started && CoopSaves.CanStart) {
            _menuSeconds += Time.unscaledDeltaTime;
            if (_menuSeconds >= 1f) {
                Warmup.Start(this);
            }
        }

        if (_backToMenuWhenReady) {
            if (CoopSaves.CanStart) {
                _backToMenuWhenReady = false;
            } else if (Knight.Instance != null && !CoopSaves.IntroPlaying &&
                       GameManager.instance is { IsInSceneTransition: false, gameState: GlobalEnums.GameState.PLAYING }) {
                _backToMenuWhenReady = false;
                ReturnToMenu(save: false);
            }
        }

        UpdateReconnect();
        UpdateSteam();
        CoopSaves.Update();
        MultiplayerMenu.EnsureInstalled();
        MultiplayerMenu.ShowRoomWhenIdle();
        SessionMenu.UpdateInstalled(Session != null);
        UpdateCheck.Update();
        FrameCost.Detail("menús y guardado");
        World.Update();
        Progress.Update();
        FrameCost.Detail("mundo y progreso");
        Skins.Update();
        Colors.Update();
        FrameCost.Detail("skins y colores");
        // Sin Safely: su lambda captura `this` y creaba un delegado nuevo en cada frame
        try {
            Duel.Update();
        } catch (Exception e) {
            Log.Error($"Error en el duelo: {e}");
        }

        if (Session != null) {
            Features.HostSettings.Current.Update();
            Actions.Update();
            Travel.Update();
            BenchReturn.Update();
        }

        FrameCost.Detail("duelo, acciones y viajes");
    }

    private void LateUpdate() {
        FrameCost.Start();
        try {
            LateUpdateParts();
        } finally {
            FrameCost.EndFrame();
        }
    }

    private void LateUpdateParts() {
        var session = Session;
        if (session == null) {
            // La skin propia se ve también jugando solo
            try {
                Skins.LateUpdate(string.Empty);
            } catch (Exception e) {
                Log.Error($"Error en las skins: {e}");
            }

            return;
        }

        var scene = _sceneReloaded ? string.Empty : CurrentScene();
        _sceneReloaded = false;
        // Un frame muy largo (carga lenta, ventana congelada): la red sigue viva en su propio hilo, pero queda en el
        // registro por si coincide con un salto visual o un retraso al entregar mensajes al juego
        if (Time.unscaledDeltaTime > LongFrameSeconds) {
            Log.Warn($"El juego estuvo parado {Time.unscaledDeltaTime:0.0} s (sala {(scene.Length > 0 ? scene : "cargando")})");
        }
        if (_announceCode && scene.Length > 0 && session.IsHost) {
            _announceCode = false;
            // Sin el código: va oculto por defecto (se ve con el ojo de Pausa › Multijugador), también en directo
            Notice.Show(Lang.T("Partida abierta\n", "Game open\n") +
                        Lang.T("El código está en Pausa › Multijugador", "The code is in Pause › Multiplayer"), 12f);
        }

        // Un fallo en la sincronización de la sala no debe dejar sin enviar los paquetes de este frame (con varios
        // seguidos el otro extremo cortaría la conexión por tiempo)
        try {
            session.SetLocalScene(scene);
            Players.SetLocalScene(scene);
            FrameCost.Detail("sala y jugadores");
            SceneObjects.Update(scene);
            FrameCost.Detail("objetos");
            MovingObjects.Update(scene);
            FrameCost.Detail("móviles");
            QuestNpcs.Update(scene);
            FrameCost.Detail("personajes");
            KeyDoors.Update(scene);
            FrameCost.Detail("puertas");
            Breakables.Update(scene);
            FrameCost.Detail("rompibles");
            Hazards.Update(scene);
            FrameCost.Detail("trampas");
            Desync.Update(scene);
            FrameCost.Detail("desincronía");
        } catch (Exception e) {
            Log.Error($"Error en la sala: {e}");
        }

        // Los enemigos también pasan a la sala nueva antes de recibir: lo que el dueño contesta al aviso de arriba puede
        // llegar en este mismo frame (ver EnemySync.SetScene)
        try {
            Enemies.SetScene(scene);
        } catch (Exception e) {
            ReportFailure("los enemigos al cambiar de sala", e);
        }

        FrameCost.Detail("enemigos de la sala");

        FrameCost.Lap(FrameCost.Part.Room);

        // En bloques: un fallo en una parte no salta las demás (antes uno solo para todo: si fallaba el estado local, ni
        // siquiera se enviaba ni recibía nada ese frame)
        try {
            Players.SendLocalState(Time.unscaledTimeAsDouble);
        } catch (Exception e) {
            ReportFailure("el estado local", e);
        }

        FrameCost.Lap(FrameCost.Part.LocalState);
        try {
            session.Update();
            if (session.SlowestMessageMs > SlowMessageMs) {
                FrameCost.NoteSlowMessage(session.DescribeSlowestMessage());
            }
        } catch (Exception e) {
            ReportFailure("la red", e);
        }

        FrameCost.Lap(FrameCost.Part.Network);
        try {
            Players.UpdateAvatars();
            FrameCost.Detail("jugadores");
            Enemies.Update(scene);
            FrameCost.Detail("enemigos");
        } catch (Exception e) {
            ReportFailure("los jugadores y enemigos", e);
        }

        FrameCost.Lap(FrameCost.Part.PlayersEnemies);

        try {
            Vitals.Update();
            UI.HudCanvas.Sync();
            FrameCost.Detail("vida");
            Revive.Update(scene);
            FrameCost.Detail("revivir");
            Shades.Update(scene);
            FrameCost.Detail("sombras");
        } catch (Exception e) {
            ReportFailure("revivir y las sombras", e);
        }

        FrameCost.Lap(FrameCost.Part.Revive);

        try {
            Hud.Update(scene);
            FrameCost.Detail("HUD de compañeros");
            ConnectionHud.Update(scene);
            BossBar.Update(scene);
            EnemyBars.Update(scene);
            FrameCost.Detail("barras");
            Skins.LateUpdate(scene);
            Skins.ApplyToBodies(Revive.Bodies);
            FrameCost.Detail("skins");
        } catch (Exception e) {
            ReportFailure("el HUD y las skins", e);
        }

        FrameCost.Lap(FrameCost.Part.Hud);

        try {
            Cutscenes.Update();
            Presentations.Update();
            Dreams.Update(scene);
            FrameCost.Detail("cinemáticas y sueños");
            MenderBug.Update(scene);
            Grimmchild.Update(scene);
            ShamanQuest.Update(scene);
            Nailsmith.Update(scene);
            Tolls.Update();
            Stag.Update(scene);
            DreamGateTravel.Update(scene);
            Colosseum.Update(scene);
            FrameCost.Detail("objetos de misión y coliseo");
            Features.LocalConversation.Update();
            PartnerMap.Update(scene);
            QuickChat.Update(scene);
            Chat.Update();
            MapMarkers.Update();
            FrameCost.Detail("mapa y chat");
            FinalBossRoom.Update(scene);
            MatchHost.Update();
            Presence.Update();
            Summary.Update();
            DreamThoughts.Update(scene);
            Conversations.Update(scene);
            FrameCost.Detail("presencia y conversaciones");
            Features.ForcedTravelLeftovers.Update(scene, Features.PartyState.IsDown(session.LocalId));
            Features.BossReplay.Update(scene);
            Features.TramWaits.Update(scene);
            DreamGates.Update(scene);
            PartyAbilities.Update();
            SharedItems.Update();
            ItemChangerSync.Update();
            Party.ReportLocal(Cutscenes.Watching ? Features.PlayerStatus.Cutscene
                : Dreams.InDream ? Features.PlayerStatus.Dream
                : InStagTravel() ? Features.PlayerStatus.StagTravel
                : Knight.Instance == null || !session.IsHost && CoopSaves.ActiveWorld == null || CoopSaves.IntroPlaying
                    ? Features.PlayerStatus.Joining
                : Features.PlayerStatus.Standing,
                GameManager.instance != null && GameManager.instance.isPaused);
            FrameCost.Detail("resto de funciones");
        } catch (Exception e) {
            ReportFailure("las funciones del coop", e);
        }

        FrameCost.Lap(FrameCost.Part.Features);

        if (_closing != null) {
            var closing = _closing;
            _closing = null;
            if (Session == closing) {
                Session = null;
                DetachAll();
                closing.Dispose();
                // Fuera también de la sala de Steam del host (la reconexión, si la hay, vuelve a entrar)
                Safely(() => SteamLink.Platform?.LeaveLobby(), "Steam LeaveLobby");
            }
        }
    }

    private void OnApplicationQuit() {
        Leave();
        Safely(WorldStore.FlushWrites, "WorldStore.FlushWrites");
    }

    /// <summary>Sala del viaje en ciervo (no es de juego: mientras se viaja la sala local queda vacía).</summary>
    private const string StagTravelScene = "Cinematic_Stag_travel";

    private static bool InStagTravel() => GameManager.instance != null && GameManager.instance.sceneName == StagTravelScene;

    /// <summary>Sala en la que se está jugando, o vacía (menú, cinemática, cargando).</summary>
    internal static string CurrentScene() {
        var gm = GameManager.instance;
        if (gm == null || Knight.Instance == null || !gm.IsGameplayScene()) {
            return string.Empty;
        }

        return gm.sceneName ?? string.Empty;
    }

    // =====================================================================================================
    // Abrir y cerrar
    // =====================================================================================================

    /// <summary>Hostea en <paramref name="port"/>. Con <paramref name="roomCode"/> nulo se genera uno al azar.</summary>
    public bool Host(string name, int port, string roomCode = null) {
        CancelReconnect();
        CloseSession();
        // Por IP y, con Steam, también por Steam: cada invitado entra por la que pueda. Los dos comparten los búferes
        var pool = new BufferPool(NetConstants.MaxDatagramSize);
        // Con "Nadie" en "Partidas por Steam" no se escucha por Steam ni se abre sala
        var access = HKMultiplayerMod.Settings.SteamAccess;
        var steam = access == Settings.GlobalSettings.SteamAccessNobody ? null : SteamLink.Platform;
        UdpTransport udp = null;
        try {
            udp = new UdpTransport(port, pool);
            udp.Error += message => Log.Warn($"Red: {message}");
        } catch (SocketException e) {
            if (steam == null) {
                SetStatus(Lang.F("No se pudo abrir el puerto {0}: {1}", "Couldn't open port {0}: {1}", port, e.Message));
                return false;
            }

            // Por Steam se puede hostear igual: solo que nadie entrará por IP
            Log.Warn($"No se pudo abrir el puerto {port} ({e.Message}): la partida se abre solo por Steam");
        }

        ITransport transport = udp;
        if (steam != null) {
            var peers = new PeerTransport(steam, pool);
            transport = udp != null ? new CompositeTransport(udp, peers) : peers;
        }

        var code = roomCode != null ? RoomCode.Normalize(roomCode) : RoomCode.Generate();
        var maxPlayers = HKMultiplayerMod.Settings.ClampedMaxPlayers;
        Session = GameSession.Host(WithTestNetwork(transport), code, SanitizeName(name), CurrentScene(), HKMultiplayerMod.Version,
            Log.Info, maxPlayers, threaded: true);
        Log.Info(maxPlayers > Settings.GlobalSettings.StablePlayers
            ? $"Partida para {maxPlayers} jugadores (experimental: más de {Settings.GlobalSettings.StablePlayers})"
            : $"Partida para {maxPlayers} jugadores");
        Wire(Session);
        _announceCode = true;
        if (steam != null) {
            OpenSteamLobby(steam, code, name, access == Settings.GlobalSettings.SteamAccessFriends, maxPlayers);
        }

        // El estado se ve en el menú y va al log: sin el código, que tiene su propio campo oculto
        SetStatus(udp != null
            ? Lang.F("Partida abierta en el puerto {0}", "Game open on port {0}", port)
            : Lang.T("Partida abierta solo por Steam", "Game open on Steam only"));
        return true;
    }

    /// <summary>
    /// Sala de Steam solo para amigos con los datos para entrar: los amigos ven "Unirse" en Steam y la partida en el menú
    /// Multijugador, y el host puede invitarlos desde la pausa.
    /// </summary>
    private void OpenSteamLobby(ISteamPlatform steam, string code, string name, bool friendsCanJoin, int maxPlayers) {
        var session = Session;
        steam.CreateLobby(friendsCanJoin, maxPlayers, lobby => {
            if (lobby == 0) {
                return;
            }

            // La partida se cerró antes de que Steam creara la sala
            if (Session != session) {
                steam.LeaveLobby();
                return;
            }

            steam.SetLobbyData(LobbyKeyMod, "1");
            steam.SetLobbyData(LobbyKeyVersion, HKMultiplayerMod.Version);
            steam.SetLobbyData(LobbyKeyCode, code);
            steam.SetLobbyData(LobbyKeyHost, steam.LocalId.ToString());
            steam.SetLobbyData(LobbyKeyName, SanitizeName(name));
            Log.Info(friendsCanJoin
                ? "Sala de Steam abierta: los amigos pueden unirse desde Steam o desde el menú Multijugador"
                : "Sala de Steam privada abierta: solo entra quien reciba una invitación");
        });
    }

    /// <summary>Hostea un mundo coop: abre la partida y carga el mundo (desde el menú principal).</summary>
    public bool HostWorld(CoopWorldInfo world, string name, int port, string roomCode = null) {
        if (world == null) {
            SetStatus(Lang.T("No hay mundo que abrir", "There is no world to open"));
            return false;
        }

        if (!CoopSaves.CanStart) {
            SetStatus(Lang.T("Vuelve al menú principal para abrir un mundo coop", "Go back to the main menu to open a coop world"));
            return false;
        }

        if (!Host(name, port, roomCode ?? WorldCode(world))) {
            return false;
        }

        if (!CoopSaves.Start(world)) {
            Leave();
            SetStatus(Lang.F("No se pudo abrir el mundo {0}", "Couldn't open the world {0}", world.Name));
            return false;
        }

        return true;
    }

    /// <summary>
    /// Abre la partida de un mundo coop con la sala de espera (desde el menú principal): los amigos entran y el mundo se
    /// carga cuando el host pulsa «Empezar» (<see cref="Features.WaitingRoom.Start"/>).
    /// </summary>
    public bool OpenRoom(CoopWorldInfo world, string name, int port) {
        if (world == null) {
            SetStatus(Lang.T("No hay mundo que abrir", "There is no world to open"));
            return false;
        }

        if (world.Lost) {
            SetStatus(Lang.F("No se pudo abrir el mundo {0}", "Couldn't open the world {0}", world.Name));
            return false;
        }

        if (!CoopSaves.CanStart) {
            SetStatus(Lang.T("Vuelve al menú principal para abrir un mundo coop", "Go back to the main menu to open a coop world"));
            return false;
        }

        if (!GameBuild.CanOpen(world)) {
            SetStatus(Lang.F("El mundo {0} se jugó con Hollow Knight {1}: ábrelo con esa versión del juego",
                "The world {0} was played on Hollow Knight {1}: open it with that game version", world.Name, GameBuild.Of(world)));
            return false;
        }

        if (!Host(name, port, WorldCode(world))) {
            return false;
        }

        // El aviso de «Partida abierta» es para quien abre la partida ya jugando: aquí el código se ve en la sala
        _announceCode = false;
        Room.Open(world);
        return true;
    }

    /// <summary>
    /// El código de este mundo, siempre el mismo (se crea la primera vez): el compañero vuelve con «Partidas recientes» sin
    /// escribirlo otra vez (issue #12).
    /// </summary>
    private static string WorldCode(CoopWorldInfo world) {
        var roomCode = RoomCode.Normalize(world.RoomCode);
        if (RoomCode.IsValid(roomCode)) {
            return roomCode;
        }

        roomCode = RoomCode.Normalize(RoomCode.Generate());
        try {
            // Con la ficha de ahora: una copia de este mundo pudo guardarse después de mostrarlo en el menú
            if (!WorldStore.Settle(world)) {
                return roomCode;
            }

            world.RoomCode = roomCode;
            WorldStore.UpdateInfo(world);
            Log.Info($"Mundo {world.Name}: código nuevo, el mismo a partir de ahora");
        } catch (Exception e) {
            Log.Warn($"No se pudo guardar el código del mundo {world.Name}: {e.Message}");
        }

        return roomCode;
    }

    /// <summary>
    /// Con las herramientas de desarrollo activas y un retraso configurado, envuelve el transporte en
    /// <see cref="LaggyTransport"/>.
    /// </summary>
    private static ITransport WithTestNetwork(ITransport transport) {
        if (!TestDriver.IsEnabled() || !LaggyTransport.Configured) {
            return transport;
        }

        Log.Info($"Red de prueba: {LaggyTransport.NextLatency * 1000:0} ms ± {LaggyTransport.NextJitter * 1000:0} ms, " +
                 $"{LaggyTransport.NextLoss * 100:0}% de pérdida" +
                 (LaggyTransport.NextRate > 0 ? $", subida del otro de {LaggyTransport.NextRate / 1024:0} KB/s" : ""));
        return new LaggyTransport(transport, LaggyTransport.NextLatency, LaggyTransport.NextJitter, LaggyTransport.NextLoss,
            LaggyTransport.NextRate);
    }

    /// <summary>Se une a la partida de <paramref name="address"/>.</summary>
    public bool Join(string address, int port, string roomCode, string name) {
        CancelReconnect();
        return StartJoin(address, port, roomCode, name);
    }

    private bool StartJoin(string address, int port, string roomCode, string name) {
        CloseSession();
        var code = RoomCode.Normalize(roomCode ?? string.Empty);
        if (!RoomCode.IsValid(code)) {
            SetStatus(Lang.T("El código no es válido: son 8 letras o números, como ABCD-EFGH", "The code is not valid: it is 8 letters or numbers, like ABCD-EFGH"));
            return false;
        }

        IPAddress ip;
        try {
            ip = IPAddress.TryParse(address.Trim(), out var parsed)
                ? parsed
                : Dns.GetHostAddresses(address.Trim()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        } catch (SocketException) {
            ip = null;
        }

        if (ip == null) {
            SetStatus(Lang.F("No se encontró la dirección '{0}'", "Address '{0}' not found", address));
            return false;
        }

        UdpTransport transport;
        try {
            transport = new UdpTransport(0);
        } catch (SocketException e) {
            SetStatus(Lang.F("No se pudo abrir la red: {0}", "Couldn't open the network: {0}", e.Message));
            return false;
        }

        transport.Error += message => Log.Warn($"Red: {message}");
        _lastJoin = new JoinTarget { Address = address, Port = port, RoomCode = code, Name = name };
        Session = GameSession.Join(WithTestNetwork(transport), new IPEndPoint(ip, port), code, SanitizeName(name),
            HKMultiplayerMod.Version, Log.Info, threaded: true);
        Wire(Session);
        // Sin la IP: el estado va al log, que el jugador adjunta a los issues
        SetStatus(Lang.T("Conectando con el host...", "Connecting to the host..."));
        return true;
    }

    /// <summary>Se une a la partida de esa sala de Steam (la de un amigo, desde el menú, una invitación o "Unirse").</summary>
    public void JoinSteamLobby(ulong lobby, string name) {
        CancelReconnect();
        var steam = SteamLink.Platform;
        if (steam == null) {
            SetStatus(Lang.T("Steam no está disponible", "Steam isn't available"));
            return;
        }

        CloseSession();
        SetStatus(Lang.T("Entrando en la partida de Steam...", "Joining the Steam game..."));
        steam.JoinLobby(lobby, result => {
            if (Session != null) {
                return;
            }

            if (result != LobbyJoinResult.Ok) {
                SetStatus(result switch {
                    LobbyJoinResult.NotAllowed => Lang.T("Esa partida es solo con invitación: pide al host que te invite desde el juego (Pausa > Multijugador)",
                        "That game is invite-only: ask the host to invite you from the game (Pause > Multiplayer)"),
                    LobbyJoinResult.Full => Lang.T("La partida de Steam está llena", "The Steam game is full"),
                    LobbyJoinResult.Gone => Lang.T("Esa partida de Steam ya no está abierta", "That Steam game isn't open anymore"),
                    _ => Lang.T("No se pudo entrar en la partida de Steam", "Couldn't join the Steam game")
                });
                Notice.Show(StatusMessage, 8f);
                return;
            }

            var version = steam.GetLobbyData(LobbyKeyVersion);
            if (steam.GetLobbyData(LobbyKeyMod) != "1" || !ulong.TryParse(steam.GetLobbyData(LobbyKeyHost), out var host)) {
                steam.LeaveLobby();
                SetStatus(Lang.T("Esa partida de Steam no es de HKMultiplayer", "That Steam game isn't an HKMultiplayer game"));
                return;
            }

            if (version != HKMultiplayerMod.Version) {
                steam.LeaveLobby();
                SetStatus(Updater.Available && version == UpdateCheck.Latest
                    ? Lang.F("El host tiene la versión {0} y tú la {1}: pulsa «Actualizar a la {0}» en Multijugador", "The host has version {0} and you have {1}: press \"Update to {0}\" in Multiplayer", version, HKMultiplayerMod.Version)
                    : Lang.F("El host tiene la versión {0} y tú la {1}: todos necesitan la misma", "The host has version {0} and you have {1}: everyone needs the same one", version, HKMultiplayerMod.Version));
                return;
            }

            StartJoinSteam(host, steam.GetLobbyData(LobbyKeyCode), name, lobby);
        });
    }

    /// <summary>Se conecta por Steam a la cuenta del host. La sala, si la hay, es para que el invitado pueda invitar a otros.</summary>
    private bool StartJoinSteam(ulong host, string roomCode, string name, ulong lobby) {
        var steam = SteamLink.Platform;
        if (steam == null) {
            SetStatus(Lang.T("Steam no está disponible", "Steam isn't available"));
            return false;
        }

        var code = RoomCode.Normalize(roomCode ?? string.Empty);
        if (!RoomCode.IsValid(code)) {
            steam.LeaveLobby();
            SetStatus(Lang.T("La partida de Steam no tiene un código válido", "The Steam game doesn't have a valid code"));
            return false;
        }

        steam.Expect(host);
        var transport = new PeerTransport(steam);
        _lastJoin = new JoinTarget { RoomCode = code, Name = name, SteamHost = host, Lobby = lobby };
        Session = GameSession.Join(WithTestNetwork(transport), transport.EndPointOf(host), code, SanitizeName(name),
            HKMultiplayerMod.Version, Log.Info, threaded: true);
        Wire(Session);
        SetStatus(Lang.T("Conectando por Steam...", "Connecting through Steam..."));
        return true;
    }

    /// <summary>
    /// Steam una vez por frame: sus avisos, la petición de unirse (invitación o "Unirse" de la lista de amigos) y la sala
    /// con la que se abrió el juego desde Steam (+connect_lobby).
    /// </summary>
    private void UpdateSteam() {
        var steam = SteamLink.Platform;
        if (steam == null) {
            return;
        }

        if (_steamWatched != steam) {
            _steamWatched = steam;
            steam.JoinRequested += OnSteamJoinRequested;
        }

        steam.Update();
        if (!CoopSaves.CanStart) {
            return;
        }

        if (!_commandLineChecked) {
            _commandLineChecked = true;
            var args = Environment.GetCommandLineArgs();
            var at = Array.IndexOf(args, "+connect_lobby");
            if (at >= 0 && at + 1 < args.Length && ulong.TryParse(args[at + 1], out var lobby)) {
                Log.Info("El juego se abrió desde Steam para unirse a la partida de un amigo");
                _pendingLobby = lobby;
            }
        }

        if (_pendingLobby != 0 && Session == null && _reconnectAttempts == 0) {
            var lobby = _pendingLobby;
            _pendingLobby = 0;
            JoinSteamLobby(lobby, HKMultiplayerMod.Settings.PlayerName);
        }
    }

    private void OnSteamJoinRequested(ulong lobby) {
        if (Session != null && SteamLink.Platform?.Lobby == lobby) {
            return;
        }

        if (Session != null || !CoopSaves.CanStart) {
            _pendingLobby = lobby;
            Notice.Show(Lang.T("Para unirte a la partida de tu amigo, sal al menú principal: entrarás solo",
                "To join your friend's game, go back to the main menu: you'll join automatically"), 8f);
            return;
        }

        CancelReconnect();
        _pendingLobby = lobby;
    }

    /// <summary>
    /// Sale de la partida. Si se está jugando el mundo del host, primero se envía el personaje (guardando como al salir
    /// al menú) y se vuelve al menú principal; la conexión se cierra al llegar.
    /// </summary>
    public void LeaveFromGame() {
        var session = Session;
        if (session != null && !session.IsHost && CoopSaves.ActiveWorld != null && !CoopSaves.IsHostWorld) {
            _leaveOnMenu = true;
            ReturnToMenu(save: true);
            return;
        }

        CloseGame();
    }

    /// <summary>
    /// Cierra la partida. Si es el host con invitados en su mundo, antes recoge el personaje de cada uno (unos segundos
    /// como mucho), para que nadie pierda lo hecho desde su último guardado.
    /// </summary>
    public void CloseGame() {
        if (!World.HasGuestsToSave) {
            Leave();
            return;
        }

        StartCoroutine(CloseAfterCollecting(Session));
    }

    private System.Collections.IEnumerator CloseAfterCollecting(GameSession session) {
        yield return World.CollectGuests(CollectTimeout);
        if (Session == session) {
            Leave();
        }
    }

    private System.Collections.IEnumerator CollectGuestsThen(System.Collections.IEnumerator next) {
        if (World.HasGuestsToSave) {
            yield return World.CollectGuests(CollectTimeout);
        }

        yield return next;
    }

    /// <summary>
    /// El host cierra el juego solo en su mundo: se guarda antes, como cuando hay invitados (issue #33: cerrando la ventana
    /// se perdía lo hecho desde el último guardado automático, hasta 2 minutos). No en una transición de sala, donde la
    /// partida está a medio cargar.
    /// </summary>
    private static void SaveHostWorldAlone() {
        var gm = GameManager.instance;
        if (!CoopSaves.IsHostWorld || Knight.Instance == null || gm == null || gm.IsInSceneTransition ||
            gm.gameState is not (GlobalEnums.GameState.PLAYING or GlobalEnums.GameState.PAUSED)) {
            return;
        }

        try {
            gm.SaveGame();
            Log.Info("Mundo guardado al cerrar el juego");
        } catch (Exception e) {
            Log.Warn($"No se pudo guardar el mundo al cerrar el juego: {e.Message}");
        }
    }

    private System.Collections.IEnumerator CollectGuestsAndQuit() {
        yield return World.CollectGuests(CollectTimeout);
        if (CoopSaves.IsHostWorld && Knight.Instance != null) {
            GameManager.instance.SaveGame();
        }

        _quitReady = true;
        Application.Quit();
    }

    /// <summary>Se perdió la conexión mientras se cargaba el mundo del host: se vuelve al menú en cuanto se pueda.</summary>
    private bool _backToMenuWhenReady;

    private float _returningSince = -100f;

    private void ReturnToMenu(bool save) {
        // Una sola vuelta a la vez: el caballero sigue durante el fundido de 2 s y una segunda empezaba otra encima
        if (Time.unscaledTime - _returningSince < 10f || CoopSaves.AtMainMenu) {
            return;
        }

        _returningSince = Time.unscaledTime;
        var ui = UIManager.instance;
        if (ui != null && ui.uiState == GlobalEnums.UIState.PAUSED) {
            ui.UIReturnToMainMenu();
            return;
        }

        StartCoroutine(GameManager.instance.ReturnToMainMenu(save
            ? GameManager.ReturnToMainMenuSaveModes.SaveAndContinueOnFail
            : GameManager.ReturnToMainMenuSaveModes.DontSave));
    }

    /// <summary>Sale de la partida (o la cierra si es el host). También deja de intentar reconectar.</summary>
    public void Leave() {
        CancelReconnect();
        CloseSession();
    }

    private void CloseSession() {
        if (Session == null) {
            return;
        }

        var session = Session;
        Session = null;
        DetachAll();
        session.Dispose();
        Safely(() => SteamLink.Platform?.LeaveLobby(), "Steam LeaveLobby");
        SetStatus(session.IsHost ? Lang.T("Partida cerrada", "Game closed") : Lang.T("Desconectado", "Disconnected"));
    }

    /// <summary>Cada capa deja la partida (las funciones del coop primero: usan las demás).</summary>
    private void DetachAll() {
        // Cada parte por separado: si una fallaba, las de detrás no se soltaban y session.Dispose() no llegaba (el socket,
        // su hilo y el puerto se quedaban abiertos)
        Safely(() => { PartnerMap.Detach(); }, "PartnerMap.Detach");
        Safely(() => { QuickChat.Detach(); }, "QuickChat.Detach");
        Safely(() => { Chat.Detach(); }, "Chat.Detach");
        Safely(() => { MapMarkers.Detach(); }, "MapMarkers.Detach");
        Safely(() => { MatchHost.Detach(); }, "MatchHost.Detach");
        Safely(() => { Presence.Detach(); }, "Presence.Detach");
        Safely(() => { Summary.Detach(); }, "Summary.Detach");
        Safely(() => { DreamThoughts.Detach(); }, "DreamThoughts.Detach");
        Safely(() => { Conversations.Detach(); }, "Conversations.Detach");
        Safely(() => { DreamGates.Detach(); }, "DreamGates.Detach");
        Safely(() => { PartyAbilities.Detach(); }, "PartyAbilities.Detach");
        Safely(() => { SharedItems.Detach(); }, "SharedItems.Detach");
        Safely(() => { ItemChangerSync.Detach(); }, "ItemChangerSync.Detach");
        Safely(() => { Skins.Detach(); }, "Skins.Detach");
        Safely(() => { Colors.Detach(); }, "Colors.Detach");
        Safely(() => { Duel.Detach(); }, "Duel.Detach");
        Safely(() => { HealPartner.Detach(); }, "HealPartner.Detach");
        Safely(() => { Grimmchild.Detach(); }, "Grimmchild.Detach");
        Safely(() => { ShamanQuest.Reset(); }, "ShamanQuest.Reset");
        Safely(() => { Stag.Detach(); }, "Stag.Detach");
        Safely(() => { DreamGateTravel.Detach(); }, "DreamGateTravel.Detach");
        Safely(() => { Colosseum.Detach(); }, "Colosseum.Detach");
        Safely(Features.LocalConversation.Clear, "LocalConversation.Clear");
        Safely(() => { Pantheons.Detach(); }, "Pantheons.Detach");
        Safely(() => { BossReplay.Detach(); }, "BossReplay.Detach");
        Safely(() => { MenderBug.Detach(); }, "MenderBug.Detach");
        Safely(() => { Scene.DropSeeds.Enabled = false; }, "Scene.DropSeeds.Enabled");
        Safely(() => { Scene.ScenePaths.Enabled = false; }, "Scene.ScenePaths.Enabled");
        Safely(() => { Scene.ScenePaths.Clear(); }, "Scene.ScenePaths.Clear");
        Safely(() => { Dreams.Detach(); }, "Dreams.Detach");
        Safely(() => { Presentations.Detach(); }, "Presentations.Detach");
        Safely(() => { Cutscenes.Detach(); }, "Cutscenes.Detach");
        Safely(() => { Travel.Detach(); }, "Travel.Detach");
        Safely(() => { BenchReturn.Detach(); }, "BenchReturn.Detach");
        Safely(() => { Actions.Detach(); }, "Actions.Detach");
        Safely(() => { EnemyBars.Detach(); }, "EnemyBars.Detach");
        Safely(() => { BossBar.Detach(); }, "BossBar.Detach");
        Safely(() => { Hud.Detach(); }, "Hud.Detach");
        Safely(() => { ConnectionHud.Detach(); }, "ConnectionHud.Detach");
        Safely(() => { Shades.Detach(); }, "Shades.Detach");
        Safely(() => { Revive.Detach(); }, "Revive.Detach");
        Safely(() => { Vitals.Detach(); }, "Vitals.Detach");
        Safely(() => { Room.Detach(); }, "Room.Detach");
        Safely(() => { Features.HostSettings.Current.Detach(); }, "Features.HostSettings.Current.Detach");
        Safely(() => { Party.Detach(); }, "Party.Detach");
        Safely(() => { Players.Detach(); }, "Players.Detach");
        Safely(() => { World.Detach(); }, "World.Detach");
        Safely(() => { Progress.Detach(); }, "Progress.Detach");
        Safely(() => { Desync.Detach(); }, "Desync.Detach");
        Safely(() => { SceneObjects.Detach(); }, "SceneObjects.Detach");
        Safely(() => { Enemies.Detach(); }, "Enemies.Detach");
        Safely(() => { MovingObjects.Detach(); }, "MovingObjects.Detach");
        Safely(() => { QuestNpcs.Detach(); }, "QuestNpcs.Detach");
        Safely(() => { KeyDoors.Detach(); }, "KeyDoors.Detach");
        Safely(() => { Breakables.Detach(); }, "Breakables.Detach");
        Safely(() => { Hazards.Detach(); }, "Hazards.Detach");
    }

    private static void Safely(Action action, string what) {
        try {
            action();
        } catch (Exception e) {
            Log.Error($"Error al cerrar {what}: {e}");
        }
    }


    // =====================================================================================================
    // Reconexión automática
    // =====================================================================================================

    /// <summary>
    /// El invitado perdió la conexión: si se cortó por tiempo (el host no responde, no porque cerrara la partida), se
    /// intenta volver a entrar. Un intento que falla por tiempo deja programado el siguiente; cualquier otro motivo
    /// (código, versión, partida llena o cerrada) termina los intentos.
    /// </summary>
    private void OnGuestDisconnected(DisconnectReason reason, bool wasConnected) {
        if (reason != DisconnectReason.Timeout || _lastJoin == null) {
            if (_reconnectAttempts > 0) {
                GiveUpReconnect(DescribeDisconnect(reason));
            }

            return;
        }

        // Un primer intento de unirse que no llegó al host no se repite solo
        if (!wasConnected && _reconnectAttempts == 0) {
            return;
        }

        if (_reconnectAttempts >= MaxReconnectAttempts) {
            GiveUpReconnect(Lang.T("el host no responde", "the host isn't responding"));
            return;
        }

        if (_reconnectAttempts == 0) {
            Notice.Show(Lang.T("Se perdió la conexión con el host: reconectando...\nEsc para cancelar",
                "Lost connection to the host: reconnecting...\nEsc to cancel"), 6f);
        }

        _reconnectAttempts++;
        _nextReconnectAt = Time.unscaledTime + ReconnectDelay;
    }

    private void UpdateReconnect() {
        if (_reconnectAttempts == 0) {
            return;
        }

        // Esc cancela en el menú principal (en la partida es la pausa)
        if (CoopSaves.CanStart && Input.GetKeyDown(KeyCode.Escape)) {
            CancelReconnect();
            // El intento en curso (aún sin conectar) también se corta: si no, entraría si el host vuelve en esos segundos
            if (Session is { IsHost: false, CanSend: false }) {
                CloseSession();
            }

            Notice.Show(Lang.T("Reconexión cancelada", "Reconnection cancelled"), 4f);
            return;
        }

        // Se intenta desde el menú principal (el mundo del host solo se puede cargar ahí) y sin otra partida en marcha
        if (Session != null || !CoopSaves.CanStart || Time.unscaledTime < _nextReconnectAt) {
            return;
        }

        var target = _lastJoin;
        _nextReconnectAt = float.MaxValue;
        Log.Info($"Reconectando con el host (intento {_reconnectAttempts} de {MaxReconnectAttempts})");
        Notice.Show(Lang.F("Reconectando con el host (intento {0} de {1})...\nEsc para cancelar", "Reconnecting to the host (attempt {0} of {1})...\nEsc to cancel", _reconnectAttempts, MaxReconnectAttempts), 12f);
        var started = target.SteamHost != 0
            ? StartJoinSteam(target.SteamHost, target.RoomCode, target.Name, target.Lobby)
            : StartJoin(target.Address, target.Port, target.RoomCode, target.Name);
        if (!started) {
            GiveUpReconnect(StatusMessage);
        } else if (target.Lobby != 0 && SteamLink.Platform is { Lobby: 0 } steam) {
            // De vuelta en la sala del host (para poder invitar); la conexión no depende de ella
            steam.JoinLobby(target.Lobby, _ => { });
        }
    }

    /// <summary>Se deja de intentar volver a la partida, con el motivo en pantalla y en el registro.</summary>
    private void GiveUpReconnect(string reason) {
        _reconnectAttempts = 0;
        Log.Info($"No se pudo volver a la partida: {reason}");
        Notice.Show(Lang.T("No se pudo volver a la partida: ", "Couldn't get back into the game: ") + reason, 8f);
    }

    private void CancelReconnect() {
        if (_reconnectAttempts > 0) {
            Log.Info("Se deja de intentar reconectar");
        }

        _reconnectAttempts = 0;
    }

    private void Wire(GameSession session) {
        // El estado de cada jugador primero: las demás funciones lo consultan al entrar alguien
        Party.Attach(session);
        Players.Attach(session);
        World.Attach(session);
        Progress.Attach(session);
        Desync.Attach(session);
        SceneObjects.Attach(session);
        Enemies.Attach(session, Players);
        MovingObjects.Attach(session, Players);
        QuestNpcs.Attach(session);
        KeyDoors.Attach(session, Players);
        Breakables.Attach(session);
        Hazards.Attach(session);
        Features.HostSettings.Current.Attach(session);
        Room.Attach(session);
        Vitals.Attach(session);
        Revive.Attach(session, Party, Players, Vitals);
        Shades.Attach(session);
        Hud.Attach(session, Party, Vitals, Players, Revive);
        ConnectionHud.Attach(session);
        BossBar.Attach();
        EnemyBars.Attach();
        Actions.Attach(session, Revive);
        Cutscenes.Attach(session, Revive);
        Presentations.Attach(session, Revive);
        Dreams.Attach(session, Revive);
        Travel.Attach(session, Party, Revive, Dreams, Cutscenes, Players);
        BenchReturn.Attach(session, Revive, Dreams, Cutscenes, Travel);
        Grimmchild.Attach(session);
        Stag.Attach(session);
        DreamGateTravel.Attach(session);
        Colosseum.Attach(session);
        Pantheons.Attach(session);
        BossReplay.Attach(session);
        MenderBug.Attach(session);
        Scene.DropSeeds.Enabled = true;
        Scene.ScenePaths.Enabled = true;
        Scene.ScenePaths.RememberLoaded();
        Skins.Attach(session, Players);
        Colors.Attach(session);
        Duel.Attach(session, Players, Revive);
        HealPartner.Attach(session, Players, Revive, Vitals);
        PartnerMap.Attach(session, Revive);
        QuickChat.Attach(session, Enemies);
        Chat.Attach(session);
        MapMarkers.Attach(session);
        MatchHost.Attach(session);
        Presence.Attach(session);
        Summary.Attach(session);
        DreamThoughts.Attach(session);
        Conversations.Attach(session);
        DreamGates.Attach(session);
        PartyAbilities.Attach(session);
        SharedItems.Attach(session);
        ItemChangerSync.Attach(session);
        var connected = false;
        session.Connected += () => {
            connected = true;
            RememberRecentGame(session);
            SetStatus(Lang.F("Conectado como jugador {0}", "Connected as player {0}", session.LocalId));
            if (_reconnectAttempts > 0) {
                _reconnectAttempts = 0;
                Notice.Show(Lang.T("Reconectado con el host: entrando en el mundo...", "Reconnected to the host: entering the world..."), 6f);
            }
        };
        session.Disconnected += reason => {
            // Al salir uno mismo (Leave) la sesión ya no es la actual: nada que avisar
            if (Session != session) {
                return;
            }

            // Llega desde dentro de session.Update(): se cierra al terminar el frame de red
            _closing = session;
            SetStatus(DescribeDisconnect(reason));

            // Jugando el mundo del host sin host: de vuelta al menú (aquí no hay nada que guardar). Si aún está cargándolo o
            // viendo la introducción, en cuanto haya caballero: antes la carga seguía y se jugaba una copia sin conexión del
            // mundo del host, con todo lo que se guardaba tirado
            if (CoopSaves.ActiveWorld != null && !CoopSaves.IsHostWorld) {
                Notice.Show(DescribeDisconnect(reason), 6f);
                if (Knight.Instance != null && !CoopSaves.IntroPlaying &&
                    GameManager.instance is { IsInSceneTransition: false }) {
                    ReturnToMenu(save: false);
                } else {
                    _backToMenuWhenReady = true;
                }
            }

            // Después del aviso de desconexión: si se va a reconectar, su aviso lo sustituye
            if (!session.IsHost) {
                OnGuestDisconnected(reason, connected);
            }
        };
        var experimentalNoticeShown = false;
        session.PlayerJoined += player => {
            Log.Info($"{player.Name} se unió a la partida");
            if (Features.HostSettings.Current.ShowNotices) {
                Notice.Show(Lang.F("{0} se unió a la partida", "{0} joined the game", player.Name));
            }

            // Más de 4 es experimental: se avisa a todos una vez por partida, al entrar el quinto (también con los avisos
            // apagados: es lo único que dice que la partida va más allá de lo probado)
            var count = session.Players.Count;
            if (count > Settings.GlobalSettings.StablePlayers && !experimentalNoticeShown) {
                experimentalNoticeShown = true;
                ShowExperimentalNotice(count);
            }
        };
        session.PlayerLeft += player => {
            // Al cerrar la partida propia (la sesión ya no es la actual) no se avisa de cada uno que "sale"
            if (Session != session) {
                return;
            }

            Log.Info($"{player.Name} salió de la partida");
            if (Features.HostSettings.Current.ShowNotices) {
                Notice.Show(Lang.F("{0} salió de la partida", "{0} left the game", player.Name));
            }
        };
    }

    /// <summary>Aviso de que la partida pasó de lo probado (más de 4 jugadores). Aparte para poder verlo desde las pruebas.</summary>
    internal static void ShowExperimentalNotice(int count) {
        Log.Info($"Ya son {count} jugadores: más de {Settings.GlobalSettings.StablePlayers} es experimental");
        Notice.Show(Lang.F("Ya son {0} jugadores. Más de 4 es experimental: puede haber fallos",
            "There are {0} players now. More than 4 is experimental: things may go wrong", count), 6f);
    }

    private int _failures;

    /// <summary>Un fallo en una parte del frame: al registro (los 20 primeros y luego uno de cada 500).</summary>
    private void ReportFailure(string part, Exception e) {
        if (++_failures <= 20 || _failures % 500 == 0) {
            Log.Error($"Error en {part} (van {_failures}): {e}");
        }
    }

    private void SetStatus(string message) {
        StatusMessage = message;
        Log.Info(message);
    }

    private static string DescribeDisconnect(DisconnectReason reason) => reason switch {
        DisconnectReason.Closed => Lang.T("El host cerró la partida", "The host closed the game"),
        DisconnectReason.Timeout => Lang.T("Se perdió la conexión con el host", "Lost connection to the host"),
        DisconnectReason.WrongCode => Lang.T("Código incorrecto o host no encontrado", "Wrong code or host not found"),
        DisconnectReason.VersionMismatch => Updater.Available
            ? Lang.F("El host tiene otra versión del mod. Si es la {0}, pulsa «Actualizar a la {0}» en Multijugador", "The host has a different version of the mod. If it's {0}, press \"Update to {0}\" in Multiplayer", UpdateCheck.Latest)
            : Lang.T("El host tiene otra versión del mod", "The host has a different version of the mod"),
        DisconnectReason.GameMismatch => Lang.T("El host juega en otra versión de Hollow Knight: los dos necesitan la misma",
            "The host is playing on another version of Hollow Knight: you both need the same one"),
        DisconnectReason.Full => Lang.T("La partida está llena", "The game is full"),
        DisconnectReason.Kicked => Lang.T("El host te expulsó de la partida", "The host kicked you from the game"),
        _ => Lang.T("El host rechazó la conexión", "The host refused the connection")
    };

    /// <summary>Direcciones IPv4 de este PC en la red local (las que debe usar el compañero para unirse).</summary>
    public static string LocalAddresses() {
        try {
            var addresses = Dns.GetHostAddresses(Dns.GetHostName())
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString())
                .ToList();
            return addresses.Count > 0 ? string.Join(" / ", addresses) : "127.0.0.1";
        } catch (SocketException) {
            return "?";
        }
    }

    public static string FormatCode(string normalized) =>
        normalized.Length == RoomCode.Length ? normalized.Substring(0, 4) + "-" + normalized.Substring(4) : normalized;

    private static string SanitizeName(string name) {
        name = GameSession.CleanName(name);
        return name == "?" ? "Caballero" : name;
    }
}
