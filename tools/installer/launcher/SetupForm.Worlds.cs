using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using static HKMultiplayer.Setup.Lang;

namespace HKMultiplayer.Setup;

/// <summary>El diálogo «Mundos coop»: las copias de los mundos, hacer una y restaurar.</summary>
internal sealed partial class SetupForm {
    /// <summary>Carpeta de datos del juego; null, la del usuario.</summary>
    internal string DataDir { get; set; }

    /// <summary>Un mundo en una línea: nombre, horas jugadas y último guardado.</summary>
    internal static string Describe(WorldSummary world) {
        var saved = world.LastSaved is { } date ? date.ToString("g") : L("fecha desconocida", "unknown date");
        return $"{world.Name}   ·   {world.PlayTime / 3600:0.0} h   ·   " + L("guardado ", "saved ") + saved;
    }

    /// <summary>Una copia en una línea: cuándo se hizo, de qué tipo es y cuántos mundos trae.</summary>
    internal static string Describe(WorldBackup backup) {
        var origin = backup.Origin switch {
            BackupOrigin.Auto => L("automática", "automatic"),
            BackupOrigin.BeforeRestore => L("antes de restaurar", "before restoring"),
            _ => L("hecha a mano", "made by hand")
        };
        var count = backup.Worlds.Count;
        return $"{backup.Date:g}   ·   {origin}   ·   " +
               (count == 1 ? L("1 mundo", "1 world") : L($"{count} mundos", $"{count} worlds"));
    }

    /// <summary>Un elemento de las listas del diálogo, con su texto.</summary>
    private sealed class Item<T> {
        internal T Value;
        internal string Text;
        public override string ToString() => Text;
    }

    private void ShowWorlds() {
        WorldBackups worlds;
        try {
            worlds = new WorldBackups(DataDir ?? WorldBackups.DefaultDataDir(), this);
        } catch (SetupException e) {
            ShowMessage(e.Message, MessageBoxIcon.Error);
            return;
        }

        using var dialog = new Form {
            Text = L("Mundos coop", "Coop worlds"), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(660, 478),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false,
            MinimizeBox = false, ShowInTaskbar = false, BackColor = Back, ForeColor = TextColor, Font = _fontText, Icon = Icon
        };
        var backups = new ListBox {
            Location = new Point(24, 46), Size = new Size(612, 138), BackColor = LogBack, ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, HorizontalScrollbar = true
        };
        var content = new CheckedListBox {
            Location = new Point(24, 220), Size = new Size(612, 110), BackColor = LogBack, ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, CheckOnClick = true, HorizontalScrollbar = true
        };
        var status = NewLabel(string.Empty, 24, 340, 612, 66, _fontText, Dim);
        var progress = new ProgressBar {
            Location = new Point(24, 410), Size = new Size(612, 4), Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 25, Visible = false
        };
        var create = NewButton(L("Hacer copia ahora", "Back up now"), 24, 422, 176, true);
        var restore = NewButton(L("Restaurar lo marcado", "Restore selected"), 210, 422, 196, false);
        var open = NewButton(L("Abrir carpeta", "Open folder"), 416, 422, 130, false);
        var close = NewButton(L("Cerrar", "Close"), 556, 422, 80, false);
        dialog.Controls.AddRange(new Control[] {
            NewLabel(L("Copias de tus mundos coop", "Backups of your coop worlds"), 24, 16, 612, 24, _fontBold, TextColor), backups,
            NewLabel(L("Mundos de la copia elegida", "Worlds in the selected backup"), 24, 194, 612, 24, _fontBold, TextColor),
            content, status, progress, create, restore, open, close
        });
        dialog.CancelButton = close;

        var busy = false;

        void Say(string text, Color color) {
            status.Text = text;
            status.ForeColor = color;
        }

        void UpdateRestore() => restore.Enabled = !busy && content.CheckedItems.Count > 0;

        void SetDialogBusy(bool value) {
            busy = value;
            progress.Visible = value;
            foreach (var control in new Control[] { backups, content, create, open, close }) {
                control.Enabled = !value;
            }

            UpdateRestore();
            dialog.Cursor = value ? Cursors.WaitCursor : Cursors.Default;
        }

        void ShowContent() {
            content.Items.Clear();
            if (backups.SelectedItem is Item<WorldBackup> selected) {
                foreach (var world in selected.Value.Worlds) {
                    content.Items.Add(new Item<WorldSummary> { Value = world, Text = Describe(world) }, true);
                }
            }

            UpdateRestore();
        }

        void Reload() {
            try {
                var list = worlds.ListBackups();
                var current = worlds.ListWorlds();
                backups.Items.Clear();
                foreach (var backup in list) {
                    backups.Items.Add(new Item<WorldBackup> { Value = backup, Text = Describe(backup) });
                }

                if (backups.Items.Count > 0) {
                    backups.SelectedIndex = 0;
                }

                ShowContent();
                if (list.Count == 0) {
                    Say(current.Count == 0
                        ? L("Aún no hay mundos coop ni copias.", "There are no coop worlds or backups yet.")
                        : L("Aún no hay copias. Pulsa \"Hacer copia ahora\".", "There are no backups yet. Click \"Back up now\"."),
                        Dim);
                } else if (current.Count == 0) {
                    Say(L("Ahora no hay ningún mundo coop.", "There are no coop worlds right now."), Dim);
                } else {
                    Say(L("Restaurar sustituye los mundos marcados por los de la copia; los demás no se tocan.",
                        "Restoring replaces the selected worlds with the ones in the backup; the others are not touched."), Dim);
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Say(WorldBackups.ErrorText(e), ErrorColor);
            }
        }

        // El trabajo va en otro hilo; mientras dura no se puede cerrar el diálogo
        async Task Run(Func<(string Text, Color Color)> work) {
            SetDialogBusy(true);
            (string Text, Color Color) result;
            try {
                result = await Task.Run(work);
            } catch (Exception e) {
                result = (WorldBackups.ErrorText(e), ErrorColor);
            }

            SetDialogBusy(false);
            Reload();
            Say(result.Text, result.Color);
            if (result.Color == ErrorColor) {
                MessageBox.Show(dialog, result.Text, "HKMultiplayer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        create.Click += async (_, _) => await Run(() => {
            var name = worlds.Backup(BackupOrigin.Manual);
            return name == null
                ? (L("No hay mundos coop que copiar.", "There are no coop worlds to back up."), WarnColor)
                : (L("Copia hecha.", "Backup done."), OkColor);
        });

        restore.Click += async (_, _) => {
            if (backups.SelectedItem is not Item<WorldBackup> selected) {
                return;
            }

            var chosen = content.CheckedItems.Cast<Item<WorldSummary>>().Select(item => item.Value).ToList();
            var current = worlds.ListWorlds();
            var replaced = new List<string>();
            var added = new List<string>();
            foreach (var world in chosen) {
                var now = current.FirstOrDefault(item => string.Equals(item.Id, world.Id, StringComparison.OrdinalIgnoreCase));
                if (now != null) {
                    replaced.Add(now.Name);
                } else {
                    added.Add(world.Name);
                }
            }

            var question = string.Empty;
            if (replaced.Count > 0) {
                question += L("Estos mundos se sustituyen por los de la copia:", "These worlds are replaced by the ones in the backup:") +
                            "\n\n" + string.Join("\n", replaced) + "\n\n";
            }

            if (added.Count > 0) {
                question += L("Estos mundos vuelven:", "These worlds come back:") + "\n\n" + string.Join("\n", added) + "\n\n";
            }

            question += L("Antes se guarda una copia de lo que hay. ¿Restaurar?",
                "A backup of what you have now is made first. Restore?");
            if (MessageBox.Show(dialog, question, "HKMultiplayer", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) {
                return;
            }

            var ids = chosen.Select(world => world.Id).ToList();
            await Run(() => {
                var result = worlds.Restore(selected.Value.Name, ids);
                return result.Failed.Count == 0
                    ? (L("Restaurado: ", "Restored: ") + string.Join(", ", result.Restored), OkColor)
                    : (L("No se pudo restaurar (se queda como estaba): ", "Could not restore (left as it was): ") +
                       string.Join("; ", result.Failed), ErrorColor);
            });
        };

        open.Click += (_, _) => {
            try {
                Directory.CreateDirectory(worlds.BackupsRoot);
                Open(worlds.BackupsRoot);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Say(e.Message, ErrorColor);
            }
        };
        close.Click += (_, _) => dialog.Close();
        backups.SelectedIndexChanged += (_, _) => ShowContent();
        // ItemCheck llega antes de cambiar la marca: se mira después
        content.ItemCheck += (_, _) => {
            if (dialog.IsHandleCreated) {
                dialog.BeginInvoke(new Action(UpdateRestore));
            }
        };
        dialog.FormClosing += (_, e) => e.Cancel = busy;
        dialog.Shown += (_, _) => {
            // Si una restauración se quedó a medias, se arregla antes de enseñar la lista (con el juego cerrado)
            try {
                worlds.Recover();
            } catch (Exception e) when (e is SetupException or IOException or UnauthorizedAccessException) {
            }

            Reload();
        };
        dialog.ShowDialog(this);
    }
}
