using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels.Dialogs;
using JournalModule = ChunkBuilder.Journal;

namespace ChunkBuilder.ViewModels;

/// <summary>Вкладка «Бэкапы»: только Core BackupService / RestoreService / Journal.</summary>
public sealed class BackupsViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly IDialogService dialogs;
    private readonly Func<ChunkSpan> spanProvider;

    private string worldPath = string.Empty;
    private BackupRow? selectedBackup;
    private string operationJson = "Выберите снимок, чтобы посмотреть operation.json.";
    private string status = "Выберите мир, чтобы увидеть бэкапы.";
    private bool isBusy;

    public BackupsViewModel(AppServices services, IDialogService dialogs, Func<ChunkSpan> spanProvider)
    {
        this.services = services;
        this.dialogs = dialogs;
        this.spanProvider = spanProvider;

        RefreshCommand = new RelayCommand(Refresh);
        CreateBackupCommand = new AsyncRelayCommand(CreateBackupAsync, () => worldPath.Length > 0 && !isBusy);
        RestoreCommand = new AsyncRelayCommand<BackupRow?>(RestoreAsync, b => b is not null && !isBusy);
        ViewJsonCommand = new RelayCommand<BackupRow?>(ViewJson, b => b is not null);

        services.Settings.SettingsChanged += _ => Dispatcher.UIThread.Post(Refresh);
    }

    public ObservableCollection<BackupRow> Backups { get; } = new();
    public ObservableCollection<JournalRow> Journal { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand CreateBackupCommand { get; }
    public ICommand RestoreCommand { get; }
    public ICommand ViewJsonCommand { get; }

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (!SetProperty(ref worldPath, BlockResolver.CleanPath(value)))
                return;
            ((AsyncRelayCommand)CreateBackupCommand).NotifyCanExecuteChanged();
            Refresh();
        }
    }

    public BackupRow? SelectedBackup
    {
        get => selectedBackup;
        set => SetProperty(ref selectedBackup, value);
    }

    public string OperationJson
    {
        get => operationJson;
        private set => SetProperty(ref operationJson, value);
    }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool IsDesktop => !OperatingSystem.IsAndroid();

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            ((AsyncRelayCommand)CreateBackupCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand<BackupRow?>)RestoreCommand).NotifyCanExecuteChanged();
        }
    }

    public void Refresh()
    {
        Backups.Clear();
        Journal.Clear();

        if (worldPath.Length == 0)
        {
            Status = "Выберите мир, чтобы увидеть бэкапы.";
            return;
        }

        string worldName = WorldPaths.WorldName(worldPath);
        foreach (BackupInfo info in services.Backups.ListBackups(worldName))
        {
            Backups.Add(new BackupRow(
                info.OpId,
                info.WorldName,
                info.CreatedUtc,
                info.FileCount.ToString(CultureInfo.InvariantCulture) + " файлов",
                GetBackupSize(info.BackupPath),
                info.OperationType,
                info.Status,
                info.BackupPath));
        }

        foreach (JournalRecord record in JournalModule.ReadAll(services.DataPaths).AsEnumerable().Reverse())
        {
            string time = record.TimeUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("ru-RU"));
            string range = record.World + (record.Files.Count == 0
                ? string.Empty
                : ", " + record.Files.Count + " файлов");
            Journal.Add(new JournalRow(time, record.Type, range, record.Status));
        }

        Status = Backups.Count == 0
            ? "Бэкапов для этого мира пока нет."
            : "Бэкапов: " + Backups.Count.ToString(CultureInfo.InvariantCulture) + ".";
    }

    /// <summary>Размер снимка бэкапа: сумма файлов папки снимка.</summary>
    static long GetBackupSize(string backupPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(backupPath) || !Directory.Exists(backupPath))
                return 0;

            long total = 0;
            foreach (string file in Directory.EnumerateFiles(backupPath))
                total += new FileInfo(file).Length;
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return 0;
        }
    }

    private async Task CreateBackupAsync()
    {
        if (worldPath.Length == 0 || isBusy)
            return;

        IsBusy = true;
        try
        {
            ChunkSpan span = spanProvider();
            string worldName = WorldPaths.WorldName(worldPath);
            string rangeText = string.Format(CultureInfo.GetCultureInfo("ru-RU"),
                "HUD ({0}, {1}, {2}) .. ({3}, {4}, {5})",
                span.OriginX, span.OriginZ, span.OriginY,
                span.LastX, span.LastZ, span.LastY);
            BackupScopeSelection selection = new BackupScopeSelection
            {
                WorldPath = worldPath,
                From = new HudPoint(span.OriginX, span.OriginZ, span.OriginY),
                To = new HudPoint(span.LastX, span.LastZ, span.LastY)
            };
            List<RecentWorldRow> recents = new();
            foreach (WorldInfo worldInfo in services.RecentWorlds.GetRecentWorlds())
                recents.Add(new RecentWorldRow(worldInfo.Name, worldInfo.FullPath, worldInfo.LastOpenedUtc, worldInfo.Exists));
            BackupScopeChoice? choice = await dialogs.ConfirmBackupScopeAsync(
                worldName, rangeText, checked((int)Math.Min(int.MaxValue, span.Count)),
                selection, recents, worldPath, CancellationToken.None);
            if (choice is null)
            {
                Status = "Создание бэкапа отменено.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(selection.WorldPath)
                && !string.Equals(BlockResolver.CleanPath(selection.WorldPath), BlockResolver.CleanPath(worldPath), StringComparison.Ordinal))
            {
                WorldPath = selection.WorldPath;
            }

            BackupScope scope = choice.Value switch
            {
                BackupScopeChoice.WholeWorld => BackupScope.WholeWorld,
                BackupScopeChoice.CustomRange or BackupScopeChoice.CurrentRange => BackupScope.CurrentRange,
                _ => BackupScope.CurrentRange
            };

            string targetWorldPath = BlockResolver.CleanPath(selection.WorldPath ?? worldPath);
            ChunkSpan? backupSpan = scope == BackupScope.WholeWorld
                ? null
                : BuildSpan(selection);

            BackupPlan plan = await Task.Run(() => services.Backups.BuildPlan(targetWorldPath, scope, backupSpan));
            if (!plan.Ok)
            {
                Status = "Не удалось построить план бэкапа: " + string.Join("; ", plan.Errors);
                return;
            }

            string opId = "manual-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["scope"] = scope.ToString()
            };
            if (scope == BackupScope.CurrentRange)
            {
                parameters["rangeHudFrom"] = $"{backupSpan!.Value.OriginX},{backupSpan!.Value.OriginZ},{backupSpan!.Value.OriginY}";
                parameters["rangeHudTo"] = $"{backupSpan!.Value.LastX},{backupSpan!.Value.LastZ},{backupSpan!.Value.LastY}";
            }

            BackupInfo info = await Task.Run(() => services.Backups.CreateBackup(plan, opId, "manual", parameters));
            services.Backups.UpdateResult(info.BackupPath, "ok", info.FileCount, 0, 0,
                new List<string>(), new List<string>(plan.Warnings));

            Status = (scope == BackupScope.WholeWorld ? "Бэкап всего мира создан: " : "Бэкап диапазона создан: ")
                + info.BackupPath;
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка бэкапа: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Диапазон из выбора диалога бэкапа: HUD (X, Z, Y) → Core ChunkSpan.</summary>
    static ChunkSpan BuildSpan(BackupScopeSelection selection)
    {
        HudPoint from = selection.From ?? new HudPoint(0, 0, 0);
        HudPoint to = selection.To is null || !selection.To.HasValue ? from : selection.To.Value;
        return ChunkSpan.Between(from, to);
    }

    private async Task RestoreAsync(BackupRow? backup)
    {
        if (backup is null || isBusy)
            return;

        RestorePlan plan = services.Restore.BuildPlan(backup.BackupPath);
        if (!plan.Ok)
        {
            Status = "План восстановления отклонён: " + string.Join("; ", plan.Errors);
            return;
        }

        bool ok = await dialogs.ConfirmAsync(
            "Восстановление бэкапа",
            "Восстановить снимок «" + backup.OpId + "»? Перед восстановлением будет создан свежий бэкап.",
            CancellationToken.None, "Восстановить", danger: true);
        if (!ok)
        {
            Status = "Восстановление отменено.";
            return;
        }

        IsBusy = true;
        try
        {
            var options = new OperationOptions { CancellationToken = CancellationToken.None };
            RestoreResult result = await Task.Run(() => services.Restore.Restore(plan, options));
            Status = result.Status == "ok"
                ? "Бэкап восстановлен. Файлов: " + result.Restored.ToString(CultureInfo.InvariantCulture)
                : "Восстановление: " + result.Status + (result.Errors.Count == 0 ? "" : " — " + string.Join("; ", result.Errors));
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка восстановления: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ViewJson(BackupRow? backup)
    {
        if (backup is null)
            return;
        OperationJson = services.Backups.ReadOperationJson(backup.BackupPath);
    }


}
