using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Themes.Fluent2;
using Avalonia.VisualTree;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views;
using ChunkBuilder.Views.Dialogs;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Headless-приёмка раздела «Генерация» (этап gen06): порядок секций, состояние диапазона,
/// выбор пресета/черновика, автосейв, превью 32×32 и шаг, запуск и отчёт, terrain-узел,
/// отключённые узлы/постройки, несколько черновиков и предпросмотр .bsbuild.
/// Вёрстка и пиксели не проверяются; мир — синтетический <see cref="PresetGenerationFixture"/>.
/// </summary>
public class GenerationAcceptanceHeadlessTests
{
    static void EnsureTheme()
    {
        if (Application.Current is { } app && !app.Styles.OfType<Fluent2Theme>().Any())
            app.Styles.Add(new Fluent2Theme());
        if (Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();
    }

    [AvaloniaFact]
    public void SectionOrder_IsWorldRangePresetPreviewDiagnosticsPlanRun()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность");
        f.Select(Path.Combine(f.UserPresets, "surface"));
        EnsureTheme();

        var window = new Window { Width = 900, Height = 900 };
        window.Content = new GenerationView { DataContext = f.Generation };
        window.Show();

        List<string?> texts = window.GetVisualDescendants().OfType<TextBlock>()
            .Select(block => block.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();

        string[] order =
        {
            "Мир", "От · X", "Настройка пресета", "Превью", "Диагностика", "План", "Запуск"
        };
        int previous = -1;
        foreach (string label in order)
        {
            int index = texts.FindIndex(text => string.Equals(text, label, StringComparison.Ordinal));
            Assert.True(index >= 0, "Секция не найдена: " + label);
            Assert.True(index > previous, "Нарушен порядок секций: " + label);
            previous = index;
        }

        window.Close();
    }

    [AvaloniaFact]
    public void ScriptNode_PlacementBindings_DoNotMutateModel()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);

        PresetNodeItem node = f.Generation.Editor.Layers[0].Nodes[0];
        Assert.True(node.IsScript);

        // Скрытые секции построек всё равно вычисляют привязки: геттеры не должны
        // создавать placement у script-узла (иначе preset-field-invalid).
        _ = node.IsRandomPlacement;
        _ = node.IsFixedPlacement;
        _ = node.PlacementSummary;
        _ = node.ChancePercent;
        _ = node.OffsetX;
        _ = node.OffsetY;
        _ = node.OffsetZ;

        Assert.Null(node.Model.Placement);
        Assert.False(f.Generation.Editor.HasErrors);
    }

    [AvaloniaFact]
    public async Task LegacyScriptPlacement_IsRemovedOnOpenAndStaysGoneAfterSave()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("legacy", "Старый пресет", edit: manifest =>
            manifest.Layers[0].Nodes[0].Placement = new BuildPlacement());
        Assert.Contains("placement", File.ReadAllText(Path.Combine(folder, "preset.json")),
            StringComparison.OrdinalIgnoreCase);

        f.Select(folder);
        PresetEditorViewModel editor = f.Generation.Editor;

        // Нормализация снимает лишнее размещение до валидации: пресет открывается
        // на редактирование, а не как повреждённый.
        Assert.True(editor.IsEditable);
        Assert.False(editor.HasErrors);
        Assert.Null(editor.Layers[0].Nodes[0].Model.Placement);

        await editor.SaveAsync();
        Assert.DoesNotContain("placement", File.ReadAllText(Path.Combine(folder, "preset.json")),
            StringComparison.OrdinalIgnoreCase);
        Assert.True(editor.IsEditable);
        Assert.False(editor.HasErrors);
    }

    [AvaloniaFact]
    public async Task ImportCubic_AssignsScriptToItsNode()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);

        string extra = Path.Combine(f.Root, "extra.cubic");
        File.WriteAllText(extra, PresetGenerationFixture.SimpleGenerator);
        f.Dialogs.CubicFileResult = extra;

        PresetNodeItem node = f.Generation.Editor.Layers[0].Nodes[0];
        await f.Generation.Editor.ImportScriptIntoNodeAsync(node);

        Assert.EndsWith("extra.cubic", node.SelectedScript ?? "", StringComparison.Ordinal);
        Assert.Equal(node.SelectedScript, node.Model.Script);
        Assert.False(string.IsNullOrWhiteSpace(node.Model.Generator));
        Assert.DoesNotContain(f.Generation.Editor.Diagnostics, row => row.IsError);
    }

    [AvaloniaFact]
    public void Range_TextAndChunkMode_SurviveSectionSwitch()
    {
        using var f = new PresetGenerationFixture();
        var shell = new MainWindowViewModel(f.Services, f.Dialogs);

        shell.NavigateCommand.Execute(shell.NavigationItems.Single(item => item.Title == "Генерация"));
        var generation = Assert.IsType<GenerationViewModel>(shell.CurrentPage);
        var range = (IChunkRangeEditor)generation;
        range.FromXText = "5";
        range.FromYText = "6";
        range.FromZText = "7";
        range.ToXText = "9";
        range.ToYText = "";
        range.ToZText = "";
        generation.ChunkRange.ChunkMode = true;

        shell.NavigateCommand.Execute(shell.NavigationItems.Single(item => item.Title == "Миры"));
        shell.NavigateCommand.Execute(shell.NavigationItems.Single(item => item.Title == "Генерация"));

        Assert.Same(generation, shell.CurrentPage);
        Assert.Equal("5", range.FromXText);
        Assert.Equal("6", range.FromYText);
        Assert.Equal("7", range.FromZText);
        Assert.Equal("9", range.ToXText);
        Assert.Equal("", range.ToYText);
        Assert.True(generation.ChunkRange.ChunkMode);
    }

    [AvaloniaFact]
    public void Picker_ListsOwnDraftsReadyPresetsAndMenuInOrder()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("user", "Пользовательский");
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Generation.PresetPicker.RefreshPresets();

        string[] expected =
        {
            "Свой", "Черновики", "Рельеф", "Поля", "Красивый мир", "Скрипты"
        };
        Assert.Equal(expected,
            f.Generation.PresetPicker.PresetOptions.Select(option => option.DisplayName).ToArray());
    }

    [AvaloniaFact]
    public void Picker_DraftSelection_LoadsDraftIntoEditor()
    {
        using var f = new PresetGenerationFixture();
        f.Services.PresetService.SaveDraft(new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft",
            Name = "Свой пресет",
            Runtime = PresetRuntime.Scripts
        }, "draft");
        f.Generation.PresetPicker.RefreshDrafts();
        f.Generation.PresetPicker.SelectPreset("draft");

        PresetEditorViewModel editor = f.Generation.Editor;
        Assert.True(editor.IsDraft);
        Assert.True(editor.HasManifest);
        Assert.Equal("Свой пресет", editor.Name);
    }

    [AvaloniaFact]
    public void Draft_MultipleFolders_AreListed_AndFreeNameIsFourDigits()
    {
        using var f = new PresetGenerationFixture();
        f.Services.PresetService.SaveDraft(new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft",
            Name = "Первый",
            Runtime = PresetRuntime.Scripts
        }, "draft");
        f.Services.PresetService.SaveDraft(new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft-2",
            Name = "Второй",
            Runtime = PresetRuntime.Scripts
        }, "draft-2");
        f.Generation.PresetPicker.RefreshDrafts();

        PresetPickerItem drafts = f.Generation.PresetPicker.PresetOptions
            .Single(option => option.Kind == PresetPickerKind.Drafts);
        Assert.Equal(2, drafts.SubItems!.Count);
        Assert.Contains(drafts.SubItems!, item => item.DisplayName == "Первый");
        Assert.Contains(drafts.SubItems!, item => item.DisplayName == "Второй");
        Assert.Equal("Первый-0001", f.Services.PresetService.FreeName("Первый"));
    }

    [AvaloniaFact]
    public void Draft_Autosave_SurvivesNewViewModel()
    {
        using var f = new PresetGenerationFixture();
        f.Services.PresetService.SaveDraft(new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft",
            Name = "Свой пресет",
            Runtime = PresetRuntime.Scripts
        }, "draft");
        f.Generation.PresetPicker.RefreshDrafts();
        f.Generation.PresetPicker.SelectPreset("draft");
        Assert.True(f.Generation.Editor.IsDraft);

        f.Generation.Editor.Name = "Черновик после правки";
        f.Generation.Editor.SaveDraftNow();

        var restarted = new GenerationViewModel(f.Home, f.Services, f.Dialogs);
        try
        {
            Assert.True(restarted.Editor.IsDraft);
            Assert.Equal("Черновик после правки", restarted.Editor.Name);
        }
        finally
        {
            restarted.CancelPendingPreview();
        }
    }

    [AvaloniaFact]
    public async Task Preview_ThirtyTwoChunks_WithExplicitStep_AndPersistedPreferences()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));

        f.Generation.Preview.PreviewChunkSize = 32;
        f.Generation.Preview.PreviewStep = 8;
        await f.Generation.Preview.RunNowAsync();

        Heightmap map = f.Generation.Preview.PreviewMap!;
        // 32 чанка × 32 блока = 1024 блока по стороне; шаг 8 → 128 точек.
        Assert.Equal(128, map.Width);
        Assert.Equal(8, map.Step);
        Assert.Contains("32×32", f.Generation.Preview.AreaText);

        var reloaded = new UiPreferencesService(f.Services.ConfigPaths);
        Assert.Equal(32, reloaded.PreviewChunkSize);
        Assert.Equal(8, reloaded.PreviewStep);
    }

    [AvaloniaFact]
    public async Task Run_UsesDefaults_ProgressCountsOnlyProcessed_ReportCloses()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка

        Assert.True(f.Generation.OverwriteExisting);
        Assert.Equal(0, f.Generation.Threads);
        Assert.Equal("Все", f.Generation.ThreadOptions[0].Label);
        Assert.Equal(GenerateOperation.MaxThreads, f.Generation.ThreadOptions.Count - 1);

        await f.Generation.RunAsync();

        Assert.Equal(2, f.Generation.ProgressTotal);
        Assert.Equal(2, f.Generation.ProgressCurrent);
        Assert.Equal(100, f.Generation.ProgressPercent);
        OperationReportUi report = f.Dialogs.LastReport!;
        Assert.Equal("ok", report.Status);

        EnsureTheme();
        var dialog = new ReportDialogViewModel(report);
        bool closed = false;
        dialog.Closed += () => closed = true;
        var window = new Window { Width = 700, Height = 500 };
        window.Content = new ReportDialogView { DataContext = dialog };
        window.Show();
        Button close = window.GetVisualDescendants().OfType<Button>()
            .Single(button => string.Equals(button.Content as string, "Закрыть", StringComparison.Ordinal));
        close.Command!.Execute(null);
        Assert.True(closed);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Run_PromotesDraftToUserPreset_BeforeWritingChunks()
    {
        using var f = new PresetGenerationFixture();
        f.Services.PresetService.SaveDraft(new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft",
            Name = "Черновик запуска",
            Runtime = PresetRuntime.Scripts,
            Layers =
            {
                new PresetLayer
                {
                    Id = "terrain",
                    Name = "Рельеф",
                    Nodes =
                    {
                        new PresetNode
                        {
                            Id = "surface",
                            Kind = PresetNodeKind.Script,
                            Name = "Поверхность",
                            Script = "scripts/gen.cubic",
                            Generator = "г"
                        }
                    }
                }
            }
        }, "draft");
        string draftFolder = f.Services.PresetService.DraftPath("draft");
        Directory.CreateDirectory(Path.Combine(draftFolder, "scripts"));
        File.WriteAllText(Path.Combine(draftFolder, "scripts", "gen.cubic"),
            PresetGenerationFixture.SimpleGenerator);

        f.Generation.PresetPicker.RefreshDrafts();
        f.Generation.PresetPicker.SelectPreset("draft");
        Assert.True(f.Generation.Editor.IsDraft);
        f.SetRange(0, 0, 0, 0, 0, 0);

        await f.Generation.RunAsync();

        Assert.False(f.Generation.Editor.IsDraft);
        Assert.True(Directory.Exists(Path.Combine(f.UserPresets, "draft")));
        Assert.False(Directory.Exists(draftFolder));
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
    }

    [AvaloniaFact]
    public void TerrainNodePreset_EditsOneLayerAndTerrainNode()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteTerrainPreset("terrain", "Рельеф", edit: manifest =>
        {
            manifest.Terrain = null;
            manifest.Layers.Add(new PresetLayer
            {
                Id = "layers",
                Name = "Слои",
                Nodes =
                {
                    new PresetNode
                    {
                        Id = "terrain",
                        Kind = PresetNodeKind.Terrain,
                        Name = "Встроенный генератор",
                        Terrain = new TerrainPresetSettings
                        {
                            Mode = GenerationMode.Terrain,
                            Seed = 12345,
                            BaseHeight = 20,
                            Amplitude = 15
                        }
                    }
                }
            });
        });
        f.Select(folder);

        PresetEditorViewModel editor = f.Generation.Editor;
        Assert.True(editor.IsTerrain);
        Assert.False(editor.CanAddStructure);
        Assert.Single(editor.Layers);
        PresetNodeItem node = Assert.Single(editor.Layers[0].Nodes);
        Assert.Equal(PresetNodeKind.Terrain, node.Model.Kind);
        Assert.False(editor.HasTerrainError);
    }

    [AvaloniaFact]
    public async Task Editor_AccordionAndDisabledNodesAndBuilds_ArePersisted()
    {
        using var f = new PresetGenerationFixture();

        // Реальная .bsbuild из синтетического чанка: файл должен проходить валидацию.
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        BsBuildPlan plan = BsBuildWriter.BuildPlan(f.World, new ChunkSpan(0, 0, 0, 0, 0, 0));
        string archive = Path.Combine(f.Root, "example.bsbuild");
        BsBuildResult written = BsBuildWriter.Write(plan, archive, f.Services.DataPaths, new OperationOptions());
        Assert.Equal("ok", written.Status);

        string folder = f.WriteScriptPreset("surface", "Поверхность", edit: manifest =>
        {
            manifest.Layers[0].Builds.Add("builds/example.bsbuild");
            manifest.BuildPool.Add("builds/example.bsbuild");
        });
        Directory.CreateDirectory(Path.Combine(folder, "builds"));
        File.Copy(archive, Path.Combine(folder, "builds", "example.bsbuild"), overwrite: true);

        f.Select(folder);
        PresetEditorViewModel editor = f.Generation.Editor;
        PresetLayerItem layer = editor.Layers[0];

        Assert.False(layer.IsExpanded);
        layer.ToggleExpandCommand.Execute(null);
        Assert.True(layer.IsExpanded);

        editor.SelectedLayer = layer;
        editor.AddScriptNodeCommand.Execute(null);
        Assert.Equal(2, layer.Nodes.Count);

        layer.Nodes[0].Enabled = false;
        Assert.False(layer.Nodes[0].Model.Enabled);
        Assert.StartsWith("Узлов: 2", layer.NodeCountText, StringComparison.Ordinal);

        PresetBuildPoolRow build = Assert.Single(layer.Builds);
        Assert.True(build.CanToggleEnabled);
        build.IsEnabled = false;
        Assert.Contains("builds/example.bsbuild", layer.Model.DisabledBuilds);
        Assert.True(File.Exists(Path.Combine(folder, "builds", "example.bsbuild")));

        await editor.SaveAsync();
        editor.Load(editor.CurrentEntry);

        PresetLayerItem reloaded = editor.Layers[0];
        Assert.False(reloaded.Nodes[0].Model.Enabled);
        Assert.Contains("builds/example.bsbuild", reloaded.Model.DisabledBuilds);
        Assert.True(File.Exists(Path.Combine(folder, "builds", "example.bsbuild")));

        // Предпросмотр .bsbuild: карта строится из архива, на диск ничего не пишется.
        PresetBuildPoolRow buildRow = Assert.Single(reloaded.Builds);
        await buildRow.Preview!.RunNowAsync();
        Assert.NotNull(buildRow.Preview.Map);
        Assert.Contains("Предпросмотр", buildRow.Preview.Status, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Plan_DoesNotTouchExistingChunkBytes()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 32, 0, 0);

        string path = ChunkFiles.ChunkPath(f.World, 0, 0, 0);
        ChunkFiles.WriteFilled(f.World, 0, 0, 0, WorldGenerator.Stone, 0);
        byte[] before = File.ReadAllBytes(path);

        await f.Generation.BuildPlanAsync();

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(2, f.Generation.LastPresetPlan!.TotalChunks);
    }

    [AvaloniaFact]
    public async Task Range_InvalidText_HasNoSpan_PlansAndRunUnavailable()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.Generation.ChunkRange.ToXText = "abc";

        Assert.False(f.Generation.HasValidRange);
        Assert.False(f.Generation.CanRun);
        Assert.False(f.Generation.ChunkRange.TryGetSpan(out _));

        await f.Generation.BuildPlanAsync();
        Assert.Contains("Проверьте диапазон", f.Generation.StatusText);
    }

    [AvaloniaFact]
    public void Range_ChunkModeParsesChunkOrder_X_Y_Z()
    {
        using var f = new PresetGenerationFixture();
        var range = f.Generation.ChunkRange;
        range.ChunkMode = true;
        range.FromXText = "1";
        range.FromYText = "2";
        range.FromZText = "3";
        range.ToXText = "3";
        range.ToYText = "4";
        range.ToZText = "5";
        Assert.True(range.TryGetSpan(out ChunkSpan span));
        Assert.Equal(27, span.Count);
        Assert.Equal(1, span.Cx0);
        Assert.Equal(3, span.Cx1);
        Assert.Equal(2, span.Cy0);
        Assert.Equal(4, span.Cy1);
        Assert.Equal(3, span.Cz0);
        Assert.Equal(5, span.Cz1);
    }

    [AvaloniaFact]
    public void Draft_SecondSelected_LoadsSecondDraft()
    {
        using var f = new PresetGenerationFixture();
        // «Второй» раньше по времени: самый новый — «Первый».
        f.Services.PresetService.SaveDraft(CreateDraft("Второй"), "draft-2");
        f.Services.PresetService.SaveDraft(CreateDraft("Первый"), "draft");
        f.Generation.PresetPicker.RefreshDrafts();
        f.Generation.PresetPicker.SelectPreset("draft-2");

        Assert.True(f.Generation.Editor.IsDraft);
        Assert.Equal("Второй", f.Generation.Editor.Name);
    }

    [AvaloniaFact]
    public void Own_SelectsExactlyOneEmptyDraft_AndReusesIt()
    {
        using var f = new PresetGenerationFixture();
        f.Generation.PresetPicker.RefreshPresets();
        PresetPickerItem own = f.Generation.PresetPicker.PresetOptions
            .Single(option => option.Kind == PresetPickerKind.Own);

        f.Generation.PresetPicker.SelectedPresetOption = own;
        Assert.Single(f.Services.PresetService.ListDrafts());
        PresetEntry? entry = f.Generation.PresetPicker.SelectedEntry;
        Assert.NotNull(entry);
        Assert.True(f.Generation.Editor.IsDraft);

        // Повторный выбор «Свой» открывает тот же пустой черновик, без нового.
        f.Generation.PresetPicker.SelectedPresetOption = own;
        Assert.Single(f.Services.PresetService.ListDrafts());
        Assert.Equal(entry!.FolderPath, f.Generation.PresetPicker.SelectedEntry?.FolderPath);
    }

    [AvaloniaFact]
    public async Task PlanAndRun_UseGenerationRange_NotHomeRange()
    {
        using var f = new PresetGenerationFixture();
        f.WriteTerrainPreset("terrain", "Рельеф");
        f.Select(Path.Combine(f.UserPresets, "terrain"));
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка по X в диапазоне «Генерации»

        // Диапазон «Мир» остаётся пустым: один чанк.
        Assert.Equal(1, f.Home.CurrentSpan.Count);

        await f.Generation.BuildPlanAsync();
        Assert.Equal(2, f.Generation.LastPresetPlan!.TotalChunks);

        await f.Generation.RunAsync();

        Assert.Equal(2, f.Generation.ProgressTotal);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 1, 0, 0)));
    }

    static PresetManifest CreateDraft(string name)
    {
        return new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft",
            Name = name,
            Runtime = PresetRuntime.Scripts,
            Layers =
            {
                new PresetLayer
                {
                    Id = "layer",
                    Name = "Слой",
                    Nodes =
                    {
                        new PresetNode
                        {
                            Id = "node",
                            Kind = PresetNodeKind.Script,
                            Name = "Узел",
                            Script = "scripts/gen.cubic",
                            Generator = "г"
                        }
                    }
                }
            }
        };
    }
}
