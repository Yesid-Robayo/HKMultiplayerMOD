using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// El Forjador de aguijones se va de su sala con la cuarta mejora: su última charla pone <c>nailsmithCliff</c>, y con eso
/// su FSM ya no lo enseña en la sala. En el cooperativo un personaje puede llegar a las 4 mejoras sin esa charla
/// («Igualar el nivel del host» o «Compartir objetos»): el Forjador seguía en su sala y, al hablarle, su
/// «Conversation Control» se quedaba en «Offer Type» (solo sigue con 0 a 3 mejoras) con el caballero sin control. Con 4
/// mejoras se le pone <c>nailsmithCliff</c> como si hubiera hecho la charla: el Forjador lo espera en el acantilado, igual
/// que tras la cuarta mejora normal. También arregla el personaje que ya llegó así (reporte de Discord del 20/12).
/// </summary>
internal sealed class NailsmithDeparture {
    private const string UpgradesField = "nailSmithUpgrades";
    private const string LeftField = "nailsmithCliff";
    private const int FinalUpgrade = 4;

    /// <summary>La sala del Forjador: dentro no se toca, la cuarta charla lo pone ella (y su FSM ya decidió al cargar).</summary>
    private const string SmithRoom = "Room_nailsmith";

    private float _nextCheck;

    /// <summary>Cada frame (mira cada segundo, sin crear memoria).</summary>
    public void Update(string scene) {
        if (Time.unscaledTime < _nextCheck) {
            return;
        }

        _nextCheck = Time.unscaledTime + 1f;
        var pd = PlayerData.instance;
        if (pd == null || scene.Length == 0 || scene == SmithRoom || World.CoopSaves.ActiveWorld == null) {
            return;
        }

        if (pd.GetInt(UpgradesField) >= FinalUpgrade && !pd.GetBool(LeftField)) {
            pd.SetBool(LeftField, true);
            Log.Info("Forjador: este personaje tiene las 4 mejoras sin su última charla; se va de su sala como tras ella");
        }
    }
}
