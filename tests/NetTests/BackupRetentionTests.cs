using System;
using System.Collections.Generic;
using System.Linq;
using HKMultiplayer.Game.World;

namespace HKMultiplayer.Tests;

/// <summary>Qué copias de seguridad de un mundo se quedan: que la buena no se borre por abrir el mundo muchas veces.</summary>
public static partial class Program {
    private static void RunBackupRetentionTests() {
        Run("Copias: con muchas aperturas en un día quedan las 10 últimas y una por día de los anteriores", BackupsKeepRecentAndDaily);
        Run("Copias: las de rescate y de antes de restaurar no las borran las de cada sesión", BackupsKeepSpecial);
    }

    private static bool IsSessionBackup(string name) => !name.Contains("_rescue") && !name.Contains("_before-restore");

    private static void BackupsKeepRecentAndDaily() {
        var names = new List<string>();
        // 30 días con 3 copias cada uno, y hoy 25 copias seguidas
        var start = new DateTime(2026, 11, 1, 10, 0, 0);
        for (var day = 0; day < 30; day++) {
            for (var i = 0; i < 3; i++) {
                names.Add(start.AddDays(day).AddHours(i).ToString("yyyy-MM-dd_HH-mm-ss"));
            }
        }

        var today = start.AddDays(30);
        for (var i = 0; i < 25; i++) {
            names.Add(today.AddMinutes(i).ToString("yyyy-MM-dd_HH-mm-ss"));
        }

        var keep = BackupRetention.Keep(names, IsSessionBackup);
        var newest = names.OrderByDescending(n => n, StringComparer.Ordinal).Take(BackupRetention.Recent);
        Assert(newest.All(keep.Contains), "no quedaron las 10 últimas");
        // Las 10 últimas son todas de hoy: quedan además los 10 días anteriores, con la última copia de cada uno
        var daily = keep.Where(n => !n.StartsWith(today.ToString("yyyy-MM-dd"), StringComparison.Ordinal)).ToList();
        Assert(daily.Count == BackupRetention.Daily, $"quedaron {daily.Count} copias de días anteriores y no {BackupRetention.Daily}");
        for (var day = 29; day >= 20; day--) {
            var last = start.AddDays(day).AddHours(2).ToString("yyyy-MM-dd_HH-mm-ss");
            Assert(keep.Contains(last), $"falta la última copia del día {start.AddDays(day):yyyy-MM-dd}");
        }

        Assert(keep.Count == BackupRetention.Recent + BackupRetention.Daily, $"quedaron {keep.Count} copias");
    }

    private static void BackupsKeepSpecial() {
        var names = new List<string> { "2026-12-01_10-00-00_rescue", "2026-12-02_10-00-00_before-restore" };
        var start = new DateTime(2026, 12, 3, 10, 0, 0);
        for (var i = 0; i < 40; i++) {
            names.Add(start.AddMinutes(i).ToString("yyyy-MM-dd_HH-mm-ss"));
        }

        var keep = BackupRetention.Keep(names, IsSessionBackup);
        Assert(keep.Contains("2026-12-01_10-00-00_rescue"), "se borró la copia de rescate");
        Assert(keep.Contains("2026-12-02_10-00-00_before-restore"), "se borró la copia de antes de restaurar");
        Assert(keep.Count(IsSessionBackup) == BackupRetention.Recent, "las de un solo día no son solo las 10 últimas");
    }
}
