using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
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
    private string defaultLighting = "SUN";
    private string defaultChunkConflict = "replace";
    private string defaultChestConflict = "skip";
    private int bufferChunks = 5;
    private bool killLayerEnabled;
    private string language = "ru";
    private bool dragDropEnabled = true;

    public SettingsViewModel(AppServices services)
    {
        this.services = services;

        ClearHistoryCommand = new RelayCommand(ClearHistory);
        RemoveRecentCommand = new RelayCommand<RecentWorldRow?>(RemoveRecent, row => row is not null);
        TogglePinCommand = new RelayCommand<RecentWorldRow?>(TogglePin, row => row is not null);
        OpenWorldCommand = new RelayCommand<RecentWorldRow?>(row =>
        {
            if (row is not null) OpenWorldRequested?.Invoke(row.Path);
        }, row => row is not null);
        PickBackupDirectoryCommand = new RelayCommand(() => BackupDirectoryPickRequested?.Invoke());

        DefaultLights = Enum.GetValues<AirLightMode>().ToList();
        DefaultCollisions = Enum.GetValues<CollisionPolicy>().ToList();

        Refresh();
        services.Settings.SettingsChanged += _ => Dispatcher.UIThread.Post(Refresh);
        services.RecentWorlds.RecentWorldsChanged += _ => Dispatcher.UIThread.Post(RefreshRecents);
    }

    public event Action? BackupDirectoryPickRequested;
    public event Action<string?>? BackupRootChanged;
    public event Action<string>? OpenWorldRequested;

    public ObservableCollection<RecentWorldRow> RecentWorlds { get; } = new();

    public ICommand ClearHistoryCommand { get; }
    public ICommand RemoveRecentCommand { get; }
    public ICommand TogglePinCommand { get; }
    public ICommand OpenWorldCommand { get; }
    public ICommand PickBackupDirectoryCommand { get; }

    public IReadOnlyList<AirLightMode> DefaultLights { get; }
    public IReadOnlyList<CollisionPolicy> DefaultCollisions { get; }

    public bool IsAndroid => OperatingSystem.IsAndroid();
    public bool IsDesktop => !IsAndroid;

    public bool HasRecentWorlds => RecentWorlds.Count > 0;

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

    public AirLightMode DefaultLight
    {
        get => ToLightMode(defaultLighting);
        set
        {
            string stored = FromLightMode(value);
            if (SetProperty(ref defaultLighting, stored))
                Apply(s => s.DefaultLighting = stored);
        }
    }

    public CollisionPolicy DefaultCollision
    {
        get => defaultChunkConflict == "skip" ? CollisionPolicy.Skip : CollisionPolicy.Overwrite;
        set
        {
            string stored = value == CollisionPolicy.Skip ? "skip" : "replace";
            if (SetProperty(ref defaultChunkConflict, stored))
                Apply(s => s.DefaultChunkConflict = stored);
        }
    }

    public CollisionPolicy DefaultChestCollision
    {
        get => defaultChestConflict == "replace" ? CollisionPolicy.Overwrite : CollisionPolicy.Skip;
        set
        {
            string stored = value == CollisionPolicy.Overwrite ? "replace" : "skip";
            if (SetProperty(ref defaultChestConflict, stored))
                Apply(s => s.DefaultChestConflict = stored);
        }
    }

    public int BufferChunks
    {
        get => bufferChunks;
        set
        {
            if (SetProperty(ref bufferChunks, Math.Clamp(value, 0, 32)))
                Apply(s => s.BufferChunks = bufferChunks);
        }
    }

    public bool KillLayerEnabled
    {
        get => killLayerEnabled;
        set
        {
            if (SetProperty(ref killLayerEnabled, value))
                Apply(s => s.KillLayerEnabled = value);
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

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public void Refresh()
    {
        Settings current = services.Settings.GetCurrent();
        suppressEvents = true;
        BackupDirectory = current.BackupRoot ?? string.Empty;
        BackupLimit = current.BackupLimitPerWorld;
        defaultLighting = current.DefaultLighting;
        OnPropertyChanged(nameof(DefaultLight));
        defaultChunkConflict = current.DefaultChunkConflict;
        OnPropertyChanged(nameof(DefaultCollision));
        defaultChestConflict = current.DefaultChestConflict;
        OnPropertyChanged(nameof(DefaultChestCollision));
        BufferChunks = current.BufferChunks;
        KillLayerEnabled = current.KillLayerEnabled;
        Language = current.Language;
        suppressEvents = false;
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

    private void ClearHistory()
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

    private static AirLightMode ToLightMode(string stored) => stored switch
    {
        "REGULAR" => AirLightMode.Keep,
        "HELL" => AirLightMode.Night,
        _ => AirLightMode.Recalculate
    };

    private static string FromLightMode(AirLightMode mode) => mode switch
    {
        AirLightMode.Keep => "REGULAR",
        AirLightMode.Night => "HELL",
        _ => "SUN"
    };
}
