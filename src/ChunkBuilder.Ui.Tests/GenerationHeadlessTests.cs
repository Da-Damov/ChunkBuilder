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
/// Headless-приёмка раздела «Генерация»: terrain-форма, превью с областью, лимит 8192,
/// план и подтверждения. Пиксели и вёрстка не проверяются.
/// </summary>
public class GenerationHeadlessTests
{
    [AvaloniaFact]
    public void SwitchingTerrainModes_ChangesParameterSetAndPresets()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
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
    public void FieldsMode_BuildsRequestWithZeroAmplitude()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.Generation.Editor.TerrainAmplitude = 42;
        f.Generation.Editor.TerrainMode = GenerationMode.Fields;

        GenerationRequest request = f.Generation.BuildTerrainRequest(rebuild: false);

        Assert.Equal(GenerationMode.Fields, request.Mode);
        Assert.Equal(0, request.EffectiveAmplitude);
    }

    [AvaloniaFact]
    public void TerrainPreset_FillsParametersFromCoreValues()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф", GenerationMode.Beautiful);
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.Generation.Editor.Seed = 777;

        TerrainPreset preset = TerrainPresets.Find("Острова")!;
        f.Generation.Editor.SelectedTerrainPreset = preset;
        GenerationRequest request = f.Generation.BuildTerrainRequest(rebuild: false);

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
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.SetRange(0, 0, 0, 640, 608, 608); // 21×20×20 = 8400 чанков
        f.Dialogs.LimitResult = LimitChoice.ProcessAll;

        await f.Generation.BuildPlanAsync();

        GeneratePlan plan = f.Generation.LastTerrainPlan!;
        Assert.Equal(8400, plan.Planned);
        Assert.False(plan.Limited);
        Assert.Equal(0, plan.Limit);
        Assert.Equal(8400, plan.Processed);
        Assert.Equal(8400, f.Generation.LastTerrainRequest!.Span.Count);
    }

    [AvaloniaFact]
    public async Task OverLimit_Limit_Uses8192AndKeepsSpanForFade()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.SetRange(0, 0, 0, 640, 608, 608); // 8400 чанков
        f.Dialogs.LimitResult = LimitChoice.Limit;

        await f.Generation.BuildPlanAsync();

        GeneratePlan plan = f.Generation.LastTerrainPlan!;
        Assert.Equal(8400, plan.Planned);
        Assert.True(plan.Limited);
        Assert.Equal(8192, plan.Limit);
        Assert.Equal(8192, plan.Processed);
        // Исходный Span остаётся для fade.
        Assert.Equal(8400, f.Generation.LastTerrainRequest!.Span.Count);
        Assert.Contains("limited=true", f.Generation.PlanText);
        Assert.Contains("processed=8192", f.Generation.PlanText);
    }

    [AvaloniaFact]
    public async Task Plan_ShowsCreateSkipOverwriteDelete()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);

        await f.Generation.BuildPlanAsync();
        Assert.Single(f.Generation.LastTerrainPlan!.Skip);
        Assert.Single(f.Generation.LastTerrainPlan.Create);
        Assert.Contains("Создать: 1", f.Generation.PlanText);
        Assert.Contains("Пропустить: 1", f.Generation.PlanText);
        Assert.Contains("Перезаписать: 0", f.Generation.PlanText);
        Assert.Contains("Удалить: 0", f.Generation.PlanText);

        f.Generation.Editor.OverwriteExisting = true;
        await f.Generation.BuildPlanAsync();
        Assert.Single(f.Generation.LastTerrainPlan!.Overwrite);
        Assert.Single(f.Generation.LastTerrainPlan.Create);
        Assert.Contains("Перезаписать: 1", f.Generation.PlanText);

        f.Generation.Editor.OverwriteExisting = false;
        f.Generation.RebuildExisting = true;
        await f.Generation.BuildPlanAsync();
        Assert.Single(f.Generation.LastTerrainPlan!.Delete);
        Assert.Equal(2, f.Generation.LastTerrainPlan.Create.Count());
        Assert.Contains("Удалить: 1", f.Generation.PlanText);
    }

    [AvaloniaFact]
    public async Task Rebuild_CancelConfirmation_DoesNotRun()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.SetRange(0, 0, 0, 0, 0, 0);
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        f.Generation.RebuildExisting = true;
        f.Dialogs.ConfirmResult = false;

        await f.Generation.RunAsync();

        Assert.True(f.Dialogs.ConfirmCalls > 0);
        Assert.Contains(f.Dialogs.Confirmations, c => c.Title == "Пересоздание");
        Assert.Null(f.Generation.LastReport);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
    }

    [AvaloniaFact]
    public async Task TerrainPreview_AreaSize_ChangesMapDimensions()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
        f.SetRange(0, 0, 0, 96, 0, 0); // 4×1 чанков

        f.Generation.Preview.PreviewChunkSize = 1;
        await f.Generation.Preview.RunNowAsync();
        Heightmap small = f.Generation.Preview.PreviewMap!;

        f.Generation.Preview.PreviewChunkSize = 4;
        await f.Generation.Preview.RunNowAsync();
        Heightmap large = f.Generation.Preview.PreviewMap!;

        Assert.Equal(32, small.Width);
        Assert.Equal(128, large.Width);
        Assert.True(large.Width > small.Width);
        Assert.Contains("Область:", f.Generation.Preview.AreaText);
    }

    [AvaloniaFact]
    public void AreaSpan_CentersAndClipsToRange()
    {
        var span = new ChunkSpan(0, 0, 0, 10, 0, 10);

        ChunkSpan area = ScriptPreviewViewModel.AreaSpan(span, 4);
        Assert.Equal(3, area.Cx0);
        Assert.Equal(6, area.Cx1);
        Assert.Equal(3, area.Cz0);
        Assert.Equal(6, area.Cz1);
        Assert.Equal(span.Cy0, area.Cy0);
        Assert.Equal(span.Cy1, area.Cy1);

        ChunkSpan clipped = ScriptPreviewViewModel.AreaSpan(new ChunkSpan(0, 0, 0, 1, 0, 1), 4);
        Assert.Equal(0, clipped.Cx0);
        Assert.Equal(1, clipped.Cx1);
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
            f.Select(f.Services.PresetPaths.UserRoot + "/terrain");
            Mount(f.Generation);

            // Scripts: слои, узлы, параметры, редактор скрипта.
            f.WriteScriptPreset("surface", "Поверхность");
            f.Select(f.Services.PresetPaths.UserRoot + "/surface");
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
