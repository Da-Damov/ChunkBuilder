using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Оболочка приложения: навигация, общий путь мира, прогресс, отмена и уведомления.
/// Все экраны создаются заранее и переключаются через ContentControl/ TabControl.
/// </summary>
public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly CancellationTokenSourceProvider cancellation = new();
    private NavigationItem importNavItem = null!;
    private ViewModelBase? currentPage;
    private ViewModelBase? activeDialog;
    private NavigationItem? currentNavItem;
    private string pageTitle = "Миры";
    private string worldPath = string.Empty;
    private bool isBusy;
    private double progressPercent;
    private int progressCurrent;
    private int progressTotal;
    private string toastMessage = string.Empty;
    private bool isToastVisible;

    public MainWindowViewModel(
        IWorldService? worldService = null,
        IBackupService? backupService = null,
        IBsBuildService? bsBuildService = null,
        IOperationRunner? operationRunner = null,
        IDialogService? dialogService = null,
        IContainerService? containerService = null)
    {
        worldService ??= new StubWorldService();
        backupService ??= new StubBackupService();
        bsBuildService ??= new StubBsBuildService();
        operationRunner ??= new StubOperationRunner();
        dialogService ??= new AvaloniaDialogService();
        containerService ??= new StubContainerService();

        WorldPage = new WorldPickerViewModel(worldService);
        OperationPage = new OperationViewModel(
            worldService,
            bsBuildService,
            operationRunner,
            dialogService,
            () => WorldPage.CurrentSpan,
            () => cancellation.Token);
        ImportPage = new ImportViewModel(worldService, operationRunner, dialogService);
        BackupPage = new BackupViewModel(backupService, dialogService);
        SettingsPage = new SettingsViewModel();
        CreatePage = new WorldCreatorViewModel(worldService, dialogService);
        ChestEditorPage = new ChestEditorViewModel(containerService);
        SignEditorPage = new SignEditorViewModel(containerService);

        OperationPage.ProgressStarted += (label, total) => StartProgress(label, total);
        OperationPage.ProgressChanged += (percent, current, total) => ReportProgress(percent, current, total);
        OperationPage.ProgressFinished += StopProgress;
        OperationPage.FilePickRequested += kind => FilePickRequested?.Invoke(kind);
        OperationPage.TargetWorldPickRequested += () => TargetWorldPickRequested?.Invoke();
        OperationPage.ToastRequested += ShowToast;

        ImportPage.ProgressStarted += (label, total) => StartProgress(label, total);
        ImportPage.ProgressChanged += (percent, current, total) => ReportProgress(percent, current, total);
        ImportPage.ProgressFinished += StopProgress;
        ImportPage.FilePickRequested += () => ImportFilePickRequested?.Invoke();
        ImportPage.ToastRequested += ShowToast;

        WorldPage.OperationRequested += RunFromWorldPage;
        WorldPage.OperationStartRequested += RunFromWorldPage;
        WorldPage.ContainerEditRequested += entry => ContainerEditRequested?.Invoke(entry);
        WorldPage.WorldPickerRequested += () => WorldPickerRequested?.Invoke();
        WorldPage.TargetWorldPickRequested += () => WorldTargetPickRequested?.Invoke();

        NavigateCommand = new RelayCommand<NavigationItem?>(Navigate);
        CancelCommand = new RelayCommand(Cancel, () => isBusy);
        SelectWorldCommand = new RelayCommand<string?>(path =>
        {
            if (!string.IsNullOrWhiteSpace(path)) SetWorldPath(path);
        });
        OpenWorldPickerCommand = new RelayCommand(() => WorldPickerRequested?.Invoke());

        var worldItem = Item("world", "Миры", "🌍", WorldPage);
        var createItem = Item("create", "Создать", "➕", CreatePage);
        var backupItem = Item("backups", "Бэкапы", "🛡", BackupPage);
        var importItem = Item("import", "Импорт", "📥", ImportPage);
        var settingsItem = Item("settings", "Настройки", "⚙", SettingsPage);

        // В прототипе пять разделов — без отдельных страниц «Операции/Сундуки/Таблички».
        NavigationItems = new ObservableCollection<NavigationItem>
        {
            worldItem, createItem, backupItem, importItem, settingsItem
        };
        MobileTabs = NavigationItems;

        CreatePage.CancelRequested += () => Navigate(worldItem);

        importNavItem = importItem;
        currentNavItem = worldItem;
        currentPage = WorldPage;
        ApplyNavigation(worldItem);

        // Демонстрационные данные proтотипа: мир выбран сразу, как на макете.
        const string demoWorld = @"D:\games\worlds\world_forest";
        worldPath = demoWorld;
        WorldPage.WorldPath = demoWorld;
        OperationPage.WorldPath = demoWorld;
        ImportPage.WorldPath = demoWorld;
        BackupPage.WorldPath = demoWorld;
        ChestEditorPage.WorldPath = demoWorld;
        SignEditorPage.WorldPath = demoWorld;
        CreatePage.ParentDirectory = @"D:\games\worlds";
    }

    public event Action<string>? FilePickRequested;
    public event Action? TargetWorldPickRequested;
    public event Action? ImportFilePickRequested;
    public event Action? WorldPickerRequested;
    public event Action? WorldTargetPickRequested;
    public event Action<ContainerEntry>? ContainerEditRequested;

    public WorldPickerViewModel WorldPage { get; }
    public OperationViewModel OperationPage { get; }
    public ImportViewModel ImportPage { get; }
    public BackupViewModel BackupPage { get; }
    public SettingsViewModel SettingsPage { get; }
    public WorldCreatorViewModel CreatePage { get; }
    public ChestEditorViewModel ChestEditorPage { get; }
    public SignEditorViewModel SignEditorPage { get; }

    public ObservableCollection<NavigationItem> NavigationItems { get; }
    public ObservableCollection<NavigationItem> MobileTabs { get; }

    public ICommand NavigateCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SelectWorldCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }

    public CancellationToken CancellationToken => cancellation.Token;

    public NavigationItem? CurrentNavItem
    {
        get => currentNavItem;
        set
        {
            if (SetProperty(ref currentNavItem, value) && value is not null)
                ApplyNavigation(value);
        }
    }

    public ViewModelBase? CurrentPage
    {
        get => currentPage;
        private set => SetProperty(ref currentPage, value);
    }

    /// <summary>Модальное окно поверх приложения (аналог .overlay из прототипа).</summary>
    public ViewModelBase? ActiveDialog
    {
        get => activeDialog;
        private set
        {
            if (SetProperty(ref activeDialog, value))
                OnPropertyChanged(nameof(HasActiveDialog));
        }
    }

    public bool HasActiveDialog => activeDialog is not null;

    public void SetActiveDialog(ViewModelBase? dialog) => ActiveDialog = dialog;

    public string PageTitle
    {
        get => pageTitle;
        private set => SetProperty(ref pageTitle, value);
    }

    public string WorldPath
    {
        get => worldPath;
        private set => SetProperty(ref worldPath, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
                ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
        }
    }

    public string ProgressLabel { get; private set; } = string.Empty;

    public double ProgressPercent
    {
        get => progressPercent;
        private set => SetProperty(ref progressPercent, value);
    }

    public int ProgressCurrent
    {
        get => progressCurrent;
        private set
        {
            if (SetProperty(ref progressCurrent, value))
                OnPropertyChanged(nameof(ProgressCount));
        }
    }

    public int ProgressTotal
    {
        get => progressTotal;
        private set
        {
            if (SetProperty(ref progressTotal, value))
                OnPropertyChanged(nameof(ProgressCount));
        }
    }

    public string ProgressCount => $"Чанк {ProgressCurrent} из {ProgressTotal}";

    public string ToastMessage
    {
        get => toastMessage;
        private set => SetProperty(ref toastMessage, value);
    }

    public bool IsToastVisible
    {
        get => isToastVisible;
        private set => SetProperty(ref isToastVisible, value);
    }

    public void SetWorldPath(string path)
    {
        string value = path.Trim().Trim('"');
        if (value.Length == 0) return;

        WorldPath = value;
        WorldPage.WorldPath = value;
        OperationPage.WorldPath = value;
        ImportPage.WorldPath = value;
        BackupPage.WorldPath = value;
        ChestEditorPage.WorldPath = value;
        SignEditorPage.WorldPath = value;
        CreatePage.ParentDirectory = System.IO.Path.GetDirectoryName(value) ?? string.Empty;
        SettingsPage.AddRecent(value);
        ShowToast("Мир открыт: " + System.IO.Path.GetFileName(value));
    }

    public void StartProgress(string label, int total)
    {
        cancellation.Reset();
        ProgressLabel = label;
        OnPropertyChanged(nameof(ProgressLabel));
        ProgressTotal = Math.Max(1, total);
        ProgressCurrent = 0;
        ProgressPercent = 0;
        IsBusy = true;
    }

    public void ReportProgress(double percent, int current, int total)
    {
        ProgressPercent = Math.Clamp(percent, 0, 100);
        ProgressCurrent = current;
        ProgressTotal = Math.Max(1, total);
    }

    public void StopProgress()
    {
        ProgressCurrent = ProgressTotal;
        ProgressPercent = 100;
        IsBusy = false;
        cancellation.DisposeCurrent();
    }

    public async void ShowToast(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        await Task.Delay(2600);
        IsToastVisible = false;
    }

    private void RunFromWorldPage(OperationKind kind)
    {
        if (kind == OperationKind.Import)
        {
            Navigate(importNavItem);
            return;
        }

        OperationPage.WorldPath = worldPath;
        OperationPage.BlockId = WorldPage.SelectedBlock.Id;
        OperationPage.Data = WorldPage.EffectiveData;
        OperationPage.Light = WorldPage.LightMode;
        OperationPage.OutputFile = WorldPage.ExportFileName;
        OperationPage.TargetWorldPath = WorldPage.TargetWorldPath;
        OperationPage.SelectedOperation = kind;

        if (OperationPage.RunCommand.CanExecute(null))
            OperationPage.RunCommand.Execute(null);
    }

    private NavigationItem Item(string key, string title, string glyph, ViewModelBase page) => new()
    {
        Key = key,
        Title = title,
        Glyph = glyph,
        ViewModel = page,
        Command = NavigateCommand
    };

    private void Navigate(NavigationItem? item)
    {
        if (item is null) return;
        if (!ReferenceEquals(currentNavItem, item))
            currentNavItem = item;
        OnPropertyChanged(nameof(CurrentNavItem));
        ApplyNavigation(item);
    }

    private void ApplyNavigation(NavigationItem item)
    {
        foreach (NavigationItem nav in NavigationItems)
            nav.IsActive = ReferenceEquals(nav, item);

        CurrentPage = item.ViewModel as ViewModelBase;
        PageTitle = item.Title;
    }

    private void Cancel() => cancellation.Cancel();

    /// <summary>Держатель CTS, позволяющий перезапускать операцию.</summary>
    private sealed class CancellationTokenSourceProvider
    {
        private CancellationTokenSource? source;

        public CancellationToken Token => source?.Token ?? CancellationToken.None;

        public void Reset()
        {
            source?.Dispose();
            source = new CancellationTokenSource();
        }

        public void Cancel() => source?.Cancel();

        public void DisposeCurrent()
        {
            source?.Dispose();
            source = null;
        }
    }
}
