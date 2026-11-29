using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

public sealed class SignEditorViewModel : ViewModelBase
{
    private readonly IContainerService containers;
    private string worldPath = string.Empty;
    private int filterX, filterY, filterZ;
    private bool filterEnabled;
    private string status = string.Empty;
    private RoundTripStatus roundTrip = RoundTripStatus.NotChecked;
    private SignEntry? selectedSign;

    public SignEditorViewModel(IContainerService containers)
    {
        this.containers = containers;
        LoadCommand = new AsyncRelayCommand(LoadAsync, () => worldPath.Length > 0);
        AddCommand = new RelayCommand(Add);
        DeleteCommand = new RelayCommand<SignEntry?>(Delete);
        CheckRoundTripCommand = new RelayCommand(() =>
        {
            RoundTrip = RoundTripStatus.NotChecked;
            Status = "Round-trip пока не проверяется: Core не реализован.";
        });
    }

    public ObservableCollection<SignEntry> Signs { get; } = new();

    public ICommand LoadCommand { get; }
    public ICommand AddCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand CheckRoundTripCommand { get; }

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, value.Trim().Trim('"')))
                ((AsyncRelayCommand)LoadCommand).NotifyCanExecuteChanged();
        }
    }

    public bool FilterEnabled { get => filterEnabled; set => SetProperty(ref filterEnabled, value); }
    public int FilterX { get => filterX; set => SetProperty(ref filterX, value); }
    public int FilterY { get => filterY; set => SetProperty(ref filterY, value); }
    public int FilterZ { get => filterZ; set => SetProperty(ref filterZ, value); }

    public SignEntry? SelectedSign { get => selectedSign; set => SetProperty(ref selectedSign, value); }
    public RoundTripStatus RoundTrip
    {
        get => roundTrip;
        private set
        {
            if (SetProperty(ref roundTrip, value))
                OnPropertyChanged(nameof(RoundTripText));
        }
    }
    public string Status { get => status; private set => SetProperty(ref status, value); }

    public string RoundTripText => RoundTrip switch
    {
        RoundTripStatus.Ok => "Round-trip: OK",
        RoundTripStatus.Failed => "Round-trip: расхождение",
        RoundTripStatus.InProgress => "Round-trip: проверка…",
        _ => "Round-trip: не проверялось"
    };

    private async Task LoadAsync()
    {
        var entries = await containers.ListSignsAsync(worldPath, null, CancellationToken.None);
        Signs.Clear();
        foreach (var line in entries)
        {
            var sign = new SignEntry();
            sign.Lines[0] = line;
            Signs.Add(sign);
        }
        Status = $"Загружено записей: {Signs.Count}.";
    }

    private void Add() => Signs.Add(new SignEntry());

    private void Delete(SignEntry? entry)
    {
        if (entry is not null) Signs.Remove(entry);
    }
}

public sealed class SignEntry : ObservableObject
{
    private int x, y = 64, z;

    public SignEntry()
    {
        Lines = new ObservableCollection<string> { string.Empty, string.Empty, string.Empty, string.Empty };
        Lines.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Text));
    }

    // Мировые координаты XYZ (не HUD).
    public int X { get => x; set { SetProperty(ref x, value); OnPropertyChanged(nameof(Coordinates)); } }
    public int Y { get => y; set { SetProperty(ref y, value); OnPropertyChanged(nameof(Coordinates)); } }
    public int Z { get => z; set { SetProperty(ref z, value); OnPropertyChanged(nameof(Coordinates)); } }

    public ObservableCollection<string> Lines { get; }
    public string Text => string.Join(" / ", Lines.Where(l => !string.IsNullOrWhiteSpace(l)));
    public string Coordinates => $"({x}, {y}, {z})";
}
