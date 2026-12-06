using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;
using ChunkBuilder.Views.Controls;
using System.Reflection;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Headless-приёмка раздела «Генерация»: режимы, параметры из Core, лимит 8192,
/// план и подтверждения. Пиксели и вёрстка не проверяются.
/// </summary>
public class GenerationHeadlessTests
{
    private sealed class Fixture : IDisposable
    {
        private readonly string? oldConfig = Environment.GetEnvironmentVariable("CHUNK_BUILDER_CONFIG");
        private readonly string? oldData = Environment.GetEnvironmentVariable("CHUNK_BUILDER_DATA");

        public Fixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "chunkbuilder-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", Path.Combine(Root, "config"));
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", Path.Combine(Root, "data"));

            Services = new AppServices();
            Dialogs = new FakeDialogService();
            Home = new HomeViewModel(Services, Dialogs, () => CancellationToken.None);
            Vm = new GenerationViewModel(Home, Services, Dialogs) { AutoPreview = false };

            World = Path.Combine(Root, "world");
            Directory.CreateDirectory(World);
            File.WriteAllText(Path.Combine(World, "seed.txt"), "12345");
            Home.WorldPath = World;
        }

        public string Root { get; }
        public AppServices Services { get; }
        public FakeDialogService Dialogs { get; }
        public HomeViewModel Home { get; }
        public GenerationViewModel Vm { get; }
        public string World { get; }

        /// <summary>Координаты в порядке HUD: X, Z, Y.</summary>
        public void SetRange(int fromX, int fromZ, int fromY, int toX, int toZ, int toY)
        {
            Home.FromXText = fromX.ToString(CultureInfo.InvariantCulture);
            Home.FromYText = fromZ.ToString(CultureInfo.InvariantCulture);
            Home.FromZText = fromY.ToString(CultureInfo.InvariantCulture);
            Home.ToXText = toX.ToString(CultureInfo.InvariantCulture);
            Home.ToYText = toZ.ToString(CultureInfo.InvariantCulture);
            Home.ToZText = toY.ToString(CultureInfo.InvariantCulture);
        }

        public void Dispose()
        {
            Vm.CancelPendingPreview();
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
    public void SwitchingModes_ChangesParameterSetAndPresets()
    {
        using var f = new Fixture();

        f.Vm.SelectedMode = GenerationMode.Beautiful;
        Assert.True(f.Vm.ShowPresets);
        Assert.True(f.Vm.ShowAmplitude);
        Assert.True(f.Vm.ShowWaterfalls);
        Assert.False(f.Vm.ShowFlatHeight);
        Assert.Equal(GenerationPresets.All.Length, f.Vm.Presets.Count);

        f.Vm.SelectedMode = GenerationMode.Fields;
        Assert.False(f.Vm.ShowPresets);
        Assert.False(f.Vm.ShowAmplitude);
        Assert.False(f.Vm.ShowWaterfalls);
        Assert.True(f.Vm.ShowFlatHeight);
    }

    [AvaloniaFact]
    public void FieldsMode_BuildsRequestWithZeroAmplitude()
    {
        using var f = new Fixture();
        f.Vm.Amplitude = 42;
        f.Vm.SelectedMode = GenerationMode.Fields;

        GenerationRequest request = f.Vm.BuildRequest();

        Assert.Equal(GenerationMode.Fields, request.Mode);
        Assert.Equal(0, request.Amplitude);
        Assert.Equal(0, request.EffectiveAmplitude);
    }

    [AvaloniaFact]
    public void Preset_FillsParametersFromCoreValues()
    {
        using var f = new Fixture();
        f.Vm.SelectedMode = GenerationMode.Beautiful;
        f.Vm.Seed = 777;

        GenerationPreset preset = GenerationPresets.Find("Острова")!;
        f.Vm.SelectedPreset = preset;
        GenerationRequest request = f.Vm.BuildRequest();

        Assert.Equal(preset.BaseHeight, request.BaseHeight);
        Assert.Equal(preset.Amplitude, request.Amplitude);
        Assert.Equal(preset.Frequency, request.Frequency);
        Assert.Equal(preset.FadeWidth, request.FadeWidth);
        Assert.Equal(preset.WaterLevel, request.WaterLevel);
        Assert.Equal(preset.CoalPercent, request.CoalPercent);
        Assert.Equal(preset.IronPercent, request.IronPercent);
        Assert.Equal(preset.GoldPercent, request.GoldPercent);
        Assert.Equal(preset.RiverDepth, request.RiverDepth);
        Assert.Equal(777, request.Seed);
    }

    [AvaloniaFact]
    public async Task OverLimit_ProcessAll_KeepsOriginalSpanCount()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 640, 608, 608); // 21×20×20 = 8400 чанков
        f.Dialogs.LimitResult = LimitChoice.ProcessAll;

        await f.Vm.BuildPlanAsync();

        GeneratePlan plan = f.Vm.LastPlan!;
        Assert.Equal(8400, plan.Planned);
        Assert.False(plan.Limited);
        Assert.Equal(0, plan.Limit);
        Assert.Equal(8400, plan.Processed);
        Assert.Equal(8400, f.Vm.LastRequest!.Span.Count);
    }

    [AvaloniaFact]
    public async Task OverLimit_Limit_Uses8192AndKeepsSpanForFade()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 640, 608, 608); // 8400 чанков
        f.Dialogs.LimitResult = LimitChoice.Limit;

        await f.Vm.BuildPlanAsync();

        GeneratePlan plan = f.Vm.LastPlan!;
        Assert.Equal(8400, plan.Planned);
        Assert.True(plan.Limited);
        Assert.Equal(8192, plan.Limit);
        Assert.Equal(8192, plan.Processed);
        // Исходный Span остаётся для fade.
        Assert.Equal(8400, f.Vm.LastRequest!.Span.Count);
        Assert.Contains("limited=true", f.Vm.PlanText);
        Assert.Contains("processed=8192", f.Vm.PlanText);
    }

    [AvaloniaFact]
    public async Task Plan_ShowsCreateSkipOverwriteDelete()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);

        await f.Vm.BuildPlanAsync();
        Assert.Single(f.Vm.LastPlan!.Skip);
        Assert.Single(f.Vm.LastPlan.Create);
        Assert.Contains("Создать: 1", f.Vm.PlanText);
        Assert.Contains("Пропустить: 1", f.Vm.PlanText);
        Assert.Contains("Перезаписать: 0", f.Vm.PlanText);
        Assert.Contains("Удалить: 0", f.Vm.PlanText);

        f.Vm.OverwriteExisting = true;
        await f.Vm.BuildPlanAsync();
        Assert.Single(f.Vm.LastPlan!.Overwrite);
        Assert.Single(f.Vm.LastPlan.Create);
        Assert.Contains("Перезаписать: 1", f.Vm.PlanText);

        f.Vm.OverwriteExisting = false;
        f.Vm.RebuildExisting = true;
        await f.Vm.BuildPlanAsync();
        Assert.Single(f.Vm.LastPlan!.Delete);
        Assert.Equal(2, f.Vm.LastPlan.Create.Count());
        Assert.Contains("Удалить: 1", f.Vm.PlanText);
    }

    [AvaloniaFact]
    public async Task Rebuild_CancelConfirmation_DoesNotRun()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 0, 0, 0);
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        f.Vm.RebuildExisting = true;
        f.Dialogs.ConfirmResult = false;

        await f.Vm.RunAsync();

        Assert.True(f.Dialogs.ConfirmCalls > 0);
        Assert.Contains(f.Dialogs.Confirmations, c => c.Title == "Пересоздание");
        Assert.Null(f.Vm.LastReport);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
    }

    [AvaloniaFact]
    public async Task RelightPlan_SkipsMissingChunks()
    {
        using var f = new Fixture();
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);

        await f.Vm.BuildRelightPlanAsync();

        RelightPlan plan = f.Vm.LastRelightPlan!;
        Assert.Single(plan.Overwrite);
        Assert.Single(plan.Skip);
        Assert.Contains("Перезаписать: 1", f.Vm.PlanText);
        Assert.Contains("Пропустить: 1", f.Vm.PlanText);
    }

    [AvaloniaFact]
    public void ShellStartup_WithLastWorldInSettings_DoesNotCrash()
    {
        using var f = new Fixture();
        f.Services.Settings.Update(s => s.LastWorld = f.World);

        // Открытие последнего мира при старте дёргает команды «Создать» и раньше падало
        // с InvalidCastException (RelayCommand приводился к AsyncRelayCommand).
        var shell = new MainWindowViewModel(f.Services, f.Dialogs);

        Assert.Equal(f.World, shell.WorldPath);
        Assert.Equal(f.World, shell.HomePage.WorldPath);
    }

    [AvaloniaFact]
    public void GenerationSection_NavigatesToGenerationPage()
    {
        using var f = new Fixture();
        var shell = new MainWindowViewModel(f.Services, f.Dialogs);

        NavigationItem item = shell.NavigationItems.Single(i => i.Title == "Генерация");
        shell.NavigateCommand.Execute(item);

        Assert.Equal("Генерация", shell.PageTitle);
        Assert.Same(shell.GenerationPage, shell.CurrentPage);
        Assert.IsType<GenerationViewModel>(shell.CurrentPage);
    }

    [AvaloniaFact]
    public void GenerationView_MountsInHeadlessWindow()
    {
        using var f = new Fixture();
        if (Avalonia.Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();

        Window window = new() { Width = 900, Height = 700 };
        GenerationView view = new() { DataContext = f.Vm };
        window.Content = view;
        window.Show();
        Assert.NotNull(window.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void HeightmapPreview_Rasterizes2DAnd3D()
    {
        var surface = new int[16 * 16];
        var top = new ushort[16 * 16];
        for (int x = 0; x < 16; x++)
        {
            for (int z = 0; z < 16; z++)
            {
                int index = x * 16 + z;
                surface[index] = 4 + (x + z) % 12;
                top[index] = index % 3 == 0
                    ? WorldGenerator.Snow
                    : index % 2 == 0 ? WorldGenerator.Sand : WorldGenerator.Grass;
            }
        }

        var map = new Heightmap
        {
            Width = 16,
            Depth = 16,
            MinY = 4,
            MaxY = 15,
            WaterLevel = 8,
            SurfaceY = surface,
            TopBlockId = top
        };

        MethodInfo method2D = typeof(HeightmapPreview)
            .GetMethod("BuildBitmap", BindingFlags.NonPublic | BindingFlags.Static)!;
        MethodInfo method3D = typeof(HeightmapPreview)
            .GetMethod("Build3DBitmap", BindingFlags.NonPublic | BindingFlags.Static)!;
        var bounds = new Rect(0, 0, 320, 240);

        Assert.NotNull(method2D.Invoke(null, new object[] { map, 320, 240 }));
        Assert.NotNull(method3D.Invoke(null, new object[] { bounds, map, Math.PI / 4, Math.PI / 6, 1.0 }));
        // Поворот в другую сторону и приближение.
        Assert.NotNull(method3D.Invoke(null, new object[] { bounds, map, 2.0, -0.5, 2.5 }));
    }
}
