using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Оболочка приложения: разделы «Миры», «Создать», «Редактор», «Бэкапы», «Импорт», «Настройки».
/// Экраны делегируют в Core-бэкенды; своего чтения файлов и координатной математики в UI нет.
/// </summary>
public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly CancellationTokenSourceProvider cancellation = new();
    private readonly AppServices services;
    private readonly BackupsViewModel backupCore;
    private readonly CreateViewModel createCore;
    private readonly NavigationItem worldNavItem;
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

    public MainWindowViewModel(AppServices? services = null, IDialogService? dialogService = null)
    {
        this.services = services ?? new AppServices();
        Dialogs = dialogService ?? new AvaloniaDialogService();

        HomePage = new HomeViewModel(this.services, Dialogs, () => cancellation.Token);
        backupCore = new BackupsViewModel(this.services, Dialogs, () => HomePage.CurrentSpan);
        SettingsPage = new SettingsViewModel(this.services);
        createCore = new CreateViewModel(this.services, Dialogs, () => cancellation.Token);

        WorldPage = new WorldPickerViewModel(HomePage, this.services, Dialogs);
        WorldPage.WorldPathChangeRequested += SetWorldPath;
        GenerationPage = new GenerationViewModel(HomePage, this.services, Dialogs);
        GenerationPage.WorldPathChangeRequested += SetWorldPath;
        GenerationPage.Scripts.WorldPathChangeRequested += SetWorldPath;
        GenerationPage.Scripts.OperationCompleted += RefreshAfterOperation;
        GenerationPage.Scripts.OperationCompleted += () => ShowToast("Скриптовая генерация завершена.");
        ImportPage = new ImportViewModel(HomePage);
        BackupPage = new BackupViewModel(backupCore);
        CreatePage = new WorldCreatorViewModel(createCore);
        EditorPage = new EditorViewModel(HomePage, this.services, Dialogs);

        HomePage.ProgressStarted += (label, total) => StartProgress(label, total);
        HomePage.ProgressChanged += (percent, current, total) => ReportProgress(percent, current, total);
        HomePage.ProgressFinished += StopProgress;
        HomePage.OperationCompleted += RefreshAfterOperation;
        HomePage.ToastRequested += ShowToast;
        HomePage.WorldPickerRequested += () => WorldPickerRequested?.Invoke();
        HomePage.TargetWorldPickRequested += () => WorldTargetPickRequested?.Invoke();
        HomePage.ImportFilePickRequested += () => ImportFilePickRequested?.Invoke();
        HomePage.ExportFilePickRequested += () => ExportFilePickRequested?.Invoke();

        ImportPage.ToastRequested += ShowToast;

        SettingsPage.BackupDirectoryPickRequested += () => BackupDirectoryPickRequested?.Invoke();
        SettingsPage.BackupRootChanged += path =>
        {
            this.services.UseBackupRoot(path);
            backupCore.Refresh();
            RefreshAfterOperation();
        };

        createCore.CancelRequested += () =>
        {
            cancellation.Cancel();
            Navigate(worldNavItem);
        };
        createCore.WorldPickerRequested += () => WorldPickerRequested?.Invoke();
        createCore.ProgressStarted += (label, total) => StartProgress(label, total);
        createCore.ProgressChanged += (percent, current, total) => ReportProgress(percent, current, total);
        createCore.ProgressFinished += StopProgress;
        createCore.OperationCompleted += RefreshAfterOperation;
        createCore.ToastRequested += ShowToast;
        SettingsPage.OpenWorldRequested += path => SetWorldPath(path);
        SettingsPage.ClearHistoryRequested += ConfirmClearHistoryAsync;

        AppServices appServices = this.services;
        appServices.Settings.SettingsChanged += _ => SetOnUiThread(RefreshAfterOperation);
        appServices.RecentWorlds.RecentWorldsChanged += _ => SetOnUiThread(SettingsPage.RefreshRecents);
        appServices.UiPreferences.Changed += () => SetOnUiThread(NotifyLayoutChanged);

        NavigateCommand = new RelayCommand<NavigationItem?>(Navigate);
        CancelCommand = new RelayCommand(Cancel, () => isBusy);
        OpenWorldPickerCommand = new RelayCommand(() => WorldPickerRequested?.Invoke());
        SelectWorldCommand = new RelayCommand<string?>(path =>
        {
            if (!string.IsNullOrWhiteSpace(path)) SetWorldPath(path);
        });
        OpenBackupFolderCommand = new RelayCommand(() => BackupFolderOpenRequested?.Invoke());

        var worldItem = Item("world", "Миры", "world", WorldPage);
        worldNavItem = worldItem;

        NavigationItems = new ObservableCollection<NavigationItem>
        {
            worldItem,
            Item("generate", "Генерация", "generation", GenerationPage),
            Item("create", "Создать", "create", CreatePage),
            Item("editor", "Редактор", "redactor", EditorPage),
            Item("backups", "Бэкапы", "backup", BackupPage),
            Item("import", "Импорт", "import", ImportPage),
            Item("settings", "Настройки", "settings", SettingsPage)
        };
        MobileTabs = NavigationItems;

        currentNavItem = worldItem;
        currentPage = WorldPage;
        ApplyNavigation(worldItem);

        string? last = this.services.Settings.GetCurrent().LastWorld;
        if (!string.IsNullOrWhiteSpace(last) && Directory.Exists(last))
            SetWorldPath(last);
    }

    public event Action? ExportFilePickRequested;
    public event Action? ImportFilePickRequested;
    public event Action? WorldPickerRequested;
    public event Action? WorldTargetPickRequested;
    public event Action? BackupDirectoryPickRequested;
    public event Action? BackupFolderOpenRequested;

    public IDialogService Dialogs { get; }
    public AppServices Services => services;

    /// <summary>Core-бэкенд операций: используется проводкой drag&amp;drop оболочки.</summary>
    public HomeViewModel HomePage { get; }

    /// <summary>Экраны разделов.</summary>
    public WorldPickerViewModel WorldPage { get; }
    public GenerationViewModel GenerationPage { get; }
    public ImportViewModel ImportPage { get; }
    public BackupViewModel BackupPage { get; }
    public SettingsViewModel SettingsPage { get; }
    public WorldCreatorViewModel CreatePage { get; }
    public EditorViewModel EditorPage { get; }

    public ObservableCollection<NavigationItem> NavigationItems { get; }
    public ObservableCollection<NavigationItem> MobileTabs { get; }

    public ICommand NavigateCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SelectWorldCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }
    public ICommand OpenBackupFolderCommand { get; }

    public bool IsAndroid => OperatingSystem.IsAndroid();
    public bool IsDesktop => !IsAndroid;
    public bool AllowDragDrop => IsDesktop && SettingsPage.DragDropEnabled;

    /// <summary>Текущая раскладка оболочки: вертикальная (слева/справа) или горизонтальная (сверху/снизу).</summary>
    public ShellLayoutMode Layout => services.UiPreferences.Layout;

    public bool IsHorizontalNav =>
        Layout is ShellLayoutMode.HorizontalStart or ShellLayoutMode.HorizontalEnd;

    public bool IsVerticalNav => !IsHorizontalNav;

    /// <summary>Сторона, к которой прижата навигация: «обычная» или «перевёрнутая» раскладка.</summary>
    public Dock NavDock => Layout switch
    {
        ShellLayoutMode.HorizontalStart => Dock.Top,
        ShellLayoutMode.HorizontalEnd => Dock.Bottom,
        ShellLayoutMode.VerticalStart => Dock.Left,
        _ => Dock.Right
    };

    /// <summary>Разделитель навигации рисуется только со стороны рабочей области.</summary>
    public Thickness VerticalNavBorder => Layout == ShellLayoutMode.VerticalStart
        ? new Thickness(0, 0, 1, 0)
        : new Thickness(1, 0, 0, 0);

    public Thickness HorizontalNavBorder => Layout == ShellLayoutMode.HorizontalStart
        ? new Thickness(0, 0, 0, 1)
        : new Thickness(0, 1, 0, 0);

    /// <summary>На телефоне боковая панель должна оставлять место содержимому.</summary>
    public double NavSideWidth => IsAndroid ? 132 : 212;
    public double NavBarHeight => IsAndroid ? 62 : 60;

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

    /// <summary>Модальный слой поверх приложения.</summary>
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

    public string ProgressCount => $"Файл {ProgressCurrent} из {ProgressTotal}";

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
        string value = BlockResolver.CleanPath(path);
        if (value.Length == 0) return;
        if (!Directory.Exists(value))
        {
            ShowToast("Папка мира не найдена: " + value);
            return;
        }

        services.RecentWorlds.Add(value);
        services.Settings.Update(s => s.LastWorld = value);

        WorldPath = value;
        HomePage.WorldPath = value;
        backupCore.WorldPath = value;
        createCore.SetWorldFolder(value);

        RefreshAfterOperation();
        ShowToast("Мир открыт: " + WorldPaths.WorldName(value));
    }

    public void RefreshAfterOperation()
    {
        backupCore.Refresh();
        SettingsPage.Refresh();
        WorldPage.RefreshContainers();
        EditorPage.RefreshContainers();
        CreatePage.Refresh();
        OnPropertyChanged(nameof(AllowDragDrop));
    }

    /// <summary>Очистка истории недавних миров всегда идёт через общий диалог подтверждения.</summary>
    private async void ConfirmClearHistoryAsync()
    {
        bool confirmed = await Dialogs.ConfirmAsync(
            "Очистить историю",
            "Удалить список недавних миров? Текущие настройки и папки миров не изменятся.",
            CancellationToken.None, "Очистить", danger: true);
        if (confirmed)
            SettingsPage.RequestClearHistory();
    }

    public void StartProgress(string label, int total)
    {
        cancellation.Reset();
        SetOnUiThread(() =>
        {
            ProgressLabel = label;
            OnPropertyChanged(nameof(ProgressLabel));
            ProgressTotal = Math.Max(1, total);
            ProgressCurrent = 0;
            ProgressPercent = 0;
            IsBusy = true;
        });
    }

    public void ReportProgress(double percent, int current, int total) => SetOnUiThread(() =>
    {
        ProgressPercent = Math.Clamp(percent, 0, 100);
        ProgressCurrent = current;
        ProgressTotal = Math.Max(1, total);
    });

    public void StopProgress() => SetOnUiThread(() =>
    {
        ProgressCurrent = ProgressTotal;
        ProgressPercent = 100;
        IsBusy = false;
        cancellation.DisposeCurrent();
    });

    public async void ShowToast(string message)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ToastMessage = message;
            IsToastVisible = true;
        });
        await Task.Delay(2600);
        await Dispatcher.UIThread.InvokeAsync(() => IsToastVisible = false);
    }

    private NavigationItem Item(string key, string title, string iconKey, ViewModelBase page) => new()
    {
        Key = key,
        Title = title,
        IconKey = iconKey,
        ViewModel = page,
        Command = NavigateCommand
    };

    private void Navigate(NavigationItem? item)
    {
        if (item is null) return;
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

    /// <summary>Смена раскладки перестраивает только привязки оболочки: состояние разделов не трогаем.</summary>
    private void NotifyLayoutChanged()
    {
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(IsHorizontalNav));
        OnPropertyChanged(nameof(IsVerticalNav));
        OnPropertyChanged(nameof(NavDock));
        OnPropertyChanged(nameof(VerticalNavBorder));
        OnPropertyChanged(nameof(HorizontalNavBorder));
    }

    private static void SetOnUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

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
