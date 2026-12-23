using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Pared que se mueve en la copia (las del Coliseo) siguiendo la posición del PC que la lleva, con la física y nunca a
/// saltos. La pared mide 1,9 y avanza a 28 por segundo: colocada en cada fotograma donde tocaba, con un tirón o paquetes
/// perdidos pasaba de un lado al otro del caballero sin tocarlo, y este quedaba fuera de la arena. Aquí avanza en cada paso
/// de la física como mucho <see cref="MaxSpeed"/>, menos que su grosor, y por eso siempre lo empuja, como la del juego.
/// </summary>
internal sealed class SweptWall : MonoBehaviour {
    /// <summary>Algo más que la velocidad de la pared del juego, para alcanzar a la del otro PC tras un tirón.</summary>
    private const float MaxSpeed = 36f;

    /// <summary>Diferencia desde la que otro (un paso de su FSM) la ha movido y se devuelve a su sitio.</summary>
    private const float MovedByOther = 0.01f;

    private Rigidbody2D _body;
    private PlayMakerFSM _fsm;
    private Vector2 _at;
    private Vector2 _target;
    private bool _following;
    private bool _placed;
    private int _lastFollowFrame;

    /// <summary>La pared <paramref name="wall"/> (el cuerpo que choca) de la FSM que la mueve en el juego.</summary>
    public static SweptWall On(Transform wall, PlayMakerFSM fsm) {
        var swept = wall.GetComponent<SweptWall>() ?? wall.gameObject.AddComponent<SweptWall>();
        swept._body = wall.GetComponent<Rigidbody2D>();
        swept._fsm = fsm;
        return swept;
    }

    /// <summary>
    /// Va hacia esa posición local. Se llama en cada fotograma mientras la lleva otro PC; al dejar de llamarse, la pared
    /// vuelve a ser de su FSM. La primera vez en la sala se coloca sin más: quien entra a mitad no la ve cruzar la arena.
    /// </summary>
    public void Follow(Vector2 localTarget) {
        _target = localTarget;
        _lastFollowFrame = Time.frameCount;
        if (_following) {
            return;
        }

        _following = true;
        _at = _placed ? (Vector2) transform.localPosition : localTarget;
        _placed = true;
        Place();
    }

    /// <summary>La lleva este PC: la FSM sigue desde donde está, con la velocidad de su estado si se estaba moviendo.</summary>
    public void Release() {
        if (!_following) {
            return;
        }

        _following = false;
        if (_body == null || _fsm == null) {
            return;
        }

        var speed = _fsm.ActiveStateName switch {
            "Move In" => _fsm.FsmVariables.FindFsmVector2("In Speed"),
            "Move Out" => _fsm.FsmVariables.FindFsmVector2("Out Speed"),
            _ => null
        };
        _body.velocity = speed?.Value ?? Vector2.zero;
    }

    private void FixedUpdate() {
        if (!_following) {
            return;
        }

        // Por fotogramas y no por tiempo: en un tirón largo pasan muchos pasos de la física sin que nadie la suelte
        if (Time.frameCount - _lastFollowFrame > 2) {
            Release();
            return;
        }

        Place();
        var next = Vector2.MoveTowards(_at, _target, MaxSpeed * Time.fixedDeltaTime);
        if (_body != null) {
            var parent = transform.parent;
            Vector2 step = parent == null ? next - _at : parent.TransformVector(next - _at);
            _body.velocity = step / Time.fixedDeltaTime;
        }

        _at = next;
    }

    /// <summary>Su FSM también la coloca (al llegar y al acabar de temblar), antes de que aquí haya llegado.</summary>
    private void LateUpdate() {
        if (_following) {
            Place();
        }
    }

    private void Place() {
        var local = transform.localPosition;
        if (((Vector2) local - _at).sqrMagnitude > MovedByOther * MovedByOther) {
            transform.localPosition = new Vector3(_at.x, _at.y, local.z);
        }
    }
}
