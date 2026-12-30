using System;
using HKMultiplayer.Game.Scene;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;
using Object = UnityEngine.Object;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// "Volver al último banco" del panel (página Compañeros): al quitar la pausa, el caballero aparece de pie en el banco
/// donde descansó por última vez, sin morir ni perder geo. Es el mismo sitio en el que reaparecería al morir, así que no
/// abre ningún camino nuevo. Viaja solo quien lo pulsa; los demás reciben un aviso. Lo pidió un jugador, y como a algunos
/// grupos les quita dificultad, lo decide el host (ajuste "Volver al último banco", desactivado por defecto).
/// <para>No se puede en una pelea (un jefe despierto o rejas cerradas), en el Coliseo, en el combate final, en un sueño, en el
/// Palacio Blanco, en Godhome, en una cinemática, caído ni sentado en un banco.</para>
/// </summary>
internal sealed class BenchReturn {
    /// <summary>Este jugador volvió a su último banco (jugador → todos; sin datos).</summary>
    public const MessageType Returned = (MessageType) 148;

    /// <summary>Lo que se espera tras quitar la pausa: el juego tarda unos frames en devolver el control.</summary>
    private const float ResumeSettle = 0.4f;

    /// <summary>Etiqueta que lleva el juego en los puntos donde se reaparece (bancos y otros).</summary>
    private const string RespawnTag = "RespawnPoint";

    private const int TerrainMask = 1 << 8;
    private const float GroundReach = 10f;

    /// <summary>Principio de las salas donde se está siempre en mitad de algo, aunque aún no haya nadie peleando.</summary>
    private static readonly string[] FightRooms = {
        "Room_Colosseum_Bronze", "Room_Colosseum_Silver", "Room_Colosseum_Gold", "Room_Final_Boss"
    };

    private const string WhitePalacePrefix = "White_Palace";

    private readonly MessageHandler _onReturned;
    private readonly SceneTravel _travel = new();
    private GameSession _session;
    private Revive _revive;
    private DreamSync _dreams;
    private SharedCutscenes _cutscenes;
    private PartnerTravel _partnerTravel;
    private bool _pending;
    private float _playingSince = -1f;

    static BenchReturn() => MessageRoutes.Register(Returned, Route.Everyone, ReliableChannel.Social);

    public BenchReturn() {
        _onReturned = OnReturned;
    }

    public void Attach(GameSession session, Revive revive, DreamSync dreams, SharedCutscenes cutscenes,
        PartnerTravel partnerTravel) {
        _session = session;
        _revive = revive;
        _dreams = dreams;
        _cutscenes = cutscenes;
        _partnerTravel = partnerTravel;
        _pending = false;
        session.On(Returned, _onReturned);
    }

    public void Detach() {
        _session?.On(Returned, null);
        _session = null;
        _pending = false;
        _travel.Cancel();
    }

    /// <summary>Volver al banco al quitar la pausa. Devuelve el error para el panel, o null si se aceptó.</summary>
    public string Request() {
        var error = Refusal();
        if (error != null) {
            return error;
        }

        _pending = true;
        _playingSince = -1f;
        return null;
    }

    /// <summary>Lo que impide volver al banco ahora (null si nada).</summary>
    private string Refusal() {
        if (_session == null || !_session.CanSend) {
            return Lang.T("No estás conectado a ninguna partida", "You aren't connected to any game");
        }

        if (!HostSettings.Current.BenchReturn) {
            return Lang.T("El host no permite volver al último banco", "The host doesn't allow returning to the last bench");
        }

        if (_revive.IsDowned) {
            return Lang.T("Estás caído: espera a que te revivan", "You're down: wait to be revived");
        }

        if (_cutscenes.Watching) {
            return Lang.T("Estás viendo una cinemática", "You're watching a cutscene");
        }

        var gm = GameManager.instance;
        var hero = Knight.Instance;
        var pd = PlayerData.instance;
        if (gm == null || hero == null || pd == null || gm.IsInSceneTransition || hero.cState.transitioning ||
            _travel.Active || _partnerTravel.Busy || _revive.IsTraveling) {
            return Lang.T("Estás cambiando de sala: espera a llegar", "You're changing rooms: wait until you arrive");
        }

        if (!_partnerTravel.InSharedWorld()) {
            return Lang.T("Ahora no puedes volver al banco", "You can't return to the bench right now");
        }

        var scene = gm.sceneName ?? string.Empty;
        if (_dreams.InDream || !Reachable(scene)) {
            return Lang.T("Desde aquí no se puede volver al banco", "You can't return to the bench from here");
        }

        // Sentado de verdad es atBench y sin control: el dato puede quedar puesto estando ya de pie
        if (pd.atBench && hero.controlReqlinquished) {
            return Lang.T("Ya estás sentado en un banco", "You're already sitting on a bench");
        }

        if (InFight(scene)) {
            return Lang.T("Ahora no se puede: hay una pelea en esta sala", "Not now: there's a fight in this room");
        }

        if (hero.controlReqlinquished || hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning) {
            return Lang.T("Ahora no puedes moverte: inténtalo cuando recuperes el control",
                "You can't move right now: try again when you regain control");
        }

        var bench = pd.GetString("respawnScene");
        if (string.IsNullOrEmpty(bench) || string.IsNullOrEmpty(pd.GetString("respawnMarkerName"))) {
            return Lang.T("Aún no has descansado en ningún banco", "You haven't rested at any bench yet");
        }

        return Reachable(bench) ? null
            : Lang.T("Tu último banco está en un sitio al que no se puede ir así", "Your last bench is somewhere you can't go this way");
    }

    /// <summary>
    /// Salas de Hallownest de las que se sale y a las que se entra andando: no los sueños, el Palacio Blanco ni Godhome,
    /// que tienen su propia salida.
    /// </summary>
    private static bool Reachable(string scene) =>
        Revive.IsFollowedScene(scene) && !scene.StartsWith(WhitePalacePrefix, StringComparison.Ordinal);

    private static bool InFight(string scene) {
        foreach (var room in FightRooms) {
            if (scene.StartsWith(room, StringComparison.Ordinal)) {
                return true;
            }
        }

        return FsmStateSync.InsideClosedArena() || BossBar.Fighting();
    }

    /// <summary>Llamar cada frame.</summary>
    public void Update() {
        _travel.Update();
        if (!_pending) {
            return;
        }

        var gm = GameManager.instance;
        if (gm == null || gm.isPaused || gm.gameState != GlobalEnums.GameState.PLAYING) {
            _playingSince = -1f;
            return;
        }

        if (_playingSince < 0f) {
            _playingSince = Time.unscaledTime;
        }

        if (Time.unscaledTime - _playingSince < ResumeSettle) {
            return;
        }

        _pending = false;
        // Desde que se pulsó pudo empezar una pelea o caer el caballero
        var error = Refusal();
        if (error != null) {
            Notice.Show(error, 4f);
            return;
        }

        if (!Go(gm)) {
            Notice.Show(Lang.T("No se pudo volver al último banco", "Couldn't return to the last bench"), 4f);
            return;
        }

        _session.Begin(Returned);
        _session.End();
    }

    private bool Go(GameManager gm) {
        var pd = PlayerData.instance;
        var scene = pd.GetString("respawnScene");
        var marker = pd.GetString("respawnMarkerName");
        Log.Info($"Volver al último banco: {scene} ({marker})");
        if (scene != gm.sceneName) {
            // El punto solo se conoce con la sala cargada: se busca antes de que el juego coloque ahí al caballero
            return _travel.Begin(scene, Vector3.zero, _ => Settle(Arrival(marker)), () => Arrival(marker));
        }

        // En la misma sala no se inventa otro sitio: si el banco no está, no se mueve
        var bench = FindMarker(marker);
        if (bench == null) {
            Log.Warn($"Volver al último banco: {marker} no está en {scene}");
            return false;
        }

        Knight.Instance.transform.position = Settle(Ground(bench.position));
        var cameras = GameCameras.instance;
        if (cameras != null && cameras.cameraController != null) {
            cameras.cameraController.PositionToHero(true);
        }

        return true;
    }

    /// <summary>Quieto, y con la reaparición tras pinchos en ese punto. Devuelve el mismo punto.</summary>
    private static Vector3 Settle(Vector3 position) {
        var hero = Knight.Instance;
        var body = hero.GetComponent<Rigidbody2D>();
        if (body != null) {
            body.velocity = Vector2.zero;
        }

        hero.SetHazardRespawn(position, hero.cState.facingRight);
        return position;
    }

    /// <summary>Con la sala ya cargada: el suelo del banco o, si ya no existe, otro punto seguro de la sala.</summary>
    private static Vector3 Arrival(string marker) {
        var bench = FindMarker(marker);
        if (bench != null) {
            return Ground(bench.position);
        }

        Log.Warn($"Volver al último banco: {marker} no está en la sala; se busca otro punto");
        var other = FindMarker(null);
        if (other != null) {
            return Ground(other.position);
        }

        foreach (var gate in HKMultiplayer.Util.Compat.FindObjectsByType<TransitionPoint>(FindObjectsSortMode.None)) {
            if (gate.respawnMarker != null && InActiveScene(gate.gameObject)) {
                return Ground(gate.respawnMarker.transform.position);
            }
        }

        return Knight.Instance.transform.position;
    }

    /// <summary>
    /// El punto de reaparición con ese nombre (o cualquiera, con null) en la sala activa. Casi todos los bancos se llaman
    /// igual, así que se mira la sala: al llegar, los de la sala anterior pueden seguir ahí.
    /// </summary>
    private static Transform FindMarker(string name) {
        foreach (var marker in GameObject.FindGameObjectsWithTag(RespawnTag)) {
            if ((name == null || marker.name == name) && InActiveScene(marker)) {
                return marker.transform;
            }
        }

        return null;
    }

    /// <summary>De la sala activa o de una de sus partes (el juego carga algunas aparte, con el mismo principio de nombre).</summary>
    private static bool InActiveScene(GameObject item) =>
        item.scene.name != null &&
        item.scene.name.StartsWith(UnitySceneManager.GetActiveScene().name, StringComparison.Ordinal);

    /// <summary>De pie en el suelo bajo ese punto, como coloca el juego al reaparecer (sin suelo, el punto tal cual).</summary>
    private static Vector3 Ground(Vector3 point) {
        var hero = Knight.Instance;
        var body = hero.GetComponent<BoxCollider2D>();
        var ground = Physics2D.Raycast(point, Vector2.down, GroundReach, TerrainMask);
        var height = body != null && body.enabled && ground.collider != null
            ? ground.point.y + body.bounds.extents.y - body.offset.y + 0.01f
            : point.y;
        return new Vector3(point.x, height, hero.transform.position.z);
    }

    private void OnReturned(SessionPlayer from, PacketReader reader) {
        if (_session == null || !HostSettings.Current.BenchReturn) {
            return;
        }

        Log.Info($"{from.Name} volvió a su último banco");
        if (HostSettings.Current.ShowNotices) {
            Notice.Show(Lang.F("{0} volvió a su último banco", "{0} returned to their last bench", from.Name), 4f);
        }
    }

    /// <summary>Resumen en texto de su estado.</summary>
    public string Describe() {
        var pd = PlayerData.instance;
        var scene = GameManager.instance != null ? GameManager.instance.sceneName ?? string.Empty : string.Empty;
        return $"banco={pd?.GetString("respawnScene")}/{pd?.GetString("respawnMarkerName")} " +
               $"permitido={HostSettings.Current.BenchReturn} pelea={InFight(scene)} pendiente={_pending} " +
               $"viaje={_travel.Active} impide={Refusal() ?? "-"}";
    }
}
