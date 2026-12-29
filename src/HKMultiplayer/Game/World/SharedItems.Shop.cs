using System.Collections.Generic;
using HKMultiplayer.Session;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Modding;
using UnityEngine;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Las tiendas con «Compartir objetos»: nadie paga por lo que ya compró un compañero (sugerencia de Discord del 20/12,
/// «compré un amuleto y justo después mi amigo también, y perdimos los geos»).
/// <para>
/// La lista de una tienda se arma al abrirla. Si un compañero compra algo con la tienda de este jugador abierta, el
/// objeto le llega, pero su lista lo sigue ofreciendo; al comprarlo, «Confirm Control» («Deduct Geo and set PD») le
/// cobraba otra vez y repetía su efecto (otra muesca, otra llave). Ahora, si lo que pone la compra ya lo tenía, no se le
/// cobra y la compra sigue como una sin efecto (<c>Special Type</c> 0): el «gracias» y la lista rehecha, ya sin ese
/// objeto.
/// </para>
/// <para>
/// Si los dos compran lo mismo casi a la vez, antes de que a ninguno le llegue lo del otro, los dos pagaron. Al llegar lo
/// del otro, se le devuelve el geo al de id más alto; el de id más bajo se queda con la compra. Los dos PC deciden lo
/// mismo sin hablarse. El efecto doble de esa compra (si era una muesca o una llave) no se deshace: hace falta comprar en
/// el mismo medio segundo.
/// </para>
/// </summary>
internal sealed partial class SharedItems {
    /// <summary>El estado de «Confirm Control» que pone el dato de la compra y cobra.</summary>
    private const string ChargeState = "Deduct Geo and set PD";

    /// <summary>Cuánto se espera lo del compañero para ver si compró lo mismo a la vez.</summary>
    private const float SamePurchaseSeconds = 15f;

    private static HashSet<string> _flagSet;

    /// <summary>Lo último que puso a sí un dato compartido: si ya lo tenía y en qué frame (la compra cobra en ese frame).</summary>
    private static string _setFlag;

    private static bool _setFlagHad;
    private static int _setFlagFrame = -1;

    /// <summary>Compras propias recientes de datos compartidos: dato, geo pagado y cuándo.</summary>
    private readonly List<(string Flag, int Cost, float At)> _purchases = new();

    private static bool IsSharedFlag(string name) {
        if (_flagSet == null) {
            var set = new HashSet<string>();
            foreach (var entry in Entries) {
                if (entry.Kind == Kind.Flag) {
                    set.Add(entry.Name);
                }
            }

            _flagSet = set;
        }

        return _flagSet.Contains(name);
    }

    private static void InstallShopHooks() {
        ModHooks.SetPlayerBoolHook += NoteFlagSet;
        On.HeroController.TakeGeo += OnTakeGeo;
    }

    private static bool NoteFlagSet(string name, bool value) {
        var active = _active;
        if (value && active?._session != null && Enabled && IsSharedFlag(name)) {
            var pd = PlayerData.instance;
            _setFlag = name;
            _setFlagHad = pd != null && pd.GetBool(name);
            _setFlagFrame = Time.frameCount;
        }

        return value;
    }

    private static void OnTakeGeo(On.HeroController.orig_TakeGeo orig, HeroController self, int amount) {
        var active = _active;
        if (_setFlagFrame != Time.frameCount || _setFlag == null || active?._session == null || !Enabled) {
            orig(self, amount);
            return;
        }

        var flag = _setFlag;
        var had = _setFlagHad;
        _setFlag = null;
        var confirm = FindCharging(flag);
        if (confirm == null) {
            // No es una compra de tienda
            orig(self, amount);
            return;
        }

        if (!had) {
            orig(self, amount);
            active._purchases.Add((flag, amount, Time.unscaledTime));
            Log.Info($"Tienda: compra de {flag} por {amount} geo");
            return;
        }

        // Ya lo tenía (se lo pasó un compañero con la tienda abierta): ni cobro ni efecto
        var specialType = confirm.FsmVariables.FindFsmInt("Special Type");
        if (specialType != null) {
            specialType.Value = 0;
        }

        Log.Info($"Tienda: {flag} ya lo tenía (de un compañero); no se cobran {amount} geo ni se repite su efecto");
        if (Features.HostSettings.Current.ShowNotices) {
            Notice.Show(Lang.T("Ya lo tenías: lo compró tu compañero. No se te cobró",
                "You already had it: your partner bought it. You weren't charged"), 5f);
        }
    }

    /// <summary>La «Confirm Control» que está cobrando ahora la compra de ese dato (null si el cobro no es de una tienda).</summary>
    private static PlayMakerFSM FindCharging(string flag) {
        foreach (var fsm in PlayMakerFSM.FsmList) {
            if (fsm != null && fsm.FsmName == "Confirm Control" && fsm.ActiveStateName == ChargeState &&
                fsm.FsmVariables.FindFsmString("PD Bool Name")?.Value == flag) {
                return fsm;
            }
        }

        return null;
    }

    /// <summary>
    /// Lo que ganó un compañero (sus datos compartidos). Si este jugador compró lo mismo hace poco, compraron los dos a la
    /// vez: paga el de id más bajo y al otro se le devuelve.
    /// </summary>
    private void CheckSamePurchase(SessionPlayer from, List<(int Index, int Value)> fields) {
        if (_purchases.Count == 0) {
            return;
        }

        var now = Time.unscaledTime;
        _purchases.RemoveAll(p => now - p.At > SamePurchaseSeconds);
        foreach (var (index, _) in fields) {
            var entry = Entries[index];
            if (entry.Kind != Kind.Flag) {
                continue;
            }

            for (var i = _purchases.Count - 1; i >= 0; i--) {
                var purchase = _purchases[i];
                if (purchase.Flag != entry.Name) {
                    continue;
                }

                if (_session == null || from.Id > _session.LocalId) {
                    // Paga este jugador: al otro se le devuelve en su PC. La compra sigue apuntada: con tres o más, puede
                    // llegar después la de uno de id más bajo
                    Log.Info($"Tienda: {from.Name} compró {purchase.Flag} a la vez; paga este jugador (id más bajo)");
                    continue;
                }

                _purchases.RemoveAt(i);
                var hero = HeroController.instance;
                if (hero != null && purchase.Cost > 0) {
                    hero.AddGeo(purchase.Cost);
                }

                Log.Info($"Tienda: {from.Name} compró {purchase.Flag} a la vez; se devuelven {purchase.Cost} geo a este jugador");
                if (Features.HostSettings.Current.ShowNotices) {
                    Notice.Show(Lang.F("{0} compró lo mismo a la vez: se te devolvieron {1} geo",
                        "{0} bought the same thing at the same time: {1} geo refunded", from.Name, purchase.Cost), 5f);
                }
            }
        }
    }
}
