using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Приёмка P1: «Осветить» живёт в разделе «Миры», а не в «Генерации», и идёт
/// через тот же OperationRunner с мягким лимитом 8192.
/// </summary>
public class RelightHeadlessTests
{
    private sealed class Fixture : IDisposable
    {
        private readonly string? oldConfig = Environment.GetEnvironmentVariable("CHUNK_BUILDER_CONFIG");
        private readonly string? oldData = Environment.GetEnvironmentVariable("CHUNK_BUILDER_DATA");

        public Fixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "chunkbuilder-relight-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", Path.Combine(Root, "config"));
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", Path.Combine(Root, "data"));

            Services = new AppServices();
            Dialogs = new FakeDialogService();
            Home = new HomeViewModel(Services, Dialogs, () => CancellationToken.None);
            Worlds = new WorldPickerViewModel(Home, Services, Dialogs);

            World = Path.Combine(Root, "world");
            Directory.CreateDirectory(World);
            File.WriteAllText(Path.Combine(World, "seed.txt"), "12345");
            Home.WorldPath = World;
        }

        public string Root { get; }
        public AppServices Services { get; }
        public FakeDialogService Dialogs { get; }
        public HomeViewModel Home { get; }
        public WorldPickerViewModel Worlds { get; }
        public string World { get; }

        /// <summary>Координаты в порядке HUD: X, Z, Y.</summary>
        public void SetRange(int fromX, int fromZ, int fromY, int toX, int toZ, int toY)
        {
            Home.FromXText = fromX.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Home.FromYText = fromZ.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Home.FromZText = fromY.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Home.ToXText = toX.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Home.ToYText = toZ.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Home.ToZText = toY.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", oldConfig);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", oldData);
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [AvaloniaFact]
    public void RelightAction_SelectsOperationAndBuildsPlan()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 3);

        f.Worlds.SelectedOperation = OperationKind.Relight;
        f.Worlds.SunLevel = 7;

        Assert.Equal(OperationType.Relight, f.Home.SelectedOperation);
        Assert.True(f.Home.ShowSunLevel);
        Assert.True(f.Worlds.IsRelight);
        Assert.True(f.Worlds.ShowSunLevel);
        Assert.Equal(7, f.Home.SunLevel);
        Assert.Contains("Освещение: sun=7", f.Home.PlanText);
        Assert.Contains("Перезаписать: 1", f.Home.PlanText);
        Assert.Contains("Пропустить: 1", f.Home.PlanText);
    }

    [AvaloniaFact]
    public void RelightAction_HidesOtherOperationCards()
    {
        using var f = new Fixture();
        f.Worlds.SelectedOperation = OperationKind.Relight;

        Assert.False(f.Worlds.IsFillOrCut);
        Assert.False(f.Worlds.HasContainers);
        Assert.False(f.Worlds.ShowExportFile);
        Assert.True(f.Worlds.ShowSunLevel);
    }

    [AvaloniaFact]
    public async Task Relight_Run_WritesSunAndKeepsWaterAtZero()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 0, 0, 0); // 1 чанк
        var blocks = new (ushort Id, byte Data)[32768];
        for (int i = 0; i < blocks.Length; i++)
            blocks[i] = (WorldGenerator.Water, (byte)9);
        blocks[123] = (WorldGenerator.Stone, (byte)4);
        ChunkFiles.EnsureRegion(f.World, 0, 0, 0);
        string path = ChunkFiles.ChunkPath(f.World, 0, 0, 0);
        File.WriteAllBytes(path, ChunkRle.Pack(blocks));

        f.Worlds.SelectedOperation = OperationKind.Relight;
        f.Worlds.SunLevel = 5;
        await f.Home.RunAsync();

        Assert.True(ChunkRle.TryUnpack(File.ReadAllBytes(path), out (ushort Id, byte Data)[] after, out string error), error);
        Assert.Equal(WorldGenerator.Water, after[0].Id);
        Assert.Equal(0, after[0].Data);
        Assert.Equal(WorldGenerator.Stone, after[123].Id);
        Assert.Equal(5, after[123].Data);
        Assert.NotNull(f.Home.LastReport);
        Assert.Equal("Освещение", f.Home.LastReport!.Title);
    }

    [AvaloniaFact]
    public async Task Relight_ConfirmCancel_DoesNotWrite()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 0, 0, 0);
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        string path = ChunkFiles.ChunkPath(f.World, 0, 0, 0);
        byte[] before = File.ReadAllBytes(path);
        f.Worlds.SelectedOperation = OperationKind.Relight;
        f.Dialogs.ConfirmResult = false;

        await f.Home.RunAsync();

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Null(f.Home.LastReport);
        Assert.Contains(f.Dialogs.Confirmations, c => c.Title == "Освещение");
    }

    [AvaloniaFact]
    public async Task Relight_DoesNotRepackForeignFormat()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        ChunkFiles.EnsureRegion(f.World, 1, 0, 0);
        string foreign = ChunkFiles.ChunkPath(f.World, 1, 0, 0);
        byte[] foreignBytes = { 1, 0, 0, 128, 8, 0 };
        File.WriteAllBytes(foreign, foreignBytes);

        f.Worlds.SelectedOperation = OperationKind.Relight;
        await f.Home.RunAsync();

        Assert.Equal(foreignBytes, File.ReadAllBytes(foreign));
        Assert.NotNull(f.Home.LastReport);
        Assert.Contains(f.Home.LastReport!.Warnings,
            w => w.Contains("Файл не изменён", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Relight_OverLimit_Limit_ProcessesFirst8192()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 640, 608, 608); // 8400 чанков
        f.Worlds.SelectedOperation = OperationKind.Relight;
        f.Dialogs.LimitResult = LimitChoice.Limit;

        await f.Home.RunAsync();

        Assert.Equal(1, f.Dialogs.LimitCalls);
        Assert.Contains("limited=true", f.Home.PlanText);
        Assert.Contains("processed=8192", f.Home.PlanText);
    }

    [AvaloniaFact]
    public async Task Relight_OverLimit_ProcessAll_KeepsWholeSpan()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 640, 608, 608); // 8400 чанков
        f.Worlds.SelectedOperation = OperationKind.Relight;
        f.Dialogs.LimitResult = LimitChoice.ProcessAll;

        await f.Home.RunAsync();

        Assert.Equal(1, f.Dialogs.LimitCalls);
        Assert.Contains("limited=false", f.Home.PlanText);
        Assert.Contains("processed=8400", f.Home.PlanText);
    }

    [AvaloniaFact]
    public async Task Relight_OverLimit_CancelLimit_DoesNotRun()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 640, 608, 608);
        f.Worlds.SelectedOperation = OperationKind.Relight;
        f.Dialogs.LimitResult = null;

        await f.Home.RunAsync();

        Assert.Equal(1, f.Dialogs.LimitCalls);
        Assert.Equal(0, f.Dialogs.ConfirmCalls);
        Assert.Null(f.Home.LastReport);
    }

    [AvaloniaFact]
    public void GenerationView_HasNoRelightControls()
    {
        using var f = new Fixture();
        RegisterResources();
        var generation = new GenerationViewModel(f.Home, f.Services, f.Dialogs);
        generation.Preview.AutoPreview = false;

        Window window = new() { Width = 900, Height = 700 };
        window.Content = new GenerationView { DataContext = generation };
        window.Show();

        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(),
            b => b.Content is string text && (text == "Осветить" || text == "План освещения"));
        Assert.Null(typeof(GenerationViewModel).GetProperty("RelightCommand"));
        Assert.Null(typeof(GenerationViewModel).GetProperty("BuildRelightPlanCommand"));
        Assert.Null(typeof(GenerationViewModel).GetProperty("LastRelightPlan"));

        window.Close();
        generation.CancelPendingPreview();
    }

    [AvaloniaFact]
    public void WorldPickerView_MountsWithFifthAction()
    {
        using var f = new Fixture();
        RegisterResources();

        Window window = new() { Width = 900, Height = 700 };
        window.Content = new WorldPickerView { DataContext = f.Worlds };
        window.Show();

        Assert.Contains(window.GetVisualDescendants().OfType<ToggleButton>(),
            t => t.Content is string text && text == "Осветить");
        window.Close();
    }

    private static void RegisterResources()
    {
        if (Avalonia.Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();
    }
}
