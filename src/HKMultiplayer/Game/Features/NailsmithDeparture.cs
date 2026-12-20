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

    /// <summary>
    /// La sala del Forjador: dentro no se pone <c>nailsmithCliff</c> (la cuarta charla lo pone ella, y su FSM ya decidió al
    /// cargar); ahí se mira su charla (<see cref="FinishStuckOffer"/>).
    /// </summary>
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

    /// <summary>La charla del Forjador en la sala cargada (null fuera de su sala o si ya se fue).</summary>
    private PlayMakerFSM _conversation;

    private string _conversationScene = string.Empty;

    /// <summary>Cada frame (mira cada segundo, o cada cuarto de segundo en la sala del Forjador, sin crear memoria).</summary>
    public void Update(string scene) {
        if (Time.unscaledTime < _nextCheck) {
            return;
        }

        var pd = PlayerData.instance;
        var inRoom = scene == SmithRoom;
        _nextCheck = Time.unscaledTime + (inRoom ? 0.25f : 1f);
        if (pd == null || scene.Length == 0 || World.CoopSaves.ActiveWorld == null) {
            return;
        }

        if (inRoom) {
            FinishStuckOffer(pd, scene);
            return;
        }

        _conversationScene = string.Empty;
        _conversation = null;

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

    /// <summary>
    /// Dentro de la cabaña: si las 4 mejoras llegaron con el jugador ya dentro (o el Forjador seguía ahí por otra causa),
    /// al hablarle su charla llega a «Offer Type», que no sabe seguir con 4. Se pasa a «Complete Convo», que con 4 da su
    /// despedida de la cuarta mejora, funde a negro, pone <c>nailsmithCliff</c> y lo saca de la sala, como en el juego.
    /// </summary>
    private void FinishStuckOffer(PlayerData pd, string scene) {
        if (_conversationScene != scene) {
            _conversationScene = scene;
            _conversation = null;
            var smith = GameObject.Find("Nailsmith");
            if (smith != null) {
                foreach (var fsm in smith.GetComponents<PlayMakerFSM>()) {
                    if (fsm.FsmName == "Conversation Control") {
                        _conversation = fsm;
                    }
                }
            }
        }

        if (_conversation == null || _conversation.ActiveStateName != "Offer Type" ||
            pd.GetInt(UpgradesField) < FinalUpgrade) {
            return;
        }

        _conversation.SetState("Complete Convo");
        Log.Info("Forjador: la charla llegó a su oferta con las 4 mejoras ya hechas; sigue con su despedida");
    }
}
