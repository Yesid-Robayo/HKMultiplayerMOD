using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// La charla del jugador de este PC con un personaje no la corta lo que hace otro PC. Los avisos de PlayMaker que causa otro
/// jugador (una cadena de estados copiada de su PC, o un aviso a toda la sala como la reja del Coliseo) llegan también a los
/// personajes de la sala, y algunos los atienden en cualquier estado: la charla del Pequeño Tonto pasa con GATE OPEN de
/// golpe a reposo, sin el CONVO END que devuelve el control. En el juego eso no puede pasar (lo manda el propio jugador, que
/// no está hablando con otro); aquí dejaba el cuadro arriba, sin HUD y el caballero sin control para siempre.
/// <para>
/// Mientras dura la charla, esos avisos a ese personaje esperan y se le entregan al acabar, como si llegaran entonces: el
/// Pequeño Tonto se entera igual de que la reja se abrió. Al resto de la sala llegan en el momento.
/// </para>
/// </summary>
internal static class LocalConversation {
    private const string NpcControlFsm = "npc_control";
    private const string TalkingBool = "Talking";

    /// <summary>Estado de <c>npc_control</c> que espera el CONVO END de la charla.</summary>
    private const string ConvoStartState = "Convo Start";

    private const string ConversationFsm = "Conversation Control";

    /// <summary>Avisos retenidos como mucho (si se llenara, los más viejos se entregan en cuanto se pueda).</summary>
    private const int MaxHeld = 32;

    private static int _otherPcDepth;
    private static readonly List<(Fsm Fsm, FsmEvent Event, GameObject Npc)> Held = new();

    /// <summary>Lo que se hace dentro lo causó otro PC (aviso a toda la sala por algo que hizo un compañero).</summary>
    public static Scope FromOtherPc() {
        _otherPcDepth++;
        return new Scope();
    }

    public readonly struct Scope : IDisposable {
        public void Dispose() {
            if (_otherPcDepth > 0) {
                _otherPcDepth--;
            }
        }
    }

    /// <summary>
    /// Desde el gancho de <c>Fsm.ProcessEvent</c>: si el aviso lo causa otro PC y va a un personaje con el que habla el
    /// jugador de este PC, se guarda para después y no se procesa ahora. <paramref name="appliedOwner"/> es el objeto
    /// cuya cadena se está copiando (null si no es una copia): sus propios avisos siguen, que son su cadena.
    /// </summary>
    public static bool Hold(Fsm fsm, FsmEvent fsmEvent, GameObject appliedOwner) {
        if (fsm == null || fsmEvent == null || _otherPcDepth == 0 && appliedOwner == null) {
            return false;
        }

        // Quien habla tiene el control cedido: sin eso no hay charla que cortar y no se busca nada
        var hero = HeroController.instance;
        if (hero == null || !hero.controlReqlinquished) {
            return false;
        }

        var npc = fsm.GameObject;
        if (npc == null || npc == appliedOwner || !IsTalking(npc)) {
            return false;
        }

        if (Held.Count >= MaxHeld) {
            Held.RemoveAt(0);
        }

        Held.Add((fsm, fsmEvent, npc));
        Log.Info($"{npc.name}/{fsm.Name}: {fsmEvent.Name} de otro PC espera a que acabe la charla de este jugador");
        return true;
    }

    /// <summary>Cada frame: los avisos retenidos llegan a su personaje en cuanto acaba la charla.</summary>
    public static void Update() {
        for (var i = 0; i < Held.Count; i++) {
            var (fsm, fsmEvent, npc) = Held[i];
            if (npc == null) {
                Held.RemoveAt(i--);
                continue;
            }

            if (IsTalking(npc)) {
                continue;
            }

            Held.RemoveAt(i--);
            try {
                Log.Info($"{npc.name}/{fsm.Name}: acabó la charla; llega {fsmEvent.Name}");
                fsm.Event(fsmEvent);
            } catch (Exception e) {
                Log.Warn($"{npc.name}/{fsm.Name}: no se pudo entregar {fsmEvent.Name} ({e.GetType().Name}: {e.Message})");
            }
        }
    }

    /// <summary>Al cambiar de sala: lo retenido era de la anterior.</summary>
    public static void Clear() => Held.Clear();

    /// <summary>
    /// «Desatascar» con un cuadro arriba: el personaje con el que se hablaba acaba su charla (CONVO END a su
    /// <c>npc_control</c>, que devuelve el control, la pausa y lo deja listo para hablar otra vez; RESET CONVO a su
    /// conversación) y baja su título. Antes el cuadro se cerraba pero el personaje no volvía a hablar hasta salir de la
    /// sala, y su nombre seguía en pantalla. Devuelve cuántos personajes soltó.
    /// </summary>
    public static int ReleaseTalkingNpcs() {
        var released = 0;
        foreach (var fsm in PlayMakerFSM.FsmList.ToArray()) {
            if (fsm == null || fsm.FsmName != NpcControlFsm || !IsTalking(fsm.gameObject)) {
                continue;
            }

            var npc = fsm.gameObject;
            foreach (var other in npc.GetComponents<PlayMakerFSM>()) {
                if (other.FsmName == ConversationFsm) {
                    other.SendEvent("RESET CONVO");
                }
            }

            if (fsm.ActiveStateName == ConvoStartState) {
                fsm.SendEvent("CONVO END");
            } else {
                fsm.FsmVariables.FindFsmBool(TalkingBool).Value = false;
            }

            Log.Info($"Desatascar: {npc.name} deja la charla ({fsm.ActiveStateName})");
            released++;
        }

        var areaTitle = FsmVariables.GlobalVariables.FindFsmGameObject("AreaTitle")?.Value;
        if (released > 0 && areaTitle != null) {
            foreach (var title in areaTitle.GetComponents<PlayMakerFSM>()) {
                title.SendEvent("NPC TITLE DOWN");
            }
        }

        return released;
    }

    /// <summary>El jugador de este PC está hablando con este personaje (<c>Talking</c> de su <c>npc_control</c>).</summary>
    private static bool IsTalking(GameObject npc) {
        var control = PlayMakerFSM.FindFsmOnGameObject(npc, NpcControlFsm);
        var talking = control != null ? control.FsmVariables.FindFsmBool(TalkingBool) : null;
        return talking != null && talking.Value;
    }
}
