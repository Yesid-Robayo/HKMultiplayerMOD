using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace UnityEngine {
    public enum FindObjectsInactive { Exclude, Include }

    public enum FindObjectsSortMode { None, InstanceID }
}

namespace HKMultiplayer.Util {
    /// <summary>Lo que Unity 6 tiene con otro nombre que Unity 2020 (Hollow Knight 1.5.78).</summary>
    internal static class Compat {
        public static T[] FindObjectsByType<T>(FindObjectsSortMode sort) where T : UnityEngine.Object =>
            UnityEngine.Object.FindObjectsOfType<T>();

        public static T[] FindObjectsByType<T>(FindObjectsInactive inactive, FindObjectsSortMode sort) where T : UnityEngine.Object =>
            UnityEngine.Object.FindObjectsOfType<T>(inactive == FindObjectsInactive.Include);

        public static UnityEngine.Object[] FindObjectsByType(Type type, FindObjectsInactive inactive, FindObjectsSortMode sort) =>
            UnityEngine.Object.FindObjectsOfType(type, inactive == FindObjectsInactive.Include);

        public static UnityEngine.Object[] FindObjectsByType(Type type, FindObjectsSortMode sort) =>
            UnityEngine.Object.FindObjectsOfType(type);

        public static T FindFirstObjectByType<T>() where T : UnityEngine.Object => UnityEngine.Object.FindObjectOfType<T>();

        public static T FindFirstObjectByType<T>(FindObjectsInactive inactive) where T : UnityEngine.Object =>
            UnityEngine.Object.FindObjectOfType<T>(inactive == FindObjectsInactive.Include);

        /// <summary>El de Unity 6 con parámetro; el de 2020 solo mira los padres activos.</summary>
        public static T GetComponentInParent<T>(this Component from, bool includeInactive) where T : class {
            for (var t = from.transform; t != null; t = t.parent) {
                if ((includeInactive || t.gameObject.activeInHierarchy) && t.GetComponent<T>() is { } found && !found.Equals(null)) {
                    return found;
                }
            }

            return null;
        }

        public static T GetComponentInParent<T>(this GameObject from, bool includeInactive) where T : class =>
            from.transform.GetComponentInParent<T>(includeInactive);

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        private static readonly FieldInfo HeroInPositionField = typeof(HeroController).GetField("heroInPosition", Private);
        private static readonly MethodInfo InvulnerableMethod = typeof(HeroController).GetMethod("Invulnerable", Private);
        private static readonly FieldInfo LockSetField = typeof(BossSequenceDoor).GetField("lockSet", Private);
        private static readonly FieldInfo UnlockedSetField = typeof(BossSequenceDoor).GetField("unlockedSet", Private);

        /// <summary>Si se está volviendo al menú: el juego vacía la partida por el camino.</summary>
        public static bool IsQuitting { get; private set; }

        public static void InstallHooks() {
            On.QuitToMenu.Start += (orig, self) => {
                IsQuitting = true;
                return orig(self);
            };
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, _) => {
                if (scene.name == "Menu_Title") {
                    IsQuitting = false;
                }
            };
        }

        public static void SendHeroInPosition(HeroController hero, bool forceDirect) =>
            (HeroInPositionField?.GetValue(hero) as Delegate)?.DynamicInvoke(forceDirect);

        public static void StartInvulnerable(HeroController hero, float seconds) {
            if (InvulnerableMethod?.Invoke(hero, new object[] { seconds }) is System.Collections.IEnumerator routine) {
                hero.StartCoroutine(routine);
            }
        }

        /// <summary>Enseña el lado abierto de la puerta de un Panteón.</summary>
        public static void OpenPantheonDoor(BossSequenceDoor door) {
            (LockSetField?.GetValue(door) as GameObject)?.SetActive(false);
            (UnlockedSetField?.GetValue(door) as GameObject)?.SetActive(true);
        }

        public static HashSet<T> ToHashSet<T>(this IEnumerable<T> items) => new(items);
    }
}
