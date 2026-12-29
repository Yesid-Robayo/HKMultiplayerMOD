using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Identificador de un objeto de la sala igual en todos los PCs: huella de su ruta en la jerarquía (nombre de la escena
/// y, por cada nivel, nombre e índice entre sus hermanos). Crea memoria: usar al buscar objetos, no cada frame.
/// <para>El índice entre hermanos cambia durante la partida (un enemigo de la raíz que muere se destruye; EnemySync suelta
/// piezas de su padre). Por eso, con partida activa, al cargarse cada sala se apunta la huella de lo que se sincroniza por
/// su ruta (<see cref="StableHash"/>): antes, una estalactita que caía después de morir un enemigo de la raíz tenía otra
/// huella que la apuntada al cargar y no caía en el otro PC, y el botín salía con otra semilla.</para>
/// </summary>
internal static class ScenePaths {
    private static readonly StringBuilder Path = new();

    /// <summary>Huella de cada objeto apuntada al cargarse su sala.</summary>
    private static readonly Dictionary<Transform, uint> Stable = new();

    /// <summary>Componentes cuyos objetos se identifican por su ruta (sincronizados en alguna capa).</summary>
    private static readonly HashSet<string> TrackedTypes = new() {
        "PlayMakerFSM", "HealthManager", "StalactiteControl", "BigCentipede", "GeoRock", "Breakable", "BreakableObject",
        "BreakablePole", "BreakablePoleSimple", "BreakableInfectedVine", "VinePlatformCut", "GlobControl", "GrassCut",
        "Grass", "GrassSpriteBehaviour", "HealthCocoon"
    };

    private static readonly List<MonoBehaviour> Behaviours = new();
    private static readonly List<Animator> Animators = new();
    private static readonly List<GameObject> Roots = new();
    private static readonly List<Transform> Dead = new();
    private static bool _hooked;

    /// <summary>Con partida: se apuntan las huellas al cargar cada sala. Sin ella no se hace nada.</summary>
    public static bool Enabled { get; set; }

    public static void InstallHooks() {
        if (_hooked) {
            return;
        }

        _hooked = true;
        UnitySceneManager.sceneLoaded += (scene, _) => {
            if (Enabled && scene.buildIndex >= 0) {
                Remember(scene);
            }
        };
        UnitySceneManager.sceneUnloaded += _ => Prune();
    }

    /// <summary>Huella apuntada al cargar la sala; si el objeto no estaba entonces (creado después), la de ahora.</summary>
    public static uint StableHash(Transform transform) =>
        transform != null && Stable.TryGetValue(transform, out var hash) ? hash : Hash(transform);

    /// <summary>
    /// Huella FNV-1a de un texto. Igual en todos los PCs y versiones de Mono, a diferencia de `string.GetHashCode`, que
    /// .NET no promete estable.
    /// </summary>
    public static uint Fnv(string text) {
        var hash = 2166136261u;
        foreach (var c in text) {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }

    public static uint Hash(Transform transform) {
        Path.Length = 0;
        for (var t = transform; t != null; t = t.parent) {
            Path.Insert(0, t.GetSiblingIndex()).Insert(0, '#').Insert(0, t.name).Insert(0, '/');
        }

        Path.Insert(0, transform.gameObject.scene.name);
        var hash = 2166136261u;
        for (var i = 0; i < Path.Length; i++) {
            hash = (hash ^ Path[i]) * 16777619u;
        }

        return hash;
    }

    /// <summary>
    /// Si es algo creado durante la partida y suelto en la sala (la línea del teletransporte del Tirano de Almas): su lugar entre
    /// los objetos de la raíz es distinto en cada PC y su huella no sirve para encontrarlo en otro.
    /// </summary>
    public static bool IsLoose(Transform transform) =>
        transform != null && !Stable.ContainsKey(transform) && transform.root.name.EndsWith("(Clone)", StringComparison.Ordinal);

    /// <summary>
    /// Todos los objetos de las salas cargadas por su huella, la misma que <see cref="StableHash"/>. Baja por la jerarquía y
    /// sigue la huella del padre: rehacer la ruta de cada objeto creaba tanta memoria que limpiarla paraba el juego.
    /// </summary>
    public static void Fill(Dictionary<uint, GameObject> table) {
        for (var i = 0; i < UnitySceneManager.sceneCount; i++) {
            var scene = UnitySceneManager.GetSceneAt(i);
            if (!scene.isLoaded || scene.buildIndex < 0) {
                continue;
            }

            Roots.Clear();
            scene.GetRootGameObjects(Roots);
            var start = Append(2166136261u, scene.name);
            foreach (var root in Roots) {
                Fill(table, root.transform, start, root.transform.GetSiblingIndex());
            }

            Roots.Clear();
        }
    }

    private static void Fill(Dictionary<uint, GameObject> table, Transform transform, uint parent, int index) {
        var hash = Append(Append(parent, '/'), transform.name);
        hash = AppendNumber(Append(hash, '#'), index);
        // Lo apuntado al cargar va antes: el lugar de otro que se movió puede coincidir con el suyo
        if (Stable.TryGetValue(transform, out var stable)) {
            table[stable] = transform.gameObject;
        } else if (!table.ContainsKey(hash)) {
            table[hash] = transform.gameObject;
        }

        for (var i = 0; i < transform.childCount; i++) {
            Fill(table, transform.GetChild(i), hash, i);
        }
    }

    private static uint Append(uint hash, char c) => (hash ^ c) * 16777619u;

    private static uint Append(uint hash, string text) {
        foreach (var c in text) {
            hash = Append(hash, c);
        }

        return hash;
    }

    private static uint AppendNumber(uint hash, int number) {
        if (number >= 10) {
            hash = AppendNumber(hash, number / 10);
        }

        return Append(hash, (char) ('0' + number % 10));
    }

    private static void Remember(UnityEngine.SceneManagement.Scene scene) {
        Roots.Clear();
        scene.GetRootGameObjects(Roots);
        foreach (var root in Roots) {
            Behaviours.Clear();
            root.GetComponentsInChildren(true, Behaviours);
            foreach (var behaviour in Behaviours) {
                if (behaviour != null && TrackedTypes.Contains(behaviour.GetType().Name)) {
                    Note(behaviour.transform);
                }
            }

            Animators.Clear();
            root.GetComponentsInChildren(true, Animators);
            foreach (var animator in Animators) {
                Note(animator.transform);
            }
        }

        Roots.Clear();
        Behaviours.Clear();
        Animators.Clear();
    }

    private static void Note(Transform transform) {
        if (!Stable.ContainsKey(transform)) {
            Stable[transform] = Hash(transform);
        }
    }

    /// <summary>Quita los objetos ya destruidos (sus salas se descargaron).</summary>
    private static void Prune() {
        Dead.Clear();
        foreach (var transform in Stable.Keys) {
            if (transform == null) {
                Dead.Add(transform);
            }
        }

        foreach (var transform in Dead) {
            Stable.Remove(transform);
        }

        Dead.Clear();
    }

    /// <summary>Al empezar la partida: las salas ya cargadas.</summary>
    public static void RememberLoaded() {
        for (var i = 0; i < UnitySceneManager.sceneCount; i++) {
            var scene = UnitySceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.buildIndex >= 0) {
                Remember(scene);
            }
        }
    }

    /// <summary>Al cerrar la partida.</summary>
    public static void Clear() => Stable.Clear();
}
