using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels.Dialogs;

public enum BackupScopeChoice
{
    CurrentRange,
    CustomRange,
    WholeWorld
}

/// <summary>Текущее состояние выбора объёма бэкапа в диалоге: мир, диапазон (HUD X, Z, Y), «до».</summary>
public sealed record BackupScopeSelection(
    string? WorldPath = null,
    HudPoint? From = null,
    HudPoint? To = null)
{
    public bool ToIsEmpty => To is null;
}

/// <summary>Выбор объёма ручного бэкапа перед созданием снимка: текущий/свой диапазон или весь мир.</summary>
public sealed class BackupScopeDialogViewModel : ViewModelBase
{
    private BackupScopeChoice selectedScope = BackupScopeChoice.CurrentRange;
    private string? selectedWorldPath;
    private int fromX, fromZ, fromY;
    private int toX, toZ, toY;
    private bool toIsEmpty;

    public BackupScopeDialogViewModel(string worldName, string rangeText, int rangeChunks,
        BackupScopeSelection? selection = null, IReadOnlyList<RecentWorldRow>? recents = null,
        string? currentWorldPath = null)
    {
        WorldName = worldName;
        RangeText = rangeText;
        RangeChunksText = rangeChunks.ToString(CultureInfo.InvariantCulture) + " чанков";

        HudPoint baseFrom = selection?.From ?? new HudPoint(0, 0, 0);
        HudPoint baseTo = selection?.To ?? baseFrom;
        fromX = baseFrom.WorldX;
        fromZ = baseFrom.WorldZ;
        fromY = baseFrom.WorldY;
        toX = baseTo.WorldX;
        toZ = baseTo.WorldZ;
        toY = baseTo.WorldY;
        toIsEmpty = selection?.To is null;

        SelectedWorldPath = selection?.WorldPath ?? currentWorldPath ?? string.Empty;

        RecentWorlds = new ObservableCollection<RecentWorldRow>();
        foreach (RecentWorldRow world in recents ?? Array.Empty<RecentWorldRow>())
            RecentWorlds.Add(world);
        if (!RecentWorlds.Any(w => string.Equals(w.Path, SelectedWorldPath, StringComparison.OrdinalIgnoreCase)))
        {
            string? current = currentWorldPath;
            if (string.IsNullOrWhiteSpace(current))
                current = selection?.WorldPath;
            if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
                RecentWorlds.Add(new RecentWorldRow(WorldPaths.WorldName(current), current,
                    DateTime.UtcNow, true));
        }

        ConfirmCommand = new RelayCommand(() => RequestClose?.Invoke(true));
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public event Action<bool>? RequestClose;

    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }

    public string WorldName { get; }
    public string RangeText { get; }
    public string RangeChunksText { get; }

    public ObservableCollection<RecentWorldRow> RecentWorlds { get; }

    public BackupScopeChoice SelectedScope
    {
        get => selectedScope;
        set
        {
            if (SetProperty(ref selectedScope, value))
            {
                OnPropertyChanged(nameof(IsCurrentRange));
                OnPropertyChanged(nameof(IsCustomRange));
                OnPropertyChanged(nameof(IsWholeWorld));
            }
        }
    }

    public RecentWorldRow? SelectedWorld
    {
        get => RecentWorlds.FirstOrDefault(w =>
            string.Equals(w.Path, SelectedWorldPath, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (SetProperty(ref selectedWorldPath, value?.Path))
                OnPropertyChanged(nameof(SelectedWorld));
        }
    }

    public string SelectedWorldPath
    {
        get => selectedWorldPath ?? string.Empty;
        set
        {
            if (SetProperty(ref selectedWorldPath, value))
                OnPropertyChanged(nameof(SelectedWorld));
        }
    }

    public bool HasSelectedWorld => !string.IsNullOrWhiteSpace(SelectedWorldPath);

    public bool IsCurrentRange => selectedScope == BackupScopeChoice.CurrentRange;
    public bool IsCustomRange => selectedScope == BackupScopeChoice.CustomRange;
    public bool IsWholeWorld => selectedScope == BackupScopeChoice.WholeWorld;

    public int FromX
    {
        get => fromX;
        set
        {
            if (SetProperty(ref fromX, value))
                OnPropertyChanged(nameof(FromXText));
        }
    }

    public int FromZ
    {
        get => fromZ;
        set
        {
            if (SetProperty(ref fromZ, value))
                OnPropertyChanged(nameof(FromZText));
        }
    }

    public int FromY
    {
        get => fromY;
        set
        {
            if (SetProperty(ref fromY, value))
                OnPropertyChanged(nameof(FromYText));
        }
    }

    public int ToX
    {
        get => toX;
        set
        {
            if (SetProperty(ref toX, value))
                OnPropertyChanged(nameof(ToXText));
        }
    }

    public int ToZ
    {
        get => toZ;
        set
        {
            if (SetProperty(ref toZ, value))
                OnPropertyChanged(nameof(ToZText));
        }
    }

    public int ToY
    {
        get => toY;
        set
        {
            if (SetProperty(ref toY, value))
                OnPropertyChanged(nameof(ToYText));
        }
    }

    public bool ToIsEmpty
    {
        get => toIsEmpty;
        set
        {
            if (SetProperty(ref toIsEmpty, value))
            {
                OnPropertyChanged(nameof(ToXText));
                OnPropertyChanged(nameof(ToZText));
                OnPropertyChanged(nameof(ToYText));
            }
        }
    }

    public string FromXText
    {
        get => fromX.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && SetProperty(ref fromX, parsed))
                OnPropertyChanged(nameof(FromXText));
        }
    }

    public string FromZText
    {
        get => fromZ.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && SetProperty(ref fromZ, parsed))
                OnPropertyChanged(nameof(FromZText));
        }
    }

    public string FromYText
    {
        get => fromY.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && SetProperty(ref fromY, parsed))
                OnPropertyChanged(nameof(FromYText));
        }
    }

    public string ToXText
    {
        get => ToIsEmpty ? string.Empty : toX.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (SetProperty(ref toIsEmpty, true))
                {
                    OnPropertyChanged(nameof(ToXText));
                    OnPropertyChanged(nameof(ToZText));
                    OnPropertyChanged(nameof(ToYText));
                }
                return;
            }
            if (ToIsEmpty)
                return;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && SetProperty(ref toX, parsed))
                OnPropertyChanged(nameof(ToXText));
        }
    }

    public string ToZText
    {
        get => ToIsEmpty ? string.Empty : toZ.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (SetProperty(ref toIsEmpty, true))
                {
                    OnPropertyChanged(nameof(ToXText));
                    OnPropertyChanged(nameof(ToZText));
                    OnPropertyChanged(nameof(ToYText));
                }
                return;
            }
            if (ToIsEmpty)
                return;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && SetProperty(ref toZ, parsed))
                OnPropertyChanged(nameof(ToZText));
        }
    }

    public string ToYText
    {
        get => ToIsEmpty ? string.Empty : toY.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (SetProperty(ref toIsEmpty, true))
                {
                    OnPropertyChanged(nameof(ToXText));
                    OnPropertyChanged(nameof(ToZText));
                    OnPropertyChanged(nameof(ToYText));
                }
                return;
            }
            if (ToIsEmpty)
                return;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && SetProperty(ref toY, parsed))
                OnPropertyChanged(nameof(ToYText));
        }
    }
}
