using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Una copia de la partida tal como está en este momento, para pasarla a texto en otro hilo mientras el juego sigue
/// cambiándola. Copiarla lleva una fracción de milisegundo; pasarla a texto en el hilo del juego paraba el juego entre 3 y 15.
/// </summary>
internal static class SaveSnapshot {
    private static readonly Func<object, object> CloneObject = (Func<object, object>) Delegate.CreateDelegate(
        typeof(Func<object, object>), typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!);

    /// <summary>De cada tipo, los campos que no se copian solos al copiar el objeto: listas, arrays y otros objetos de datos.</summary>
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> DeepFields = new();

    /// <summary>Llamar en el hilo del juego.</summary>
    public static SaveGameData Take(PlayerData playerData, SceneData sceneData) =>
        new((PlayerData) Copy(playerData), (SceneData) Copy(sceneData));

    private static object Copy(object value) {
        switch (value) {
            case null:
            case string:
                return value;
            case List<string> strings:
                return new List<string>(strings);
            case List<int> numbers:
                return new List<int>(numbers);
            case Array array: {
                var copy = (Array) array.Clone();
                if (NeedsCopy(array.GetType().GetElementType()) && array.Rank == 1) {
                    for (var i = 0; i < copy.Length; i++) {
                        copy.SetValue(Copy(copy.GetValue(i)), i);
                    }
                }

                return copy;
            }
            case IList list when list.GetType().IsGenericType && list.GetType().GetGenericTypeDefinition() == typeof(List<>): {
                var copy = (IList) Activator.CreateInstance(list.GetType(), list.Count);
                // Miles de objetos de sala en una partida avanzada, todos del mismo tipo: se mira una vez y no por cada uno
                var itemType = list.GetType().GetGenericArguments()[0];
                var isData = itemType.IsClass && NeedsCopy(itemType) && !typeof(IEnumerable).IsAssignableFrom(itemType);
                var deep = isData ? FieldsOf(itemType) : null;
                for (var i = 0; i < list.Count; i++) {
                    var item = list[i];
                    if (!isData || item == null || item.GetType() != itemType) {
                        copy.Add(Copy(item));
                        continue;
                    }

                    var clone = CloneObject(item);
                    foreach (var field in deep) {
                        field.SetValue(clone, Copy(field.GetValue(clone)));
                    }

                    copy.Add(clone);
                }

                return copy;
            }
        }

        var type = value.GetType();
        if (!NeedsCopy(type)) {
            return value;
        }

        // (un struct llega ya en su propia caja: la copia de la caja es otra)
        var data = CloneObject(value);
        foreach (var field in FieldsOf(type)) {
            field.SetValue(data, Copy(field.GetValue(data)));
        }

        return data;
    }

    private static FieldInfo[] FieldsOf(Type type) {
        if (DeepFields.TryGetValue(type, out var known)) {
            return known;
        }

        var fields = new List<FieldInfo>();
        for (var t = type; t != null && t != typeof(object); t = t.BaseType) {
            foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
                if (!field.IsInitOnly && NeedsCopy(field.FieldType)) {
                    fields.Add(field);
                }
            }
        }

        return DeepFields[type] = fields.ToArray();
    }

    /// <summary>
    /// Si un campo de ese tipo comparte datos que el juego puede cambiar: listas, arrays, clases de datos del juego y los structs
    /// que llevan algo de eso. Los diccionarios, delegados y objetos de Unity no van en la partida guardada.
    /// </summary>
    private static bool NeedsCopy(Type type) {
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || typeof(Delegate).IsAssignableFrom(type) ||
            typeof(UnityEngine.Object).IsAssignableFrom(type)) {
            return false;
        }

        if (type.IsArray || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) {
            return true;
        }

        if (type.IsGenericType || type.Assembly != typeof(PlayerData).Assembly) {
            return false;
        }

        return type.IsClass || FieldsOf(type).Length > 0;
    }
}
