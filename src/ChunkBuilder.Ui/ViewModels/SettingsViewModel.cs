using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>Вкладка «Настройки»: Core SettingsService + RecentWorldsService.</summary>
public sealed class SettingsViewModel : ViewModelBase
{
    private readonly AppServices services;
    private bool suppressEvents;
    private bool isBusy;

    private string backupDirectory = string.Empty;
    private int backupLimit = 20;
    private string defaultChunkConflict = "replace";
    private string defaultChestConflict = "skip";
    private string language = "ru";
    private bool dragDropEnabled = true;
    private int scriptWarningThreshold = 8192;
    private string scriptBackupMode = "touched";
    private int scriptDefaultLight = 1;
    private int generationThreads;
    private decimal? sidebarIconSize = (decimal)UiPreferencesService.DefaultSidebarIconSize;
    private decimal? sidebarFontSize = (decimal)UiPreferencesService.DefaultSidebarFontSize;
    private decimal? sectionIconSize = (decimal)UiPreferencesService.DefaultSectionIconSize;
    private decimal? sectionFontSize = (decimal)UiPreferencesService.DefaultSectionFontSize;

    public SettingsViewModel(AppServices services)
    {
        this.services = services;

        // Подтверждение живёт в оболочке: здесь только запрос, не диалог и не бизнес-логика.
        ClearHistoryCommand = new RelayCommand(() => ClearHistoryRequested?.Invoke(), () => !isBusy);
        RemoveRecentCommand = new RelayCommand<RecentWorldRow?>(RemoveRecent, row => row is not null);
        TogglePinCommand = new RelayCommand<RecentWorldRow?>(TogglePin, row => row is not null);
        OpenWorldCommand = new RelayCommand<RecentWorldRow?>(row =>
        {
            if (row is not null) OpenWorldRequested?.Invoke(row.Path);
        }, row => row is not null);
        PickBackupDirectoryCommand = new RelayCommand(() => BackupDirectoryPickRequested?.Invoke());
        ThemeAutoCommand = new RelayCommand(services.Theme.UseAuto);
        ResetUiSizesCommand = new RelayCommand(() =>
        {
            SidebarIconSize = (decimal)UiPreferencesService.DefaultSidebarIconSize;
            SidebarFontSize = (decimal)UiPreferencesService.DefaultSidebarFontSize;
            SectionIconSize = (decimal)UiPreferencesService.DefaultSectionIconSize;
            SectionFontSize = (decimal)UiPreferencesService.DefaultSectionFontSize;
        });

        DefaultCollisions = Enum.GetValues<CollisionPolicy>().ToList();
        DefaultChestCollisions = Enum.GetValues<CollisionPolicy>().ToList();
        LayoutOptions = Enum.GetValues<ShellLayoutMode>().ToList();

        Refresh();
        services.Settings.SettingsChanged += _ => Dispatcher.UIThread.Post(Refresh);
        services.RecentWorlds.RecentWorldsChanged += _ => Dispatcher.UIThread.Post(RefreshRecents);
        services.UiPreferences.Changed += () => Dispatcher.UIThread.Post(() =>
            OnPropertyChanged(nameof(SelectedLayout)));
        services.Theme.ThemeChanged += () => Dispatcher.UIThread.Post(() =>
        {
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(IsAutoTheme));
        });
    }

    public event Action? BackupDirectoryPickRequested;
    public event Action<string?>? BackupRootChanged;
    public event Action<string>? OpenWorldRequested;
    /// <summary>Оболочка спрашивает подтверждение и затем вызывает RequestClearHistory().</summary>
    public event Action? ClearHistoryRequested;

    public ObservableCollection<RecentWorldRow> RecentWorlds { get; } = new();

    public ICommand ClearHistoryCommand { get; }
    public ICommand RemoveRecentCommand { get; }
    public ICommand TogglePinCommand { get; }
    public ICommand OpenWorldCommand { get; }
    public ICommand PickBackupDirectoryCommand { get; }
    public ICommand ThemeAutoCommand { get; }
    public ICommand ResetUiSizesCommand { get; }

    public IReadOnlyList<CollisionPolicy> DefaultCollisions { get; }
    public IReadOnlyList<CollisionPolicy> DefaultChestCollisions { get; }
    public IReadOnlyList<ShellLayoutMode> LayoutOptions { get; }

    public bool IsAndroid => OperatingSystem.IsAndroid();
    public bool IsDesktop => !IsAndroid;

    public bool HasRecentWorlds => RecentWorlds.Count > 0;

    /// <summary>Тумблер «Светлая — Темная»; ручное изменение отключает авто-режим.</summary>
    public bool IsDarkTheme
    {
        get => services.Theme.IsDark;
        set
        {
            if (value == services.Theme.IsDark)
                return;
            services.Theme.SetManual(value);
        }
    }

    /// <summary>Авто-active до первого ручного переключения и после кнопки «Авто».</summary>
    public bool IsAutoTheme => services.Theme.Mode == ThemeMode.Auto;

    public string BackupDirectory
    {
        get => backupDirectory;
        set
        {
            if (!SetProperty(ref backupDirectory, value))
                return;
            BackupRootChanged?.Invoke(value);
        }
    }

    public int BackupLimit
    {
        get => backupLimit;
        set
        {
            if (SetProperty(ref backupLimit, Math.Clamp(value, 1, 100)))
                Apply(s => s.BackupLimitPerWorld = backupLimit);
        }
    }

    public CollisionPolicy DefaultCollision
    {
        get => CollisionPolicyText.Parse(defaultChunkConflict);
        set
        {
            string stored = CollisionPolicyText.Format(value);
            if (SetProperty(ref defaultChunkConflict, stored))
                Apply(s => s.DefaultChunkConflict = stored);
        }
    }

    public CollisionPolicy DefaultChestCollision
    {
        get => CollisionPolicyText.Parse(defaultChestConflict);
        set
        {
            string stored = CollisionPolicyText.Format(value);
            if (SetProperty(ref defaultChestConflict, stored))
                Apply(s => s.DefaultChestConflict = stored);
        }
    }

    /// <summary>
    /// Раскладка навигации. Хранится в ui-preferences.json: Core не знает о раскладке UI.
    /// </summary>
    public ShellLayoutMode SelectedLayout
    {
        get => services.UiPreferences.Layout;
        set
        {
            if (value == services.UiPreferences.Layout)
                return;
            services.UiPreferences.UpdateLayout(value);
            OnPropertyChanged(nameof(SelectedLayout));
        }
    }

    public string Language
    {
        get => language;
        set
        {
            if (SetProperty(ref language, value))
                Apply(s => s.Language = value);
        }
    }

    /// <summary>Локальная UI-настройка: Core не хранит флаг drag&amp;drop.</summary>
    public bool DragDropEnabled
    {
        get => dragDropEnabled;
        set => SetProperty(ref dragDropEnabled, value);
    }

    /// <summary>Границы NumericUpDown задаются здесь, чтобы не дублировать их в XAML.</summary>
    public decimal UiSizeMinimum => (decimal)UiPreferencesService.MinSize;
    public decimal UiSizeMaximum => (decimal)UiPreferencesService.MaxSize;

    // ---------------------------------------------------------------- генерация

    /// <summary>Потоки генерации: «Авто» (0) или фиксированное число 1/2/4/8.</summary>
    public IReadOnlyList<ThreadOption> GenerationThreadOptions { get; } = new[]
    {
        new ThreadOption("Авто", 0),
        new ThreadOption("1", 1),
        new ThreadOption("2", 2),
        new ThreadOption("4", 4),
        new ThreadOption("8", 8)
    };

    public ThreadOption? GenerationThreads
    {
        get => GenerationThreadOptions.FirstOrDefault(option => option.Value == generationThreads)
               ?? GenerationThreadOptions[0];
        set
        {
            if (value is null || generationThreads == value.Value)
                return;
            generationThreads = value.Value;
            OnPropertyChanged();
            Apply(s => s.GenerationThreads = value.Value);
        }
    }

    // ---------------------------------------------------------------- скрипты

    public IReadOnlyList<ScriptBackupOption> ScriptBackupOptions { get; } = new[]
    {
        new ScriptBackupOption("Затронутые файлы", ScriptBackupMode.Touched),
        new ScriptBackupOption("Без бэкапа", ScriptBackupMode.None)
    };

    /// <summary>Порог предупреждения о количестве чанков у скриптовой генерации; 0 отключает.</summary>
    public int ScriptWarningThreshold
    {
        get => scriptWarningThreshold;
        set
        {
            int next = Math.Max(0, value);
            if (SetProperty(ref scriptWarningThreshold, next))
                Apply(s => s.ScriptChunkWarningThreshold = next);
        }
    }

    /// <summary>Политика бэкапа по умолчанию для скриптовых прогонов.</summary>
    public ScriptBackupOption? ScriptBackup
    {
        get => ScriptBackupOptions.FirstOrDefault(option =>
            string.Equals(option.Mode == ScriptBackupMode.None ? "none" : "touched",
                scriptBackupMode, StringComparison.Ordinal));
        set
        {
            if (value is null)
                return;
            string stored = value.Mode == ScriptBackupMode.None ? "none" : "touched";
            if (SetProperty(ref scriptBackupMode, stored))
                Apply(s => s.ScriptBackupMode = stored);
        }
    }

    /// <summary>Свет по умолчанию для блоков, которые ставит скрипт (0..15).</summary>
    public int ScriptDefaultLight
    {
        get => scriptDefaultLight;
        set
        {
            int next = Math.Clamp(value, 0, 15);
            if (SetProperty(ref scriptDefaultLight, next))
                Apply(s => s.ScriptDefaultLight = next);
        }
    }

    public decimal? SidebarIconSize
    {
        get => sidebarIconSize;
        set => SetUiSize(ref sidebarIconSize, value, nameof(SidebarIconSize));
    }

    public decimal? SidebarFontSize
    {
        get => sidebarFontSize;
        set => SetUiSize(ref sidebarFontSize, value, nameof(SidebarFontSize));
    }

    public decimal? SectionIconSize
    {
        get => sectionIconSize;
        set => SetUiSize(ref sectionIconSize, value, nameof(SectionIconSize));
    }

    public decimal? SectionFontSize
    {
        get => sectionFontSize;
        set => SetUiSize(ref sectionFontSize, value, nameof(SectionFontSize));
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            ((RelayCommand)ClearHistoryCommand).NotifyCanExecuteChanged();
        }
    }

    public void Refresh()
    {
        Settings current = services.Settings.GetCurrent();
        suppressEvents = true;
        BackupDirectory = current.BackupRoot ?? string.Empty;
        BackupLimit = current.BackupLimitPerWorld;
        defaultChunkConflict = current.DefaultChunkConflict;
        OnPropertyChanged(nameof(DefaultCollision));
        defaultChestConflict = current.DefaultChestConflict;
        OnPropertyChanged(nameof(DefaultChestCollision));
        Language = current.Language;
        scriptWarningThreshold = current.ScriptChunkWarningThreshold;
        OnPropertyChanged(nameof(ScriptWarningThreshold));
        scriptBackupMode = current.ScriptBackupMode;
        OnPropertyChanged(nameof(ScriptBackup));
        scriptDefaultLight = Math.Clamp(current.ScriptDefaultLight, 0, 15);
        OnPropertyChanged(nameof(ScriptDefaultLight));
        generationThreads = Math.Clamp(current.GenerationThreads, 0, 8);
        OnPropertyChanged(nameof(GenerationThreads));
        sidebarIconSize = (decimal?)services.UiPreferences.SidebarIconSize;
        sidebarFontSize = (decimal?)services.UiPreferences.SidebarFontSize;
        sectionIconSize = (decimal?)services.UiPreferences.SectionIconSize;
        sectionFontSize = (decimal?)services.UiPreferences.SectionFontSize;
        OnPropertyChanged(nameof(SidebarIconSize));
        OnPropertyChanged(nameof(SidebarFontSize));
        OnPropertyChanged(nameof(SectionIconSize));
        OnPropertyChanged(nameof(SectionFontSize));
        OnPropertyChanged(nameof(SelectedLayout));
        suppressEvents = false;
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsAutoTheme));
        RefreshRecents();
    }

    public void RefreshRecents()
    {
        var pinned = RecentWorlds.ToDictionary(
            row => row.Path,
            row => row.IsPinned,
            StringComparer.OrdinalIgnoreCase);

        RecentWorlds.Clear();
        foreach (WorldInfo info in services.RecentWorlds.GetRecentWorlds())
        {
            var row = new RecentWorldRow(info.Name, info.FullPath, info.LastOpenedUtc, info.Exists)
            {
                IsPinned = pinned.TryGetValue(info.FullPath, out bool value) && value
            };
            RecentWorlds.Add(row);
        }
        OnPropertyChanged(nameof(HasRecentWorlds));
    }

    private void Apply(Action<Settings> modifier)
    {
        if (suppressEvents)
            return;
        suppressEvents = true;
        try
        {
            services.Settings.Update(modifier);
        }
        finally
        {
            suppressEvents = false;
        }
    }

    /// <summary>Вызывается оболочкой только после подтверждения.</summary>
    public void RequestClearHistory()
    {
        IsBusy = true;
        try
        {
            services.RecentWorlds.Clear();
            RefreshRecents();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RemoveRecent(RecentWorldRow? row)
    {
        if (row is null)
            return;
        services.RecentWorlds.Remove(row.Path);
        RefreshRecents();
    }

    private void TogglePin(RecentWorldRow? row)
    {
        if (row is not null)
            row.IsPinned = !row.IsPinned;
    }

    private void ApplyUiPreferences()
    {
        if (suppressEvents)
            return;
        services.UiPreferences.Update(
            (double)(sidebarIconSize ?? (decimal)UiPreferencesService.DefaultSidebarIconSize),
            (double)(sidebarFontSize ?? (decimal)UiPreferencesService.DefaultSidebarFontSize),
            (double)(sectionIconSize ?? (decimal)UiPreferencesService.DefaultSectionIconSize),
            (double)(sectionFontSize ?? (decimal)UiPreferencesService.DefaultSectionFontSize));
    }

    /// <summary>
    /// NumericUpDown.Value — decimal?; пустой ввод приходит как null. Возвращаем предыдущее
    /// значение обратно в контрол, чтобы поле не оставалось пустым и не падало приведение.
    /// </summary>
    private void SetUiSize(ref decimal? field, decimal? value, string propertyName)
    {
        decimal fallback = field ?? (decimal)UiPreferencesService.DefaultSidebarFontSize;
        decimal next = NormalizeUiSize(value ?? fallback);
        bool changed = SetProperty(ref field, (decimal?)next, propertyName);
        if (!changed && value is null)
            OnPropertyChanged(propertyName);
        if (changed)
            ApplyUiPreferences();
    }

    private static decimal NormalizeUiSize(decimal value)
        => Math.Clamp(decimal.Round(value),
            (decimal)UiPreferencesService.MinSize,
            (decimal)UiPreferencesService.MaxSize);

}
