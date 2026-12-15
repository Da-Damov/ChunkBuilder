using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;
using ChunkBuilder.Views.Controls;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Headless-проверки terrain-части «Генерации»: режимы и параметры встроенного генератора,
/// мягкий лимит 8192, план/запуск, конфликт имени, область превью, потоки, shell и вёрстка
/// без ошибок биндинга. Пиксели не проверяются.
/// </summary>
public class GenerationTerrainHeadlessTests
{
    [AvaloniaFact]
    public void SwitchingTerrainModes_ChangesParameterSetAndPresets()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        PresetEditorViewModel editor = f.Generation.Editor;

        editor.TerrainMode = GenerationMode.Beautiful;
        Assert.True(editor.ShowTerrainSourcePresets);
        Assert.True(editor.ShowTerrainAmplitude);
        Assert.True(editor.ShowTerrainWaterfalls);
        Assert.False(editor.ShowTerrainFlatHeight);
        Assert.Equal(TerrainPresets.All.Length, editor.TerrainPresetsList.Count);

        editor.TerrainMode = GenerationMode.Fields;
        Assert.False(editor.ShowTerrainSourcePresets);
        Assert.False(editor.ShowTerrainAmplitude);
        Assert.False(editor.ShowTerrainWaterfalls);
        Assert.True(editor.ShowTerrainFlatHeight);
    }

    [AvaloniaFact]
    public async Task FieldsMode_PlanUsesZeroAmplitude()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф", GenerationMode.Fields,
            edit: manifest => manifest.Terrain!.Amplitude = 42);
        f.Select(Path.Combine(f.UserPresets, "terrain"));

        await f.Generation.BuildPlanAsync();

        GenerationRequest request = f.Generation.LastPresetPlan!.TerrainRequest!;
        Assert.Equal(GenerationMode.Fields, request.Mode);
        Assert.Equal(0, request.EffectiveAmplitude);
    }

    [AvaloniaFact]
    public void TerrainPreset_FillsParametersFromCoreValues()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф", GenerationMode.Beautiful);
        f.Select(Path.Combine(f.UserPresets, "terrain"));

        TerrainPreset preset = TerrainPresets.Find("Острова")!;
        f.Generation.Editor.SelectedTerrainPreset = preset;

        Assert.Equal(preset.Name, f.Generation.Editor.SelectedTerrainPreset?.Name);
        Assert.Equal(preset.BaseHeight, f.Generation.Editor.TerrainBaseHeight);
        Assert.Equal(preset.Amplitude, f.Generation.Editor.TerrainAmplitude);
        Assert.Equal(preset.FadeWidth, f.Generation.Editor.TerrainFadeWidth);
        Assert.Equal(preset.WaterLevel, f.Generation.Editor.TerrainWaterLevel);
        Assert.Equal(preset.CoalPercent, f.Generation.Editor.TerrainCoalPercent);
        Assert.Equal(preset.IronPercent, f.Generation.Editor.TerrainIronPercent);
        Assert.Equal(preset.GoldPercent, f.Generation.Editor.TerrainGoldPercent);
        Assert.Equal(preset.RiverDepth, f.Generation.Editor.TerrainRiverDepth);
    }

    [AvaloniaFact]
    public async Task OverLimit_ProcessAll_KeepsOriginalSpanCount()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 640, 608, 608); // 21×20×20 = 8400 чанков
        f.Dialogs.LimitResult = LimitChoice.ProcessAll;

        await f.Generation.BuildPlanAsync();

        PresetPlan plan = f.Generation.LastPresetPlan!;
        Assert.Equal(8400, plan.TotalChunks);
        Assert.False(plan.Limited);
        Assert.Equal(0, plan.Limit);
        Assert.Equal(8400, plan.CreateChunks);
        Assert.Equal(8400, plan.TerrainRequest!.Span.Count);
    }

    [AvaloniaFact]
    public async Task OverLimit_Limit_Uses8192AndKeepsSpanForFade()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 640, 608, 608); // 8400 чанков
        f.Dialogs.LimitResult = LimitChoice.Limit;

        await f.Generation.BuildPlanAsync();

        PresetPlan plan = f.Generation.LastPresetPlan!;
        Assert.Equal(8400, plan.TotalChunks);
        Assert.True(plan.Limited);
        Assert.Equal(8192, plan.Limit);
        Assert.Equal(8192, plan.CreateChunks);
        // Исходный Span остаётся для fade.
        Assert.Equal(8400, plan.TerrainRequest!.Span.Count);
        Assert.Contains("limited=true", f.Generation.PlanText);
        Assert.Contains("processed=8192", f.Generation.PlanText);
    }

    [AvaloniaFact]
    public async Task Plan_ShowsCreateSkipOverwrite()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);

        // Presets overwrite existing chunks by default (preset-format.md §5).
        await f.Generation.BuildPlanAsync();
        PresetPlan plan = f.Generation.LastPresetPlan!;
        Assert.Equal(0, plan.SkipChunks);
        Assert.Equal(1, plan.OverwriteChunks);
        Assert.Equal(1, plan.CreateChunks);
        Assert.Contains("Создать: 1", f.Generation.PlanText);
        Assert.Contains("Пропустить: 0", f.Generation.PlanText);
        Assert.Contains("Перезаписать: 1", f.Generation.PlanText);

        f.Generation.Editor.OverwriteExisting = false;
        await f.Generation.BuildPlanAsync();
        plan = f.Generation.LastPresetPlan!;
        Assert.Equal(1, plan.SkipChunks);
        Assert.Equal(0, plan.OverwriteChunks);
        Assert.Equal(1, plan.CreateChunks);
        Assert.Contains("Пропустить: 1", f.Generation.PlanText);
    }

    [AvaloniaFact]
    public async Task Run_WithoutConfirm_DoesRun()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 0, 0, 0);
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        f.Generation.Editor.OverwriteExisting = true;

        await f.Generation.RunAsync();

        Assert.Equal(0, f.Dialogs.ConfirmCalls);
        Assert.NotNull(f.Dialogs.LastReport);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
    }

    [AvaloniaFact]
    public async Task Run_NameConflictCancel_DoesNotRun()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.WriteTerrainPreset("terrain-copy", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 0, 0, 0);

        f.Dialogs.RenamePresetResult = null;
        await f.Generation.RunAsync();

        Assert.Equal(1, f.Dialogs.RenamePresetCalls);
        Assert.Null(f.Generation.LastReport);
    }

    [AvaloniaFact]
    public async Task Run_NameConflictRename_UpdatesNameAndRuns()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.WriteTerrainPreset("terrain-copy", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 0, 0, 0);
        f.Dialogs.RenamePresetResult = "Рельеф 2";

        await f.Generation.RunAsync();

        Assert.Equal(1, f.Dialogs.RenamePresetCalls);
        Assert.Equal("Рельеф 2", f.Generation.Editor.Name);
        Assert.NotNull(f.Dialogs.LastReport);
    }

    [AvaloniaFact]
    public async Task TerrainPreview_AreaSize_ChangesMapDimensions()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 96, 0, 0); // 4×1 чанков

        f.Generation.Preview.PreviewChunkSize = 2;
        await f.Generation.Preview.RunNowAsync();
        Heightmap small = f.Generation.Preview.PreviewMap!;

        f.Generation.Preview.PreviewChunkSize = 4;
        await f.Generation.Preview.RunNowAsync();
        Heightmap large = f.Generation.Preview.PreviewMap!;

        Assert.Equal(64, small.Width);
        Assert.Equal(128, large.Width);
        Assert.True(large.Width > small.Width);
        Assert.Contains("Область:", f.Generation.Preview.AreaText);
    }

    [AvaloniaFact]
    public void AreaSpan_CentersAndExpandsAroundRange()
    {
        var span = new ChunkSpan(0, 0, 0, 10, 0, 10);

        ChunkSpan area = ScriptPreviewViewModel.AreaSpan(span, 4);
        Assert.Equal(3, area.Cx0);
        Assert.Equal(6, area.Cx1);
        Assert.Equal(3, area.Cz0);
        Assert.Equal(6, area.Cz1);
        Assert.Equal(span.Cy0, area.Cy0);
        Assert.Equal(span.Cy1, area.Cy1);

        // Диапазон меньше области: область расширяется вокруг него, а не схлопывается.
        ChunkSpan expanded = ScriptPreviewViewModel.AreaSpan(new ChunkSpan(0, 0, 0, 1, 0, 1), 4);
        Assert.Equal(-1, expanded.Cx0);
        Assert.Equal(2, expanded.Cx1);
        Assert.Equal(-1, expanded.Cz0);
        Assert.Equal(2, expanded.Cz1);
    }

    [AvaloniaFact]
    public void Settings_GenerationThreads_RoundTrip()
    {
        using var f = new PresetGenerationFixture();
        var settings = new SettingsViewModel(f.Services);

        settings.GenerationThreads = settings.GenerationThreadOptions.Single(option => option.Value == 4);
        Assert.Equal(4, f.Services.Settings.GetCurrent().GenerationThreads);
        Assert.Equal(4, f.Generation.Threads);
        Assert.Contains("Все", f.Generation.ThreadOptions.Select(option => option.Label));
        Assert.Contains("4", f.Generation.ThreadOptions.Select(option => option.Label));

        settings.GenerationThreads = settings.GenerationThreadOptions.Single(option => option.Value == 0);
        Assert.Equal(0, f.Services.Settings.GetCurrent().GenerationThreads);
        Assert.Equal(0, f.Generation.Threads);
    }

    [AvaloniaFact]
    public void ShellStartup_WithLastWorldInSettings_DoesNotCrash()
    {
        using var f = new PresetGenerationFixture();
        f.Services.Settings.Update(s => s.LastWorld = f.World);

        var shell = new MainWindowViewModel(f.Services, f.Dialogs);

        Assert.Equal(f.World, shell.WorldPath);
        Assert.Equal(f.World, shell.HomePage.WorldPath);
    }

    [AvaloniaFact]
    public void GenerationSection_NavigatesToGenerationPage()
    {
        using var f = new PresetGenerationFixture();
        var shell = new MainWindowViewModel(f.Services, f.Dialogs);

        NavigationItem item = shell.NavigationItems.Single(i => i.Title == "Генерация");
        shell.NavigateCommand.Execute(item);

        Assert.Equal("Генерация", shell.PageTitle);
        Assert.Same(shell.GenerationPage, shell.CurrentPage);
        Assert.IsType<GenerationViewModel>(shell.CurrentPage);
    }

    sealed class CollectingSink : Avalonia.Logging.ILogSink
    {
        public List<(Avalonia.Logging.LogEventLevel Level, string Area, string Message)> Messages { get; } = new();

        public bool IsEnabled(Avalonia.Logging.LogEventLevel level, string area) => true;

        public void Log(Avalonia.Logging.LogEventLevel level, string area, object? source, string messageTemplate)
            => Messages.Add((level, area, messageTemplate + " [" + source + "]"));

        public void Log(Avalonia.Logging.LogEventLevel level, string area, object? source,
            string messageTemplate, params object?[] propertyValues)
            => Messages.Add((level, area, messageTemplate + " [" + source + "] "
                + string.Join(", ", propertyValues.Select(value => value?.ToString() ?? "null"))));
    }

    [AvaloniaFact]
    public async Task GenerationView_MountsInHeadlessWindow()
    {
        using var f = new PresetGenerationFixture();
        if (Avalonia.Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();

        var sink = new CollectingSink();
        Avalonia.Logging.ILogSink? previous = Avalonia.Logging.Logger.Sink;
        Avalonia.Logging.Logger.Sink = sink;
        try
        {
            // Terrain-форма.
            f.WriteTerrainPreset("terrain", "Рельеф");
            f.Select(Path.Combine(f.UserPresets, "terrain"));
            f.Generation.GenerateNewWorld = true;
            Mount(f.Generation);

            // Scripts: слои, узлы, параметры, редактор скрипта.
            f.WriteScriptPreset("surface", "Поверхность");
            f.Select(Path.Combine(f.UserPresets, "surface"));
            f.Generation.Editor.SelectedNode = f.Generation.Editor.Layers[0].Nodes[0];
            f.Generation.Editor.SelectedFile = f.Generation.Editor.Files[0];
            Mount(f.Generation);
        }
        finally
        {
            Avalonia.Logging.Logger.Sink = previous;
        }

        List<string> bindingErrors = sink.Messages
            .Where(message => message.Area == "Binding" && message.Level >= Avalonia.Logging.LogEventLevel.Warning)
            .Select(message => message.Message)
            // Промежуточный null (SelectedNode ещё не выбран) — штатное состояние, не ошибка разметки.
            .Where(message => !message.Contains("Value is null.", StringComparison.Ordinal))
            .ToList();
        Assert.True(bindingErrors.Count == 0, string.Join("\n", bindingErrors));
        await Task.CompletedTask;
    }

    static void Mount(GenerationViewModel generation)
    {
        Window window = new() { Width = 900, Height = 700 };
        var view = new GenerationView { DataContext = generation };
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

        // Палитра произвольных блоков детерминирована по id.
        Assert.Equal(HeightmapPreview.BlockColor(57), HeightmapPreview.BlockColor(57));
        Assert.NotEqual(HeightmapPreview.BlockColor(57), HeightmapPreview.BlockColor(58));
    }
}
