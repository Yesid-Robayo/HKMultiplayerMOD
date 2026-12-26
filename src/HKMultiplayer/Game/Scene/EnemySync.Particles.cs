using System.Collections.Generic;
using HKMultiplayer.Game.Players;
using HKMultiplayer.Net;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Las partículas y los sonidos en bucle de los enemigos para quien entra en la sala. Los enciende y los apaga un estado de
/// su lógica, y quien carga un poco más tarde se lo pierde: el polvo con el que sale el Señor Traidor lo seguía todo el
/// combate, la niebla que lleva no salía nunca y los Oblobbles no zumbaban. Un rato después de entrar recibe cuáles están
/// encendidos en el PC que lo mueve.
/// </summary>
internal sealed partial class EnemySync {
    /// <summary>Qué partículas y sonidos en bucle echa cada enemigo (quien lo mueve → quien entra).</summary>
    public const MessageType EnemyParticles = (MessageType) 149;

    private const byte ParticleEmitting = 1;
    private const byte ParticleEnabled = 2;

    private static readonly List<(uint Key, ParticleSystem System)> LoopingSystems = new();
    private static readonly List<(uint Key, AudioSource Source)> LoopingSounds = new();

    /// <summary>
    /// Las del enemigo que están encendidas en la jerarquía, con una clave por su ruta (las repetidas, por orden). Las que no
    /// son en bucle se acaban solas.
    /// </summary>
    private static void FindLoopingSystems(Enemy enemy) {
        LoopingSystems.Clear();
        foreach (var system in enemy.Root.GetComponentsInChildren<ParticleSystem>()) {
            if (!system.main.loop) {
                continue;
            }

            var key = PartKey(enemy, system.transform);
            while (LoopingSystems.Exists(entry => entry.Key == key)) {
                key++;
            }

            LoopingSystems.Add((key, system));
            if (LoopingSystems.Count == byte.MaxValue) {
                return;
            }
        }
    }

    private static uint PartKey(Enemy enemy, Transform part) {
        var key = 2166136261u;
        for (var node = part; node != null && node != enemy.Transform; node = node.parent) {
            key = HashName(key, node.name);
        }

        return key;
    }

    /// <summary>
    /// Sus sonidos en bucle (con sonido puesto y encendidos). No los que pone y quita un estado con efectos continuos: de
    /// esos ya avisa cada cambio de estado.
    /// </summary>
    private void FindLoopingSounds(Enemy enemy) {
        LoopingSounds.Clear();
        foreach (var source in enemy.Root.GetComponentsInChildren<AudioSource>()) {
            if (!source.loop || !source.enabled || source.clip == null || IsStateSound(enemy, source.gameObject)) {
                continue;
            }

            var key = PartKey(enemy, source.transform);
            while (LoopingSounds.Exists(entry => entry.Key == key)) {
                key++;
            }

            LoopingSounds.Add((key, source));
            if (LoopingSounds.Count == byte.MaxValue) {
                return;
            }
        }
    }

    private bool IsStateSound(Enemy enemy, GameObject source) {
        if (enemy.Fsms == null) {
            return false;
        }

        foreach (var fsm in enemy.Fsms) {
            if (fsm == null || !_soundFsms.TryGetValue(fsm.Fsm, out var sound) || sound.Continuous == null) {
                continue;
            }

            foreach (var actions in sound.Continuous) {
                if (actions != null && System.Array.Exists(actions, action =>
                        action is HutongGames.PlayMaker.Actions.AudioPlayInState play && action.Fsm != null &&
                        action.Fsm.GetOwnerDefaultTarget(play.gameObject) == source)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Si suena su bucle: `isPlaying` también es cierto con un sonido suelto lanzado desde el mismo sitio.</summary>
    private static bool IsLoopSounding(AudioSource source) => source.isPlaying && source.timeSamples > 0;

    private void SendParticlesTo(SessionPlayer player) {
        foreach (var enemy in _enemies) {
            if (enemy.Puppet || enemy.Spawned || enemy.Root == null || !enemy.Root.activeInHierarchy ||
                enemy.Health == null || enemy.Health.isDead) {
                continue;
            }

            FindLoopingSystems(enemy);
            FindLoopingSounds(enemy);
            if (LoopingSystems.Count == 0 && LoopingSounds.Count == 0) {
                continue;
            }

            var writer = BeginForEntrant(player, EnemyParticles);
            writer.WriteUShort(_sceneHash);
            writer.WriteUInt(enemy.Id);
            writer.WriteByte((byte) LoopingSystems.Count);
            foreach (var (key, system) in LoopingSystems) {
                writer.WriteUInt(key);
                writer.WriteByte((byte) ((system.isEmitting ? ParticleEmitting : 0) | (system.emission.enabled ? ParticleEnabled : 0)));
            }

            writer.WriteByte((byte) LoopingSounds.Count);
            foreach (var (key, source) in LoopingSounds) {
                writer.WriteUInt(key);
                writer.WriteBool(IsLoopSounding(source));
            }

            EndForEntrant();
        }
    }

    private void OnParticles(SessionPlayer from, PacketReader reader) {
        var sceneHash = reader.ReadUShort();
        var id = reader.ReadUInt();
        var valid = sceneHash == _sceneHash & _byId.TryGetValue(id, out var enemy) && enemy.Puppet && enemy.Root != null;
        LoopingSystems.Clear();
        LoopingSounds.Clear();
        if (valid) {
            FindLoopingSystems(enemy);
            FindLoopingSounds(enemy);
        }

        var count = reader.ReadByte();
        for (var i = 0; i < count; i++) {
            var key = reader.ReadUInt();
            var flags = reader.ReadByte();
            var index = LoopingSystems.FindIndex(entry => entry.Key == key);
            if (index < 0) {
                continue;
            }

            var system = LoopingSystems[index].System;
            LoopingSystems.RemoveAt(index);
            var emission = system.emission;
            var emitting = (flags & ParticleEmitting) != 0;
            if (system.isEmitting == emitting && emission.enabled == ((flags & ParticleEnabled) != 0)) {
                continue;
            }

            emission.enabled = (flags & ParticleEnabled) != 0;
            if (emitting) {
                system.Play(false);
            } else {
                system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            Log.Info($"{enemy.Root.name}: {system.name} {(emitting ? "encendido" : "apagado")}, como en el PC que lo mueve");
        }

        // Las que allí ya no están (el polvo del Señor Traidor se destruye al apagarse): aquí tampoco echan más
        foreach (var (_, system) in LoopingSystems) {
            if (system.isEmitting) {
                system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                Log.Info($"{enemy.Root.name}: {system.name} apagado: en el PC que lo mueve ya no está");
            }
        }

        var soundCount = reader.ReadByte();
        for (var i = 0; i < soundCount; i++) {
            var key = reader.ReadUInt();
            var sounding = reader.ReadBool();
            var index = LoopingSounds.FindIndex(entry => entry.Key == key);
            if (index < 0 || IsLoopSounding(LoopingSounds[index].Source) == sounding) {
                continue;
            }

            var source = LoopingSounds[index].Source;
            if (sounding) {
                source.Play();
            } else {
                source.Stop();
            }

            Log.Info($"{enemy.Root.name}: sonido de {source.name} {(sounding ? "encendido" : "apagado")}, como en el PC que lo mueve");
        }
    }
}
