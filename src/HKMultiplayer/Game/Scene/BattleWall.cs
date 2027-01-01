using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Pared invisible que una batalla enciende junto a su reja (la de la segunda Hornet rellena el pozo de entrada). En el juego
/// nadie puede estar ahí al encenderse, pero en el cooperativo sí quien llega detrás: la física lo echaba por el lado más
/// cercano de la caja, y desde el centro del pozo ese lado era bajo el suelo. Aquí deja de ser sólida para el caballero de este
/// PC mientras lo tenga dentro o esté cruzando la reja; para los enemigos lo sigue siendo una copia suya.
/// </summary>
internal sealed class BattleWall : MonoBehaviour {
    /// <summary>Lo que el caballero ha de estar metido en la pared: apoyado en ella no cuenta.</summary>
    private const float Inside = 0.05f;

    /// <summary>La caja de la pared.</summary>
    public BoxCollider2D Box { get; private set; }

    private GameObject _blocker;
    private bool _gateOpen;
    private bool _open;

    /// <summary>La de esa caja: un mismo objeto puede llevar varias (el de la segunda Hornet tiene tres), cada una con la suya.</summary>
    public static BattleWall On(BoxCollider2D wall) {
        foreach (var known in wall.GetComponents<BattleWall>()) {
            if (known.Box == wall) {
                return known;
            }
        }

        var added = wall.gameObject.AddComponent<BattleWall>();
        added.Box = wall;
        added.Refresh();
        return added;
    }

    /// <summary>El caballero de este PC está cruzando la reja de al lado, o ya no.</summary>
    public void OpenForGate(bool open) {
        _gateOpen = open;
        Refresh();
    }

    /// <summary>En cuanto la batalla la enciende, antes de que la física empuje a nadie.</summary>
    private void OnEnable() => Refresh();

    /// <summary>Sus medidas, para el registro.</summary>
    public string Describe() {
        FsmStateSync.GateExtent(Box, out var width, out var height);
        var center = Box.transform.TransformPoint(Box.offset);
        return $"{name}, x de {center.x - width * 0.5f:0.0} a {center.x + width * 0.5f:0.0}, " +
               $"y de {center.y - height * 0.5f:0.0} a {center.y + height * 0.5f:0.0}";
    }

    private void FixedUpdate() => Refresh();

    private void Refresh() {
        if (Box == null) {
            return;
        }

        var hero = Knight.Instance;
        var open = _gateOpen || hero != null && Holds(hero.GetComponent<Collider2D>());
        if (open == _open) {
            return;
        }

        _open = open;
        Box.enabled = !open;
        if (_blocker != null) {
            Destroy(_blocker);
            _blocker = null;
        }

        if (open && hero != null && FsmStateSync.EnemyOnlyLayer(hero.gameObject.layer) is var layer and >= 0) {
            _blocker = FsmStateSync.CopyForEnemies(Box, layer);
        }
    }

    /// <summary>Con la forma de la pared: apagada, <c>bounds</c> queda en cero.</summary>
    private bool Holds(Collider2D hero) {
        if (hero == null || !hero.enabled) {
            return false;
        }

        FsmStateSync.GateExtent(Box, out var width, out var height);
        var center = Box.transform.TransformPoint(Box.offset);
        var knight = hero.bounds;
        return Mathf.Abs(knight.center.x - center.x) < width * 0.5f + knight.extents.x - Inside &&
               Mathf.Abs(knight.center.y - center.y) < height * 0.5f + knight.extents.y - Inside;
    }
}
