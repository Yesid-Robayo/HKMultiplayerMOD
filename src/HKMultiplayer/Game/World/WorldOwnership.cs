using System;
using System.IO;
using HKMultiplayer.Game.Features;
using HKMultiplayer.UI;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// De quién es el personaje que va dentro de la partida de un mundo (<see cref="CoopWorldInfo.OwnerKeyHash"/>). La partida
/// guarda un solo personaje de forma directa, el del anfitrión; al hostear una copia que llegó de otro, ese personaje se pasa
/// a <c>players/</c> (con el resumen de la clave de su dueño) y el de quien abre entra en la partida, como entra un
/// invitado en el mundo del anfitrión (<see cref="WorldSync"/>).
/// </summary>
internal static class WorldOwnership {
    /// <summary>
    /// Deja el mundo listo para que este PC lo juegue como host: le pone su identificador si es de antes de las copias, lo
    /// quita de «copia de» y se asegura de que el personaje de la partida sea el de este jugador. Si no lo era, hace antes
    /// una copia de seguridad y, si algo falla, vuelve a ella. Devuelve false si el mundo no se puede abrir.
    /// </summary>
    public static bool Claim(CoopWorldInfo world) {
        var key = HKMultiplayerMod.Settings.PlayerKey;
        var mine = WorldStore.OwnKeyHash();
        var name = WorldStore.OwnName();
        try {
            var dirty = false;
            if (string.IsNullOrEmpty(world.Uid)) {
                world.Uid = WorldSync.NewKey();
                dirty = true;
                Log.Info($"Mundo {world.Name}: identificador nuevo para las copias");
            }

            // Desde aquí este PC juega su propia rama: se aparta de dónde sale, para juntarla después
            WorldStore.KeepBase(world);
            if (world.CopyFrom != null) {
                Log.Info($"Mundo {world.Name}: deja de ser una copia, lo hostea este PC");
                dirty = true;
            }

            if (world.IsNew || world.OwnerKeyHash == null || world.OwnerKeyHash == mine) {
                // Nadie más tiene su personaje dentro: es el de quien lo abre
                if (world.OwnerKeyHash != mine || world.OwnerName != name) {
                    world.OwnerKeyHash = mine;
                    world.OwnerName = name;
                    dirty = true;
                }

                world.CopyFrom = null;
                if (dirty) {
                    WorldStore.UpdateInfo(world);
                }

                return world.IsNew || AdoptSavedCharacter(world, key);
            }

            return TakeOver(world, key, mine, name);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Log.Error($"No se pudo preparar el mundo {world.Name} para hostearlo: {e.Message}");
            return false;
        }
    }

    /// <summary>El personaje de la partida es de otro jugador: pasa a <c>players/</c> y entra el de quien abre.</summary>
    private static bool TakeOver(CoopWorldInfo world, string key, string mine, string name) {
        var before = Snapshot(world);
        var backup = WorldStore.Backup(world.Id, BackupKind.BeforeTakeover);
        if (backup == null) {
            Log.Error($"Mundo {world.Name}: no se pudo hacer la copia de seguridad previa; no se abre");
            Warn(world);
            return false;
        }

        var ownerHash = world.OwnerKeyHash;
        Log.Info($"Mundo {world.Name}: el personaje de la partida es de otro jugador ({WorldStore.Short(ownerHash)}). " +
                 $"Pasa a players/ y entra el de este PC (copia previa: {backup})");
        try {
            var data = WorldStore.Load(world.Id) ?? throw new InvalidDataException("el mundo no tiene partida legible");
            var owner = CharacterData.Extract(data.playerData, data.sceneData);
            CharacterData.SetSavedName(owner, world.OwnerName);
            CharacterData.SetFoundItems(owner, ModData.ReadOwnerItems(world.Id));

            var character = WorldStore.LoadCharacter(world.Id, key);
            var newData = WithCharacter(world, data, character);

            WorldStore.SaveHashedCharacter(world.Id, ownerHash, owner);
            world.OwnerKeyHash = mine;
            world.OwnerName = name;
            world.CopyFrom = null;
            ModData.WriteOwnerItems(world.Id, CharacterData.FoundItems(character));
            WorldStore.Save(world, newData, ownerChanged: true);
            WorldStore.DeleteCharacter(world.Id, key);
            Log.Info($"Mundo {world.Name}: lo abre su nuevo dueño con su personaje " +
                     $"({(character != null ? "el que ya tenía guardado" : "uno nuevo")})");
            return true;
        } catch (Exception e) when (e is not OutOfMemoryException) {
            Log.Error($"Mundo {world.Name}: no se pudo cambiar de dueño ({e.Message}); se vuelve a la copia {backup}");
            Restore(world, before, backup);
            Warn(world);
            return false;
        }
    }

    /// <summary>
    /// La partida con <paramref name="character"/> dentro (uno nuevo si es null), por el mismo camino que cuando entra un
    /// invitado en el mundo del host (<c>WorldSync.SendWorld</c>): su mapa y lo que ya hizo pasan al mundo.
    /// </summary>
    private static SaveGameData WithCharacter(CoopWorldInfo world, SaveGameData data, JObject character) {
        var sharedMap = HostSettings.StoredFlag(world.Id, HostSettings.SharedMapOption);
        if (character != null) {
            if (sharedMap) {
                CharacterData.MergeMapInto(data.playerData, character);
            }

            CharacterData.MergeWorldProgressInto(data.playerData, character);
        }

        var fresh = CharacterData.CreateNew(data.playerData);
        var json = JObject.Parse(JsonConvert.SerializeObject(data, Formatting.None, WorldStore.SaveSettings));
        CharacterData.ApplyToWorld(json, character ?? fresh, fresh, sharedMap);
        var newData = JsonConvert.DeserializeObject<SaveGameData>(json.ToString(Formatting.None), WorldStore.SaveSettings);
        if (newData?.playerData == null || newData.sceneData == null) {
            throw new InvalidDataException("la partida con el personaje nuevo no se pudo leer");
        }

        return newData;
    }

    /// <summary>
    /// El mundo ya es de este jugador. Si en <c>players/</c> hay un personaje suyo (guardado al jugar como invitado en casa de
    /// otro, ver <see cref="WorldSync"/>) con más tiempo jugado que el de la partida, entra en la partida (con copia
    /// <see cref="BackupKind.BeforeTakeover"/> antes) y el archivo se borra; con el mismo tiempo o menos, se borra sin usarlo.
    /// Devuelve false si algo falló y el mundo no se puede abrir.
    /// </summary>
    private static bool AdoptSavedCharacter(CoopWorldInfo world, string key) {
        var saved = WorldStore.LoadCharacter(world.Id, key);
        if (saved == null) {
            return true;
        }

        var data = WorldStore.Load(world.Id);
        if (data == null) {
            return true;
        }

        var savedTime = WorldMerge.PlayTime(saved);
        var gameTime = data.playerData.playTime;
        if (!WorldMerge.ShouldAdopt(saved, gameTime)) {
            Log.Info($"Mundo {world.Name}: el personaje guardado de este jugador ({savedTime / 3600:0.0} h) no supera al de la " +
                     $"partida ({gameTime / 3600:0.0} h): se descarta");
            WorldStore.DeleteCharacter(world.Id, key);
            return true;
        }

        var before = Snapshot(world);
        var backup = WorldStore.Backup(world.Id, BackupKind.BeforeTakeover);
        if (backup == null) {
            Log.Error($"Mundo {world.Name}: no se pudo hacer la copia de seguridad previa; no se abre");
            Warn(world);
            return false;
        }

        Log.Info($"Mundo {world.Name}: el personaje guardado de este jugador ({savedTime / 3600:0.0} h) supera al de la partida " +
                 $"({gameTime / 3600:0.0} h): entra en la partida (copia previa: {backup})");
        try {
            var newData = WithCharacter(world, data, saved);
            ModData.WriteOwnerItems(world.Id, CharacterData.FoundItems(saved));
            WorldStore.Save(world, newData);
            WorldStore.DeleteCharacter(world.Id, key);
            return true;
        } catch (Exception e) when (e is not OutOfMemoryException) {
            Log.Error($"Mundo {world.Name}: no se pudo meter el personaje guardado ({e.Message}); se vuelve a la copia {backup}");
            Restore(world, before, backup);
            Warn(world);
            return false;
        }
    }

    /// <summary>Vuelve el mundo a la copia previa, con su ficha como estaba.</summary>
    private static void Restore(CoopWorldInfo world, CoopWorldInfo before, string backup) {
        world.OwnerKeyHash = before.OwnerKeyHash;
        world.OwnerName = before.OwnerName;
        world.CopyFrom = before.CopyFrom;
        world.Revision = before.Revision;
        world.Clock = before.Clock;
        world.BaseClock = before.BaseClock;
        world.PlayTime = before.PlayTime;
        world.Area = before.Area;
        world.LastSaved = before.LastSaved;
        world.IsNew = before.IsNew;
        if (!WorldStore.RestoreWorld(world, backup, undo: true)) {
            Log.Error($"Mundo {world.Name}: tampoco se pudo volver a la copia {backup}: queda en la carpeta Copias");
        }
    }

    private static void Warn(CoopWorldInfo world) =>
        Notice.Show(Lang.F("No se pudo preparar el mundo «{0}» para abrirlo; se dejó como estaba.",
            "Couldn't get the world \"{0}\" ready to open; it was left as it was.", world.Name), 10f);

    private static CoopWorldInfo Snapshot(CoopWorldInfo world) {
        var copy = JsonConvert.DeserializeObject<CoopWorldInfo>(JsonConvert.SerializeObject(world));
        copy.Id = world.Id;
        copy.IsNew = world.IsNew;
        return copy;
    }
}
