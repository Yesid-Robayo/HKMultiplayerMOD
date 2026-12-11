using System;
using System.Collections;
using System.Collections.Generic;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace HKMultiplayer.Game;

/// <summary>
/// Versiones del mod: al abrir el juego se mira en GitHub cuál es la más nueva publicada y, si es más nueva que la
/// instalada, se avisa en el menú principal y Multijugador ofrece descargarla (todos tienen que llevar la misma versión
/// para jugar juntos). También se avisa la primera vez que se abre una versión recién instalada, con sus novedades.
/// <para>Una sola consulta por sesión, sin datos del jugador (solo la lista pública de versiones); se puede desactivar en
/// Multijugador (<see cref="Settings.GlobalSettings.CheckForUpdates"/>).</para>
/// </summary>
internal static class UpdateCheck {
    /// <summary>Página de las versiones (para descargar a mano).</summary>
    public const string ReleasesPage = "https://github.com/Yesid-Robayo/HKMultiplayerMOD/releases";

    /// <summary>Tope de la lista de versiones (20 releases con sus notas ocupan unos 100 KB).</summary>
    private const int MaxListBytes = 4 * 1024 * 1024;

    // Todas se publican como pre-release, así que no sirve "latest": se mira la lista
    private const string ReleasesApi = "https://api.github.com/repos/Yesid-Robayo/HKMultiplayerMOD/releases?per_page=20";

    private const int TimeoutSeconds = 10;

    /// <summary>Tras llegar al menú principal, lo que se espera para avisar (el título aún está apareciendo).</summary>
    private const float AnnounceDelay = 2f;

    /// <summary>La versión publicada más nueva (sin la "v"), o null si no se sabe (sin consultar, sin red...).</summary>
    public static string Latest {
        get => _latest;
        private set {
            _latest = value;
            // Se compara una vez al saberla: comparar versiones crea memoria y Update lo preguntaba cada frame
            _newerAvailable = value != null && IsNewer(value, HKMultiplayerMod.Version);
        }
    }

    private static string _latest;
    private static bool _newerAvailable;

    /// <summary>La página de esa versión.</summary>
    public static string LatestUrl { get; private set; }

    /// <summary>Si hay una versión publicada más nueva que la instalada.</summary>
    public static bool NewerAvailable => _newerAvailable;

    /// <summary>Si es la primera vez que se abre esta versión (se acaba de instalar o actualizar).</summary>
    public static bool JustUpdated { get; private set; }

    /// <summary>La versión que había antes (vacía si se actualizó desde una que no la apuntaba).</summary>
    public static string PreviousVersion { get; private set; } = string.Empty;

    /// <summary>La página con las novedades de la versión instalada.</summary>
    public static string CurrentNotesUrl => $"{ReleasesPage}/tag/v{HKMultiplayerMod.Version}";

    /// <summary>Cambió algo de lo de arriba (llegó la respuesta).</summary>
    public static event Action Changed;

    private static bool _begun;
    private static bool _checking;
    private static bool _announcedUpdate;
    private static bool _announcedNewer;
    private static float _atMenuSince = -1f;

    /// <summary>Al cargar el mod: apunta la versión y, si está activado, consulta GitHub.</summary>
    public static void Begin(MonoBehaviour host) {
        if (_begun) {
            return;
        }

        _begun = true;
        Updater.CleanUp();
        var settings = HKMultiplayerMod.Settings;
        var previous = settings.LastRunVersion ?? string.Empty;
        // Sin versión apuntada pero con ajustes de antes: viene de una versión anterior a esto (0.23.0 o menos)
        if (previous != HKMultiplayerMod.Version && (previous.Length > 0 || HKMultiplayerMod.SettingsFromFile)) {
            JustUpdated = true;
            PreviousVersion = previous;
        }

        if (previous != HKMultiplayerMod.Version) {
            settings.LastRunVersion = HKMultiplayerMod.Version;
            HKMultiplayerMod.SaveSettings();
        }

        if (JustUpdated) {
            Log.Info($"HKMultiplayer actualizado a {HKMultiplayerMod.Version}" +
                     (PreviousVersion.Length > 0 ? $" (antes {PreviousVersion})" : string.Empty));
        }

        if (settings.CheckForUpdates) {
            host.StartCoroutine(Fetch());
        }
    }

    /// <summary>Consulta otra vez (al activar la opción en Multijugador).</summary>
    public static void CheckAgain(MonoBehaviour host) {
        if (!_checking && HKMultiplayerMod.Settings.CheckForUpdates) {
            host.StartCoroutine(Fetch());
        }
    }

    /// <summary>Archivos publicados con la versión más nueva (nombre → dirección de descarga), para <see cref="Updater"/>.</summary>
    public static IReadOnlyDictionary<string, string> LatestAssets { get; private set; } = new Dictionary<string, string>();

    /// <summary>
    /// La lista de versiones: la de GitHub o la de <see cref="Settings.GlobalSettings.ReleasesFeed"/> si es válida (https, o
    /// http solo en este PC).
    /// </summary>
    public static string Feed {
        get {
            var custom = HKMultiplayerMod.Settings.ReleasesFeed?.Trim();
            return !string.IsNullOrEmpty(custom) && IsAllowedUrl(custom) ? custom : ReleasesApi;
        }
    }

    /// <summary>Dirección que se puede descargar: https, o http a este mismo PC.</summary>
    public static bool IsAllowedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1");

    private static IEnumerator Fetch() {
        _checking = true;
        using var request = UnityWebRequest.Get(Feed);
        request.SetRequestHeader("User-Agent", "HKMultiplayer/" + HKMultiplayerMod.Version);
        request.SetRequestHeader("Accept", "application/vnd.github+json");
        request.timeout = TimeoutSeconds;
        yield return request.SendWebRequest();
        _checking = false;

        if (request.result != UnityWebRequest.Result.Success) {
            Log.Info($"No se pudo buscar actualizaciones: {request.error}");
            yield break;
        }

        if (request.downloadHandler.data == null || request.downloadHandler.data.Length > MaxListBytes) {
            Log.Info("No se pudo buscar actualizaciones: respuesta vacía o demasiado grande");
            yield break;
        }

        try {
            string best = null;
            string bestUrl = null;
            JToken bestRelease = null;
            foreach (var release in JArray.Parse(request.downloadHandler.text)) {
                if (release["draft"]?.Value<bool>() == true) {
                    continue;
                }

                var tag = release["tag_name"]?.Value<string>()?.TrimStart('v', 'V');
                if (tag != null && Version.TryParse(tag, out _) && (best == null || IsNewer(tag, best))) {
                    best = tag;
                    bestUrl = release["html_url"]?.Value<string>();
                    bestRelease = release;
                }
            }

            var assets = new Dictionary<string, string>();
            if (bestRelease?["assets"] is JArray list) {
                foreach (var asset in list) {
                    var name = asset["name"]?.Value<string>();
                    var url = asset["browser_download_url"]?.Value<string>();
                    if (!string.IsNullOrEmpty(name) && url != null && IsAllowedUrl(url)) {
                        assets[name] = url;
                    }
                }
            }

            LatestAssets = assets;
            Latest = best;
            // El botón «Descargar» solo abre la página de releases del mod, venga de donde venga la lista
            LatestUrl = bestUrl != null && bestUrl.StartsWith(ReleasesPage + "/", StringComparison.Ordinal) ? bestUrl : ReleasesPage;
            Log.Info(best == null ? "Sin versiones publicadas en GitHub"
                : NewerAvailable ? $"Hay una versión nueva de HKMultiplayer: {best} (instalada {HKMultiplayerMod.Version})"
                : $"HKMultiplayer {HKMultiplayerMod.Version} es la versión más nueva");
        } catch (Exception e) when (e is JsonException or InvalidCastException or FormatException or ArgumentException) {
            Log.Info($"No se pudo leer la lista de versiones: {e.Message}");
        }

        Changed?.Invoke();
    }

    /// <summary>Cada frame: en el menú principal, avisa de la actualización recién hecha o de la versión nueva.</summary>
    public static void Update() {
        if (_announcedUpdate && (_announcedNewer || !NewerAvailable)) {
            return;
        }

        var gm = GameManager.instance;
        var atMenu = gm != null && gm.gameState == GlobalEnums.GameState.MAIN_MENU && HeroController.instance == null &&
                     UIManager.instance != null && UIManager.instance.menuState == GlobalEnums.MainMenuState.MAIN_MENU;
        if (!atMenu) {
            _atMenuSince = -1f;
            return;
        }

        if (_atMenuSince < 0f) {
            _atMenuSince = Time.unscaledTime;
        }

        if (Time.unscaledTime - _atMenuSince < AnnounceDelay) {
            return;
        }

        if (!_announcedUpdate) {
            _announcedUpdate = true;
            if (JustUpdated) {
                Notice.Show(Lang.F("HKMultiplayer se actualizó a la {0}. Novedades en Multijugador.", "HKMultiplayer was updated to {0}. What's new: in Multiplayer.", HKMultiplayerMod.Version), 8f);
                // El de la versión nueva, si lo hay, cuando acabe este
                _atMenuSince = Time.unscaledTime + 8f;
                return;
            }
        }

        if (!_announcedNewer && NewerAvailable) {
            _announcedNewer = true;
            Notice.Show(Updater.Available
                ? Lang.F("Hay una versión nueva de HKMultiplayer: {0} (tienes la {1}). Actualízala desde Multijugador.", "A new HKMultiplayer version is out: {0} (you have {1}). Update from Multiplayer.", Latest, HKMultiplayerMod.Version)
                : Lang.F("Hay una versión nueva de HKMultiplayer: {0} (tienes la {1}). Descárgala en Multijugador.", "A new HKMultiplayer version is out: {0} (you have {1}). Get it in Multiplayer.", Latest, HKMultiplayerMod.Version), 10f);
        }
    }

    /// <summary>Como si GitHub hubiera dicho que la más nueva es esa.</summary>
    public static void TestSetLatest(string version) {
        Latest = version;
        LatestUrl = $"{ReleasesPage}/tag/v{version}";
        _announcedNewer = false;
        _atMenuSince = -1f;
        Changed?.Invoke();
    }

    /// <summary>Si la versión <paramref name="a"/> es más nueva que <paramref name="b"/> ("0.25.0" &gt; "0.24.1").</summary>
    public static bool IsNewer(string a, string b) =>
        Version.TryParse(a, out var left) && Version.TryParse(b, out var right) && left > right;
}
