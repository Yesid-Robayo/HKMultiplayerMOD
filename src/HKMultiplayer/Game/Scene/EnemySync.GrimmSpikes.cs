using System;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Scene;

/// <summary>
/// Los pinchos del suelo de Grimm y del Rey Pesadilla: 16 trampas bajo un objeto de la sala (`Grimm Spike Holder`) que las
/// coloca en uno de dos sitios al azar y las sube y las baja. El jefe solo le dice cuándo empezar (SPIKE ATTACK), así que
/// en cada PC corren enteras por su cuenta al recibir ese aviso. Antes iban con el jefe como sus demás trampas, pero solo
/// caben <see cref="MaxSatellites"/> y encenderse no contaba como efecto: en los PCs que no lo movían no se veían.
/// </summary>
internal sealed partial class EnemySync {
    private const string GrimmSpikeHolder = "Grimm Spike Holder";
    private const string GrimmSpikeFsm = "Spike Control";
    private const string GrimmSpikeAttackEvent = "SPIKE ATTACK";
    private const string GrimmSpikesDownEvent = "SPIKES DOWN";

    /// <summary>Los dos sitios entre los que elige su lógica: el hueco entre dos pinchos queda en otro lado.</summary>
    private const float GrimmSpikesLeft = 66f;
    private const float GrimmSpikesRight = 67.125f;

    private static bool IsGrimmSpike(Transform transform) =>
        transform.name == GrimmSpikeHolder || transform.parent != null && transform.parent.name == GrimmSpikeHolder;

    /// <summary>
    /// Mismo sitio en todos los PCs: en vez del azar de cada uno, lo decide el último sitio donde apareció Grimm
    /// (`Tele X`), que llega exacto con sus variables en el mismo aviso que empieza el ataque.
    /// </summary>
    private void PlaceGrimmSpikes(HutongGames.PlayMaker.Fsm fsm) {
        var holder = fsm.GameObject;
        if (holder == null || holder.name != GrimmSpikeHolder) {
            return;
        }

        foreach (var enemy in _enemies) {
            if (enemy.Root == null || enemy.Fsms == null || enemy.Root.name is not ("Grimm Boss" or "Nightmare Grimm Boss")) {
                continue;
            }

            var control = Array.Find(enemy.Fsms, entry => entry != null && entry.gameObject == enemy.Root && entry.FsmName == "Control");
            var teleport = control != null ? control.FsmVariables.FindFsmFloat("Tele X") : null;
            if (teleport == null) {
                return;
            }

            var right = (BitConverter.ToInt32(BitConverter.GetBytes(teleport.Value), 0) * 2654435761L >> 16 & 1) != 0;
            var position = holder.transform.position;
            position.x = right ? GrimmSpikesRight : GrimmSpikesLeft;
            holder.transform.position = position;
            Log.Info($"{enemy.Root.name}: pinchos en x={position.x:0.###}{(enemy.Puppet ? " (los pide quien lo mueve)" : "")}");
            return;
        }
    }
}
