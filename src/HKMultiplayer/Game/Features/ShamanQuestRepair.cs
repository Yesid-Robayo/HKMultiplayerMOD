using HKMultiplayer.Util;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Repara la misión de la chamana del Montículo Ancestral (la que da Espíritu Vengativo) en personajes de antes de la
/// 0.52.2. Hasta entonces su estado (<c>shaman</c>) era del mundo: cuando un jugador recogía el hechizo, a los demás les
/// llegaba la misión avanzada sin el hechizo, y la chamana ya no se lo daba. Al entrar en un mundo cooperativo, a quien
/// no tiene el hechizo y tiene la misión empezada se le pone al principio: la chamana vuelve a recibirlo y a invocarlo.
/// También con 1 o 2 (invocado y sin recoger): así no depende de que el hechizo flotante siga en la sala; quien lo dejó
/// ahí a propósito solo vuelve a oír a la chamana.
/// </summary>
internal sealed class ShamanQuestRepair {
    private const string QuestField = "shaman";
    private const string SpellField = "fireballLevel";

    /// <summary>Si ya se miró este personaje desde que se cargó la partida.</summary>
    private bool _checked;

    /// <summary>Cada frame: mira una sola vez por partida cargada.</summary>
    public void Update(string scene) {
        var pd = PlayerData.instance;
        if (pd == null || scene.Length == 0) {
            // Cargando o en el menú: al volver se mira de nuevo
            _checked = false;
            return;
        }

        if (_checked || World.CoopSaves.ActiveWorld == null) {
            return;
        }

        _checked = true;
        var quest = pd.GetInt(QuestField);
        if (pd.GetInt(SpellField) == 0 && quest > 0) {
            pd.SetInt(QuestField, 0);
            Log.Info($"Chamana: misión en {quest} sin Espíritu Vengativo (la recogió un compañero); se pone al principio");
        }
    }

    /// <summary>Al salir de la sesión: la próxima partida se mira de nuevo.</summary>
    public void Reset() {
        _checked = false;
    }
}
