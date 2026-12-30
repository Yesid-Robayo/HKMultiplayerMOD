using HKMultiplayer.UI;
using HKMultiplayer.Util;

namespace HKMultiplayer.Game.Features;

/// <summary>
/// Las estaciones de ciervo y los peajes se pagan una sola vez entre todos. Si un compañero paga mientras este jugador
/// tiene la pregunta «¿Insertar geo?» abierta, la pregunta se cierra sin cobrar. Antes se quedaba abierta, y al decir que
/// sí se cobraba otra vez y la estación contaba dos veces.
/// <para>
/// Se cierra como si hubiera dicho que no: la máquina devuelve el control al caballero. Abrirla en este PC ya lo hacen la
/// comprobación de los datos del mundo (<see cref="World.QuestNpcSync"/>, las estaciones) y la cadena de la máquina
/// (<see cref="Scene.FsmStateSync"/>, los peajes).
/// </para>
/// </summary>
internal sealed class TollOnce {
    /// <summary>Estado de la máquina mientras espera la respuesta.</summary>
    private const string AskingState = "Send Text";

    private PlayMakerFSM _pageControl;

    /// <summary>Cada frame, después de aplicar lo que llega por la red.</summary>
    public void Update() {
        if (_pageControl == null) {
            _pageControl = PartnerConversations.YesNoPageControl();
        }

        if (!PartnerConversations.YesNoOpen(_pageControl)) {
            return;
        }

        var machine = FindMachine(_pageControl.FsmVariables.FindFsmGameObject("Requester")?.Value);
        if (machine == null) {
            return;
        }

        var asking = machine.ActiveStateName == AskingState;
        var flag = machine.FsmVariables.FindFsmString("PlayerData Bool")?.Value;
        var paid = !string.IsNullOrEmpty(flag) && PlayerData.instance != null && PlayerData.instance.GetBool(flag);
        if (asking && !paid) {
            return;
        }

        Log.Info($"{machine.gameObject.name}/{machine.FsmName}: lo pagó un compañero con la pregunta abierta aquí " +
                 $"({machine.ActiveStateName}); se cierra sin cobrar");
        if (asking) {
            // Como cuando golpean al caballero (borra el texto, el precio y los botones), y la respuesta «no» a la máquina
            _pageControl.SendEvent("HERO DAMAGED");
            machine.SendEvent("NO");
        } else {
            // La máquina ya siguió a la del compañero: no va a devolver el control ni a bajar el cuadro
            PartnerConversations.CloseOpenBoxes();
        }

        if (HostSettings.Current.ShowNotices) {
            Notice.Show(Lang.T("Ya lo pagó tu compañero. No se te cobró", "Your partner already paid. You weren't charged"), 5f);
        }
    }

    /// <summary>La máquina que hizo la pregunta, si es una estación o un peaje (lo demás que cobra es de cada jugador).</summary>
    private static PlayMakerFSM FindMachine(UnityEngine.GameObject requester) {
        if (requester == null) {
            return null;
        }

        foreach (var fsm in requester.GetComponents<PlayMakerFSM>()) {
            if (fsm.FsmName is "Stag Bell" or "Toll Machine" or "Toll Machine Bench") {
                return fsm;
            }
        }

        return null;
    }
}
