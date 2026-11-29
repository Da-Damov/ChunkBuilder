using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

public sealed class BackupViewModel : ViewModelBase
{
    private readonly IBackupService backupService;
    private readonly IDialogService dialogs;
    private string worldPath = string.Empty;
    private BackupInfo? selectedBackup;
    private string operationJson = "Выберите снимок, чтобы посмотреть operation.json.";
    private string status = string.Empty;

    public BackupViewModel(IBackupService backupService, IDialogService dialogs)
    {
        this.backupService = backupService;
        this.dialogs = dialogs;

        LoadCommand = new AsyncRelayCommand(LoadAsync);
        CreateBackupCommand = new AsyncRelayCommand(CreateBackupAsync, () => worldPath.Length > 0);
        RestoreCommand = new AsyncRelayCommand<BackupInfo?>(RestoreAsync, b => b is not null);
        ViewJsonCommand = new AsyncRelayCommand<BackupInfo?>(ViewJsonAsync, b => b is not null);

        Backups.Add(new BackupInfo(@"D:\games\backups\world_forest_260926-0912", "world_forest",
            new DateTimeOffset(2026, 11, 26, 9, 12, 0, TimeSpan.Zero), "(0,0,0)–(2,0,1)", 4_400_000, "op-0912"));
        Backups.Add(new BackupInfo(@"D:\games\backups\castle_map_191126-2240", "castle_map",
            new DateTimeOffset(2026, 11, 19, 22, 40, 0, TimeSpan.Zero), "весь мир", 40_574_720, "op-2240"));

        Journal.Add(new JournalEntry("26.11.2026 09:14", "Заполнить", "(0,0,0)–(2,0,1)", "успех"));
        Journal.Add(new JournalEntry("25.11.2026 18:02", "Импорт .bsbuild", "file: hall.bsbuild", "успех"));
    }

    public ObservableCollection<BackupInfo> Backups { get; } = new();
    public ObservableCollection<JournalEntry> Journal { get; } = new();

    public ICommand LoadCommand { get; }
    public ICommand CreateBackupCommand { get; }
    public ICommand RestoreCommand { get; }
    public ICommand ViewJsonCommand { get; }

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, value.Trim().Trim('"')))
                ((AsyncRelayCommand)CreateBackupCommand).NotifyCanExecuteChanged();
        }
    }

    public BackupInfo? SelectedBackup
    {
        get => selectedBackup;
        set => SetProperty(ref selectedBackup, value);
    }

    public string OperationJson { get => operationJson; private set => SetProperty(ref operationJson, value); }
    public string Status { get => status; private set => SetProperty(ref status, value); }

    private async Task LoadAsync()
    {
        if (worldPath.Length == 0) return;
        var items = await backupService.ListAsync(worldPath, CancellationToken.None);
        Backups.Clear();
        foreach (var item in items) Backups.Add(item);
        Status = $"Загружено снимков: {Backups.Count}.";
    }

    private async Task CreateBackupAsync()
    {
        string id = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss");
        string path = await backupService.CreateBackupAsync(worldPath, id, CancellationToken.None);
        Status = string.IsNullOrEmpty(path)
            ? "Заглушка Core: бэкап не создан."
            : "Бэкап создан: " + path;
        Journal.Insert(0, new JournalEntry(
            DateTimeOffset.Now.ToString("dd.MM.yyyy HH:mm"),
            "Бэкап",
            worldPath,
            string.IsNullOrEmpty(path) ? "заглушка" : "успех"));
    }

    private async Task RestoreAsync(BackupInfo? backup)
    {
        if (backup is null) return;
        bool ok = await dialogs.ConfirmAsync(
            "Восстановление бэкапа",
            $"Восстановить снимок от {backup.CreatedAt:G}? Текущие чанки будут заменены.",
            CancellationToken.None);
        if (!ok) return;

        await backupService.RestoreAsync(backup.Path, CancellationToken.None);
        Status = "Заглушка Core: восстановление не выполнено.";
    }

    private async Task ViewJsonAsync(BackupInfo? backup)
    {
        if (backup is null) return;
        OperationJson = await backupService.ReadOperationJsonAsync(backup.Path, CancellationToken.None);
    }
}
