using System;
using System.Collections.Generic;
using System.Linq;
using HKMultiplayer.Game.World;
using UnityEngine;
using UnityEngine.UI;

namespace HKMultiplayer.UI;

/// <summary>
/// Copias de seguridad de un mundo, desde su fila en «Hostear un mundo»: la lista de copias (cada vez que se abrió el
/// mundo, los rescates y las de antes de restaurar), quién hay en cada una y qué lleva cada personaje, y restaurar el
/// mundo entero o solo el personaje de un invitado. Así el host lo resuelve solo, sin mover archivos ni mandar nada.
/// </summary>
internal sealed partial class MultiplayerMenu {
    private const int BackupsPage = 100;
    private const int BackupDetailPage = 101;
    private const int RestoreConfirmPage = 102;

    /// <summary>Copias por página de la lista (más no caben en la pantalla).</summary>
    private const int BackupsPerPage = 7;

    private const int BackupTextSize = 30;

    /// <summary>Personajes por página del detalle de una copia.</summary>
    private const int CharactersPerPage = 4;

    private int _detailOffset;

    private GameObject _backupsContent;
    private GameObject _backupDetailContent;
    private Text _restoreQuestion;
    private Text _restoreDetail;

    private CoopWorldInfo _backupWorld;
    private List<BackupInfo> _backups = new();
    private int _backupsOffset;

    /// <summary>Copia abierta en el detalle (null: el mundo tal como está ahora).</summary>
    private BackupInfo _openBackup;

    /// <summary>Lo que se va a restaurar: el personaje de un invitado, o null para el mundo entero.</summary>
    private SavedCharacter _restoreCharacter;

    private void BuildBackupPages() {
        var list = NewPage(BackupsPage);
        _backupsContent = AddColumn(list, "Backups");

        var detail = NewPage(BackupDetailPage);
        _backupDetailContent = AddColumn(detail, "BackupDetail");

        var confirm = NewPage(RestoreConfirmPage);
        _restoreQuestion = AddText(confirm, string.Empty, HeadingSize, title: true);
        _restoreDetail = AddText(confirm, string.Empty, 34);
        _restoreDetail.GetComponent<LayoutElement>().preferredHeight = 34 * 4f;
        AddSpace(confirm, 10);
        AddButton(confirm, Lang.T("Cancelar", "Cancel"), () => ShowPage(BackupDetailPage));
        AddButton(confirm, Lang.T("Restaurar", "Restore"), ConfirmRestore);
    }

    private static GameObject AddColumn(GameObject page, string name) {
        var column = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
        column.transform.SetParent(page.transform, false);
        var layout = column.GetComponent<VerticalLayoutGroup>();
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childAlignment = TextAnchor.UpperCenter;
        return column;
    }

    private static void Clear(GameObject content) {
        foreach (Transform child in content.transform) {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
    }

    /// <summary>Desde la fila del mundo: abre su lista de copias.</summary>
    private void OpenBackups(CoopWorldInfo world) {
        _backupWorld = world;
        _backups = WorldStore.ListBackups(world.Id);
        _backupsOffset = 0;
        RefreshBackups();
        ShowPage(BackupsPage);
    }

    private void RefreshBackups() {
        Clear(_backupsContent);
        AddText(_backupsContent, Lang.F("Copias de «{0}»", "Backups of \"{0}\"", _backupWorld.Name), HeadingSize, title: true);
        var intro = AddText(_backupsContent, Lang.T(
            "Se hace una cada vez que abres el mundo, y otra si un personaje llega con menos progreso del que tenía. Elige una para ver quién hay y qué lleva cada uno.",
            "One is made every time you open the world, and another if a character arrives with less progress than before. Pick one to see who is in it and what each one has."), BackupTextSize);
        intro.GetComponent<LayoutElement>().preferredHeight = BackupTextSize * 3.2f;
        AddSpace(_backupsContent, 6);
        AddButton(_backupsContent, Lang.T("Ver cómo está ahora", "See how it is now"), () => OpenBackupDetail(null), 36);

        if (_backups.Count == 0) {
            AddText(_backupsContent, Lang.T("Este mundo aún no tiene copias: se hace una la próxima vez que lo abras.",
                "This world has no backups yet: one is made the next time you open it."), BackupTextSize);
        }

        foreach (var backup in _backups.Skip(_backupsOffset).Take(BackupsPerPage)) {
            var target = backup;
            AddButton(_backupsContent, BackupLabel(backup), () => OpenBackupDetail(target), 32, 1300);
        }

        var paging = AddRow(_backupsContent, "Paging", 70, 30);
        if (_backupsOffset > 0) {
            AddButton(paging, Lang.T("Más recientes", "Newer"), () => {
                _backupsOffset = Math.Max(0, _backupsOffset - BackupsPerPage);
                RefreshBackups();
                SelectFirst();
            }, 32, 360);
        }

        if (_backupsOffset + BackupsPerPage < _backups.Count) {
            AddButton(paging, Lang.T("Más antiguas", "Older"), () => {
                _backupsOffset += BackupsPerPage;
                RefreshBackups();
                SelectFirst();
            }, 32, 360);
        }

        SetFirst(BackupsPage, null);
    }

    private static string BackupLabel(BackupInfo backup) {
        var date = backup.Date.ToString("dd/MM/yyyy HH:mm");
        var time = CharacterSummary.FormatTime(backup.HostPlayTime);
        var label = backup.Characters == 1
            ? Lang.F("{0}  ·  host {1}  ·  1 invitado", "{0}  ·  host {1}  ·  1 guest", date, time)
            : Lang.F("{0}  ·  host {1}  ·  {2} invitados", "{0}  ·  host {1}  ·  {2} guests", date, time, backup.Characters);
        return label + backup.Kind switch {
            BackupKind.Rescue => Lang.T("  ·  rescate", "  ·  rescue"),
            BackupKind.BeforeRestore => Lang.T("  ·  antes de restaurar", "  ·  before restoring"),
            BackupKind.BeforeTakeover => Lang.T("  ·  antes de tomar el mundo", "  ·  before taking over"),
            BackupKind.BeforeCopy => Lang.T("  ·  antes de recibir una copia", "  ·  before receiving a copy"),
            _ => string.Empty
        };
    }

    private void OpenBackupDetail(BackupInfo backup) {
        _openBackup = backup;
        _detailOffset = 0;
        RefreshBackupDetail();
        ShowPage(BackupDetailPage);
    }

    private void RefreshBackupDetail() {
        Clear(_backupDetailContent);
        var backup = _openBackup;
        var characters = WorldStore.ReadCharacters(_backupWorld.Id, backup?.Name);
        // Para comparar con lo de ahora (no hace falta si lo abierto ya es lo de ahora)
        var current = backup == null ? null : WorldStore.ReadCharacters(_backupWorld.Id, null);
        AddText(_backupDetailContent, backup == null
            ? Lang.F("«{0}» ahora", "\"{0}\" now", _backupWorld.Name)
            : Lang.F("Copia del {0}", "Backup from {0}", backup.Date.ToString("dd/MM/yyyy HH:mm")), HeadingSize, title: true);
        AddSpace(_backupDetailContent, 6);
        if (characters.Count == 0) {
            AddText(_backupDetailContent, Lang.T("No se pudo leer esta copia.", "This backup could not be read."), 34);
        }

        // Por páginas: en un mundo pueden quedar personajes de muchos amigos y no caben todos en la pantalla
        _detailOffset = Math.Min(_detailOffset, Math.Max(0, characters.Count - 1));
        foreach (var character in characters.Skip(_detailOffset).Take(CharactersPerPage)) {
            // El nombre y, si es un invitado de una copia, su botón de restaurar en la misma fila
            var row = AddRow(_backupDetailContent, "Character", 56, 80);
            var label = AddText(row, $"{CharacterName(character)}{Comparison(character, current)}", 32);
            label.color = new Color(1f, 0.95f, 0.75f, 0.95f);
            if (backup != null && !character.IsHost) {
                var target = character;
                AddButton(row, Lang.T("Restaurar", "Restore"), () => AskRestore(target), 30, 260);
            }

            AddText(_backupDetailContent, character.Summary.ToDisplay(), BackupTextSize);
            AddSpace(_backupDetailContent, 10);
        }

        var paging = AddRow(_backupDetailContent, "Paging", 64, 30);
        if (_detailOffset > 0) {
            AddButton(paging, Lang.T("Anteriores", "Previous"), () => {
                _detailOffset = Math.Max(0, _detailOffset - CharactersPerPage);
                RefreshBackupDetail();
                SelectFirst();
            }, 30, 320);
        }

        if (_detailOffset + CharactersPerPage < characters.Count) {
            AddButton(paging, Lang.T("Siguientes", "Next"), () => {
                _detailOffset += CharactersPerPage;
                RefreshBackupDetail();
                SelectFirst();
            }, 30, 320);
        }

        if (backup != null && characters.Count > 0) {
            AddButton(_backupDetailContent, Lang.T("Restaurar el mundo entero a esta copia", "Restore the whole world to this backup"),
                () => AskRestore(null), 36);
        }

        SetFirst(BackupDetailPage, null);
    }

    private static string CharacterName(SavedCharacter character) {
        if (character.IsHost) {
            return Lang.T("Host (tu personaje)", "Host (your character)");
        }

        var name = string.IsNullOrEmpty(character.Name)
            ? Lang.F("Invitado sin nombre ({0})", "Unnamed guest ({0})", WorldStore.Short(character.Key))
            : character.Name;
        return Lang.F("{0}  ·  guardado el {1}", "{0}  ·  saved {1}", name, character.LastSaved.ToString("dd/MM/yyyy HH:mm"));
    }

    /// <summary>Si en la copia este personaje tiene más que ahora (o ya no está ahora): para encontrar la buena de un vistazo.</summary>
    private static string Comparison(SavedCharacter character, List<SavedCharacter> current) {
        if (current == null) {
            return string.Empty;
        }

        var now = current.FirstOrDefault(c => c.IsHost == character.IsHost && c.Key == character.Key);
        if (now == null) {
            return Lang.T("  ·  ya no está", "  ·  not there now");
        }

        return CharacterSummary.Losses(character.Summary, now.Summary).Count > 0
            ? Lang.T("  ·  tenía más que ahora", "  ·  had more than now")
            : string.Empty;
    }

    private void AskRestore(SavedCharacter character) {
        _restoreCharacter = character;
        var date = _openBackup.Date.ToString("dd/MM/yyyy HH:mm");
        if (character == null) {
            _restoreQuestion.text = Lang.F("¿Volver «{0}» a la copia del {1}?", "Restore \"{0}\" to the backup from {1}?",
                _backupWorld.Name, date);
            _restoreDetail.text = Lang.T(
                "Vuelve todo: el mundo, tu personaje y los de tus amigos que había entonces. Lo de ahora queda guardado en una copia «antes de restaurar», por si quieres deshacerlo.",
                "Everything goes back: the world, your character and your friends' characters from then. The current state is kept in a \"before restoring\" backup, in case you want to undo it.");
        } else {
            _restoreQuestion.text = Lang.F("¿Volver a {0} a la copia del {1}?", "Restore {0} to the backup from {1}?",
                string.IsNullOrEmpty(character.Name) ? WorldStore.Short(character.Key) : character.Name, date);
            _restoreDetail.text = Lang.T(
                "Solo vuelve su personaje: el mundo y los demás se quedan como están. Lo de ahora queda guardado en una copia «antes de restaurar», por si quieres deshacerlo.",
                "Only their character goes back: the world and everyone else stay as they are. The current state is kept in a \"before restoring\" backup, in case you want to undo it.");
        }

        ShowPage(RestoreConfirmPage);
    }

    private void ConfirmRestore() {
        if (_backupWorld == null || _openBackup == null || CoopSaves.ActiveWorld != null) {
            ShowPage(HostPage);
            return;
        }

        var restored = WorldStore.Settle(_backupWorld) && (_restoreCharacter == null
            ? WorldStore.RestoreWorld(_backupWorld, _openBackup.Name)
            : WorldStore.RestoreCharacter(_backupWorld, _openBackup.Name, _restoreCharacter.Key));
        _hostStatus.text = restored
            ? Lang.T("Copia restaurada. Lo de antes quedó en una copia «antes de restaurar».",
                "Backup restored. The previous state was kept in a \"before restoring\" backup.")
            : Lang.T("No se pudo restaurar la copia (mira el registro del mod).",
                "The backup could not be restored (see the mod's log).");
        ShowPage(HostPage);
    }

    /// <summary>Volver atrás desde las páginas de copias; false si la página no es de las suyas.</summary>
    private bool BackupsBack() {
        switch (CurrentPage) {
            case BackupsPage:
                ShowPage(HostPage);
                return true;
            case BackupDetailPage:
                ShowPage(BackupsPage);
                return true;
            case RestoreConfirmPage:
                ShowPage(BackupDetailPage);
                return true;
            default:
                return false;
        }
    }
}
