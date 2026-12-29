using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static HKMultiplayer.Setup.Lang;

namespace HKMultiplayer.Setup;

/// <summary>Copiar, listar y restaurar los mundos coop desde la consola.</summary>
internal sealed partial class ConsoleRun {
    internal int RunWorlds(string mode, string[] args) {
        try {
            if (mode == "restore-worlds") {
                return RestoreWorlds(args);
            }

            var worlds = OpenWorlds(args.Length > 0 ? args[0] : string.Empty);
            if (mode == "backup-worlds") {
                var name = worlds.Backup(BackupOrigin.Manual);
                _console.Write(LogKind.Ok, name == null
                    ? L("No hay mundos coop que copiar.", "There are no coop worlds to back up.")
                    : L("Copia hecha: ", "Backup done: ") + name);
                return 0;
            }

            ListWorlds(worlds);
            return 0;
        } catch (Exception e) {
            _console.Write(LogKind.Error, WorldBackups.ErrorText(e));
            return 1;
        }
    }

    private WorldBackups OpenWorlds(string dataDir) {
        if (dataDir.Length == 0) {
            return new WorldBackups(WorldBackups.DefaultDataDir(), _console);
        }

        if (!Directory.Exists(dataDir)) {
            throw new SetupException(L($"No existe la carpeta de datos '{dataDir}'.", $"The data folder '{dataDir}' does not exist."));
        }

        return new WorldBackups(Path.GetFullPath(dataDir), _console);
    }

    private int RestoreWorlds(string[] args) {
        if (args.Length == 0) {
            throw new SetupException(L("Uso: /restore-worlds <copia> [mundo|all] [carpeta de datos]",
                "Usage: /restore-worlds <backup> [world|all] [data folder]"));
        }

        var worlds = OpenWorlds(args.Length > 2 ? args[2] : string.Empty);
        var which = args.Length > 1 ? args[1] : "all";
        var ids = !string.Equals(which, "all", StringComparison.OrdinalIgnoreCase)
            ? new List<string> { which }
            : worlds.ListBackups().FirstOrDefault(backup => backup.Name == args[0])?.Worlds.Select(world => world.Id).ToList() ??
              new List<string>();
        var result = worlds.Restore(args[0], ids);
        if (result.PreviousBackup != null) {
            _console.Write(LogKind.Note, L("Lo que había quedó en la copia ", "What was there is in the backup ") + result.PreviousBackup);
        }

        foreach (var name in result.Restored) {
            _console.Write(LogKind.Ok, L("Restaurado: ", "Restored: ") + name);
        }

        foreach (var failure in result.Failed) {
            _console.Write(LogKind.Error, L("No se pudo restaurar, se queda como estaba: ", "Could not restore, left as it was: ") + failure);
        }

        return result.Failed.Count == 0 ? 0 : result.Restored.Count > 0 ? 2 : 1;
    }

    private void ListWorlds(WorldBackups worlds) {
        var current = worlds.ListWorlds();
        _console.Write(LogKind.Step, L("Mundos coop:", "Coop worlds:"));
        if (current.Count == 0) {
            _console.Write(LogKind.Note, L("Ninguno.", "None."));
        }

        foreach (var world in current) {
            _console.Write(LogKind.Note, $"{world.Id}  |  {SetupForm.Describe(world)}");
        }

        var backups = worlds.ListBackups();
        _console.Write(LogKind.Step, L("Copias:", "Backups:"));
        if (backups.Count == 0) {
            _console.Write(LogKind.Note, L("Ninguna.", "None."));
        }

        foreach (var backup in backups) {
            _console.Write(LogKind.Note, $"{backup.Name}  |  {SetupForm.Describe(backup)}");
            foreach (var world in backup.Worlds) {
                _console.Write(LogKind.Note, $"    {world.Id}  |  {SetupForm.Describe(world)}");
            }
        }
    }
}
