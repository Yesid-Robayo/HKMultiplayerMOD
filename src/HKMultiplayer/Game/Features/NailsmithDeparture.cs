using HKMultiplayer.Util;
using Modding;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Las mejoras del aguijón y el Forjador de aguijones, en el estado que el juego espera.
/// <para>El Forjador se va de su sala con la cuarta mejora: su última charla pone <c>nailsmithCliff</c>, y con eso su FSM
/// ya no lo enseña en la sala. En el cooperativo un personaje puede llegar a las 4 mejoras sin esa charla («Ponerse al
/// nivel del host» o «Compartir objetos»): el Forjador seguía en su sala y, al hablarle, su «Conversation Control» se
/// quedaba en «Offer Type» (solo sigue con 0 a 3 mejoras) con el caballero sin control. Con 4 mejoras se le pone
/// <c>nailsmithCliff</c> como si hubiera hecho la charla: el Forjador lo espera en el acantilado, igual que tras la
/// cuarta mejora normal.</para>
/// <para>Y nunca más de 4 mejoras: si las 4 llegaban de un compañero a mitad de la charla de compra, el +1 de la charla
/// («Upgrade», <c>IncrementPlayerDataInt</c>) dejaba 5. Con 5, el inventario se quedaba en «Set Nail Convo» (su
/// IntSwitch va de 0 a 4) antes de encender el cursor: sin cursor ni descripción, y el aguijón dibujado como el viejo
/// (<c>InvNailSprite</c>, caso por defecto). Mapa y amuletos iban bien. Reporte de Discord del 18 y 20/12.</para>
/// </summary>
internal sealed class NailsmithDeparture {
    private const string UpgradesField = "nailSmithUpgrades";
    private const string LeftField = "nailsmithCliff";
    private const int FinalUpgrade = 4;

    /// <summary>La sala del Forjador: dentro no se toca, la cuarta charla lo pone ella (y su FSM ya decidió al cargar).</summary>
    private const string SmithRoom = "Room_nailsmith";

    private static bool _hooked;
    private float _nextCheck;

    public NailsmithDeparture() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        // Pasa por aquí todo SetInt e IncrementInt del juego (también el +1 de la charla del Forjador)
        ModHooks.SetPlayerIntHook += CapUpgrades;
    }

    private static int CapUpgrades(string name, int value) {
        if (value <= FinalUpgrade || name != UpgradesField) {
            return value;
        }

        Log.Warn($"Forjador: se pedían {value} mejoras del aguijón; se dejan en {FinalUpgrade} (el juego no tiene más)");
        return FinalUpgrade;
    }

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

        // Un personaje que ya llegó a 5 (antes de este arreglo): su inventario vuelve a tener cursor
        var upgrades = pd.GetInt(UpgradesField);
        if (upgrades > FinalUpgrade) {
            pd.SetInt(UpgradesField, FinalUpgrade);
            Log.Warn($"Forjador: este personaje tenía {upgrades} mejoras del aguijón; se dejan en {FinalUpgrade}");
            upgrades = FinalUpgrade;
        }

        if (upgrades >= FinalUpgrade && !pd.GetBool(LeftField)) {
            pd.SetBool(LeftField, true);
            Log.Info("Forjador: este personaje tiene las 4 mejoras sin su última charla; se va de su sala como tras ella");
        }
    }
}
