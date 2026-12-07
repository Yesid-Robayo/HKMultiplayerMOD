using System;
using System.Collections.Generic;
using System.Linq;
using HKMultiplayer.UI;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Lo principal del progreso de un personaje, leído de su JSON (el de un invitado en <c>players/</c> o el
/// <c>playerData</c> del mundo, que es el del host): para enseñarlo en las copias de seguridad, escribirlo en el
/// registro al guardar y cargar, y notar cuándo un personaje llega con menos de lo que tenía.
/// </summary>
internal sealed class CharacterSummary {
    /// <summary>Habilidades que cuentan (movimiento, aguijón onírico, marca del rey); los hechizos van por nivel.</summary>
    private static readonly string[] AbilityFlags = {
        "hasDash", "hasShadowDash", "hasWalljump", "hasDoubleJump", "hasSuperDash", "hasAcidArmour", "hasDreamNail",
        "dreamNailUpgraded", "hasDreamGate", "hasKingsBrand"
    };

    private static readonly string[] SpellLevels = { "fireballLevel", "quakeLevel", "screamLevel" };

    /// <summary>Segundos que el tiempo jugado puede bajar sin contar como pérdida (redondeos y guardados cruzados).</summary>
    private const float PlayTimeSlack = 120f;

    public float PlayTime { get; private set; }
    public int Masks { get; private set; }
    public int Vessels { get; private set; }
    public int NailUpgrades { get; private set; }
    public int Abilities { get; private set; }
    public int Charms { get; private set; }
    public int Geo { get; private set; }
    public int Essence { get; private set; }

    public static CharacterSummary From(JObject data) {
        var summary = new CharacterSummary();
        if (data == null) {
            return summary;
        }

        summary.PlayTime = Number(data, "playTime");
        summary.Masks = (int) Number(data, "maxHealthBase");
        // Cada vasija son 33 de alma de reserva
        summary.Vessels = (int) Number(data, "MPReserveMax") / 33;
        summary.NailUpgrades = (int) Number(data, "nailSmithUpgrades");
        summary.Abilities = AbilityFlags.Count(name => Flag(data, name)) + SpellLevels.Sum(name => (int) Number(data, name));
        summary.Charms = Enumerable.Range(1, 40).Count(i => Flag(data, "gotCharm_" + i));
        summary.Geo = (int) Number(data, "geo");
        summary.Essence = (int) Number(data, "dreamOrbs");
        return summary;
    }

    /// <summary>
    /// Lo que <paramref name="after"/> tiene de menos frente a <paramref name="before"/>, en las cosas que en el juego no se
    /// pierden (vacío si nada). El geo y la esencia se gastan, así que no cuentan; un amuleto sí puede irse (Grimmchild sin el
    /// farol encendido, ver <see cref="Features.GrimmchildGift"/>), por eso hace falta perder dos.
    /// </summary>
    public static List<string> Losses(CharacterSummary before, CharacterSummary after) {
        var losses = new List<string>();
        if (after.PlayTime < before.PlayTime - PlayTimeSlack) {
            losses.Add($"tiempo {FormatTime(before.PlayTime)} → {FormatTime(after.PlayTime)}");
        }

        Compare(losses, "máscaras", before.Masks, after.Masks, 1);
        Compare(losses, "vasijas", before.Vessels, after.Vessels, 1);
        Compare(losses, "aguijón", before.NailUpgrades, after.NailUpgrades, 1);
        Compare(losses, "habilidades", before.Abilities, after.Abilities, 1);
        Compare(losses, "amuletos", before.Charms, after.Charms, 2);
        return losses;
    }

    private static void Compare(List<string> losses, string what, int before, int after, int threshold) {
        if (before - after >= threshold) {
            losses.Add($"{what} {before} → {after}");
        }
    }

    /// <summary>Para el registro (en español, como el resto del registro).</summary>
    public string ToLog() =>
        $"{FormatTime(PlayTime)}, {Masks} máscaras, {Vessels} vasijas, aguijón +{NailUpgrades}, {Abilities} habilidades, " +
        $"{Charms} amuletos, {Geo} geo, {Essence} esencia";

    /// <summary>Para el menú, en el idioma del juego.</summary>
    public string ToDisplay() =>
        Lang.F("{0}  ·  {1} máscaras  ·  {2} vasijas  ·  aguijón +{3}  ·  {4} habilidades  ·  {5} amuletos  ·  {6} geo",
            "{0}  ·  {1} masks  ·  {2} vessels  ·  nail +{3}  ·  {4} abilities  ·  {5} charms  ·  {6} geo",
            FormatTime(PlayTime), Masks, Vessels, NailUpgrades, Abilities, Charms, Geo);

    public static string FormatTime(float seconds) {
        var minutes = (int) (Math.Max(0f, seconds) / 60);
        return minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} min" : $"{minutes} min";
    }

    private static float Number(JObject data, string name) {
        var token = data[name];
        if (token == null) {
            return 0f;
        }

        try {
            return token.Type is JTokenType.Integer or JTokenType.Float ? token.Value<float>() : 0f;
        } catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) {
            return 0f;
        }
    }

    private static bool Flag(JObject data, string name) =>
        data[name] is JValue { Type: JTokenType.Boolean } value && (bool) value;
}
