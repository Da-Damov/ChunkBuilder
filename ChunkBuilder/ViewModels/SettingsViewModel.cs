using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    public const int MaxRecentWorlds = 10;

    private int backupLimit = 10;
    private bool confirmBeforeOverwrite = true;
    private bool dragDropEnabled = true;
    private string backupDirectory = @"D:\games\backups";
    private AirLightMode defaultLight = AirLightMode.Keep;
    private CollisionPolicy defaultCollision = CollisionPolicy.Ask;

    public SettingsViewModel()
    {
        ClearHistoryCommand = new RelayCommand(ClearHistory);
        RemoveRecentCommand = new RelayCommand<RecentWorld?>(RemoveRecent);
        TogglePinCommand = new RelayCommand<RecentWorld?>(TogglePin);
        PickBackupDirectoryCommand = new RelayCommand(() => BackupDirectoryPickRequested?.Invoke());
        DefaultLights = Enum.GetValues<AirLightMode>().ToList();
        DefaultCollisions = Enum.GetValues<CollisionPolicy>().ToList();

        RecentWorlds.Add(new RecentWorld
        {
            Name = "world_forest", Path = @"D:\games\worlds\world_forest", Version = "1.20.1",
            LastOpened = new DateTimeOffset(2026, 11, 26, 9, 14, 0, TimeSpan.Zero), IsPinned = true
        });
        RecentWorlds.Add(new RecentWorld
        {
            Name = "castle_map", Path = @"D:\games\worlds\castle_map", Version = "1.19.4",
            LastOpened = new DateTimeOffset(2026, 11, 21, 12, 0, 0, TimeSpan.Zero)
        });
        RecentWorlds.Add(new RecentWorld
        {
            Name = "sky_islands", Path = @"E:\mc\sky_islands", Version = "1.20.1",
            LastOpened = new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero)
        });
    }

    public event Action? BackupDirectoryPickRequested;

    public ObservableCollection<RecentWorld> RecentWorlds { get; } = new();

    public ICommand ClearHistoryCommand { get; }
    public ICommand RemoveRecentCommand { get; }
    public ICommand TogglePinCommand { get; }
    public ICommand PickBackupDirectoryCommand { get; }

    public IReadOnlyList<AirLightMode> DefaultLights { get; }
    public IReadOnlyList<CollisionPolicy> DefaultCollisions { get; }

    public int BackupLimit { get => backupLimit; set => SetProperty(ref backupLimit, Math.Clamp(value, 1, 100)); }
    public bool ConfirmBeforeOverwrite { get => confirmBeforeOverwrite; set => SetProperty(ref confirmBeforeOverwrite, value); }
    public bool DragDropEnabled { get => dragDropEnabled; set => SetProperty(ref dragDropEnabled, value); }
    public string BackupDirectory { get => backupDirectory; set => SetProperty(ref backupDirectory, value); }
    public AirLightMode DefaultLight { get => defaultLight; set => SetProperty(ref defaultLight, value); }
    public CollisionPolicy DefaultCollision { get => defaultCollision; set => SetProperty(ref defaultCollision, value); }

    public void AddRecent(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        string name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar,
            System.IO.Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(name)) name = path;

        var existing = RecentWorlds.FirstOrDefault(w =>
            string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.LastOpened = DateTimeOffset.Now;
            RecentWorlds.Remove(existing);
            RecentWorlds.Insert(0, existing);
            return;
        }

        RecentWorlds.Insert(0, new RecentWorld { Name = name, Path = path });
        while (RecentWorlds.Count > MaxRecentWorlds)
            RecentWorlds.RemoveAt(RecentWorlds.Count - 1);
    }

    private void ClearHistory() => RecentWorlds.Clear();

    private void RemoveRecent(RecentWorld? world)
    {
        if (world is not null) RecentWorlds.Remove(world);
    }

    private void TogglePin(RecentWorld? world)
    {
        if (world is not null) world.IsPinned = !world.IsPinned;
    }
}
