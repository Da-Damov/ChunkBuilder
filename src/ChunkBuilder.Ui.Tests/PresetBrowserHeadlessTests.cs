using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views.Dialogs;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Headless-приёмка P4–P6: браузер пресетов, фильтры, битые пресеты, read-only встроенных,
/// редактор слоёв/скриптов, черновик, превью без записи, план и запуск пресета.
/// </summary>
public class PresetBrowserHeadlessTests
{
    [AvaloniaFact]
    public void Browser_ListsBothRoots_UserOverridesBuiltIn()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("shared", "Встроенный вариант", builtIn: true);
        f.WriteScriptPreset("shared", "Пользовательский вариант");
        f.WriteScriptPreset("only-user", "Только пользовательский");

        f.Generation.Browser.Refresh();

        Assert.Equal(2, f.Generation.Browser.VisiblePresets.Count);
        Assert.Contains(f.Generation.Browser.VisiblePresets,
            item => item.Id == "shared" && item.SourceText == "пользовательский");

        f.Generation.Browser.ShowHidden = true;
        Assert.Equal(3, f.Generation.Browser.VisiblePresets.Count);
        Assert.Contains(f.Generation.Browser.VisiblePresets, item => item.IsShadowed);
    }

    [AvaloniaFact]
    public void Browser_SearchAndTagFilters()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность", edit: manifest => manifest.Tags.Add("природа"));
        f.WriteScriptPreset("caves", "Пещеры", edit: manifest => manifest.Tags.Add("подземелье"));
        f.Generation.Browser.Refresh();

        f.Generation.Browser.SearchText = "поверх";
        f.Generation.Browser.ApplyFilterNow();
        Assert.Single(f.Generation.Browser.VisiblePresets);
        Assert.Equal("surface", f.Generation.Browser.VisiblePresets[0].Id);

        f.Generation.Browser.SearchText = "";
        f.Generation.Browser.ApplyFilterNow();
        PresetTagChip chip = f.Generation.Browser.Tags.Single(tag => tag.Tag == "подземелье");
        chip.ToggleCommand!.Execute(null);
        Assert.Single(f.Generation.Browser.VisiblePresets);
        Assert.Equal("caves", f.Generation.Browser.VisiblePresets[0].Id);

        f.Generation.Browser.ClearFiltersCommand.Execute(null);
        Assert.Equal(2, f.Generation.Browser.VisiblePresets.Count);
    }

    [AvaloniaFact]
    public void BrokenPreset_DoesNotCrash_ShowsDiagnostics()
    {
        using var f = new PresetGenerationFixture();
        f.WriteBrokenPreset("broken", "{ это не json ");
        f.Generation.Browser.Refresh();

        PresetListItem item = f.Generation.Browser.VisiblePresets.Single();
        Assert.True(item.IsBroken);
        Assert.True(item.HasError);

        f.Generation.Browser.SelectedItem = item;
        Assert.True(f.Generation.Editor.HasManifest == false);
        Assert.True(f.Generation.Editor.IsReadOnly);
        Assert.True(f.Generation.Editor.HasDiagnostics);
        Assert.False(f.Generation.Editor.IsEditable);
        Assert.False(f.Generation.Browser.CanDuplicate);
    }

    [AvaloniaFact]
    public async Task BuiltInPreset_ForksOnEdit_AndCanBeDuplicated()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("builtin", "Встроенный", builtIn: true);
        f.Select(folder);

        Assert.True(f.Generation.Editor.IsBuiltIn);
        Assert.False(f.Generation.Editor.IsReadOnly);
        Assert.True(f.Generation.Editor.IsEditable);
        Assert.Contains("автоматически создаётся пользовательская копия", f.Generation.Editor.ReadOnlyBanner);
        Assert.False(f.Generation.Editor.SaveCommand.CanExecute(null));

        await f.Generation.Editor.DuplicateToUserAsync();

        Assert.False(f.Generation.Editor.IsBuiltIn);
        Assert.Contains(Directory.EnumerateDirectories(f.UserPresets),
            path => path.StartsWith(Path.Combine(f.UserPresets, "builtin"), StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ScriptPreset_PlanAndRun_WritesChunks()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка

        await f.Generation.BuildPlanAsync();

        PresetPlan plan = f.Generation.LastPresetPlan!;
        Assert.Equal(2, plan.TotalChunks);
        Assert.Equal(2, plan.CreateChunks);
        Assert.True(plan.Ok);
        Assert.Contains("Пресет: surface", f.Generation.PlanText);

        f.Dialogs.ConfirmResult = true;
        await f.Generation.RunAsync();

        Assert.NotNull(f.Generation.LastReport);
        Assert.Equal("ok", f.Generation.LastReport!.Status);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 1, 0, 0)));
    }

    [AvaloniaFact]
    public async Task ScriptPreview_RunsInMemory_WithoutWritingChunks()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);
        f.SetRange(0, 0, 0, 32, 0, 0);

        await f.Generation.Preview.RunNowAsync();

        Assert.NotNull(f.Generation.Preview.PreviewMap);
        Assert.Empty(Directory.EnumerateFiles(f.World, "*.chunk", SearchOption.AllDirectories));
        Assert.NotEmpty(f.Generation.Preview.PreviewStatus);
        Assert.True(f.Generation.Preview.HasLegend);
    }

    [AvaloniaFact]
    public async Task Editor_AddLayerAndNode_SaveReloadRoundTrip()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);
        PresetEditorViewModel editor = f.Generation.Editor;

        editor.AddLayerCommand.Execute(null);
        Assert.Equal(2, editor.Layers.Count);

        editor.SelectedLayer = editor.Layers[0];
        editor.AddScriptNodeCommand.Execute(null);
        Assert.Equal(2, editor.Layers[0].Model.Nodes.Count);

        await editor.SaveAsync();
        editor.Load(editor.CurrentEntry);

        Assert.Equal(2, editor.Layers.Count);
        Assert.Equal(2, editor.Layers[0].Model.Nodes.Count);
    }

    [AvaloniaFact]
    public async Task ScriptsEditor_SaveThroughPresetService()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);
        PresetEditorViewModel editor = f.Generation.Editor;

        editor.SelectedFile = editor.Files.Single(file => file.RelativePath == "scripts/gen.cubic");
        Assert.True(editor.HasSelectedScript);
        editor.ScriptText += "# правка редактора\n";
        await editor.SaveScriptAsync();

        string? saved = f.Services.PresetService.ReadScript(folder, "scripts/gen.cubic", out _);
        Assert.NotNull(saved);
        Assert.Contains("правка редактора", saved);
    }

    [AvaloniaFact]
    public async Task Draft_Create_Autosave_AndPromote()
    {
        using var f = new PresetGenerationFixture();

        await f.Generation.Browser.CreateOwnAsync();
        PresetEditorViewModel editor = f.Generation.Editor;
        Assert.True(editor.IsDraft);
        Assert.True(editor.HasManifest);

        editor.Name = "Мой черновик";
        editor.SaveDraftNow();
        PresetLoadResult? draft = f.Services.PresetService.LoadDraft();
        Assert.NotNull(draft);
        Assert.Equal("Мой черновик", draft!.Manifest!.Name);

        editor.Id = "my-preset";
        await editor.SaveDraftAsAsync();

        Assert.True(Directory.Exists(Path.Combine(f.UserPresets, "my-preset")));
        Assert.False(editor.IsDraft);
        Assert.False(f.Services.PresetService.LoadDraft() is { Manifest: not null });
    }

    [AvaloniaFact]
    public async Task ImportFolder_WithConflict_RenamesPreset()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("shared", "Существующий");

        string external = Path.Combine(f.Root, "external", "shared");
        Directory.CreateDirectory(Path.Combine(external, "scripts"));
        File.WriteAllText(Path.Combine(external, "scripts", "gen.cubic"), PresetGenerationFixture.SimpleGenerator);
        PresetJson.Save(Path.Combine(external, "preset.json"), new PresetManifest
        {
            SchemaVersion = 1,
            Id = "shared",
            Name = "Импортируемый",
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
                            Script = "scripts/gen.cubic",
                            Generator = "г"
                        }
                    }
                }
            }
        });

        f.Dialogs.PresetFolderResult = external;
        f.Dialogs.ConflictResult = PresetConflictChoice.Rename;
        await f.Generation.Browser.ImportFolderAsync();

        Assert.Equal(1, f.Dialogs.ConflictCalls);
        Assert.True(Directory.Exists(Path.Combine(f.UserPresets, "shared-copy")));
    }

    [AvaloniaFact]
    public void LargeCatalog_500Presets_ListAndSearch()
    {        using var f = new PresetGenerationFixture();
        for (int i = 0; i < 500; i++)
        {
            string folder = Path.Combine(f.UserPresets, "p" + i.ToString("000"));
            Directory.CreateDirectory(folder);
            PresetJson.Save(Path.Combine(folder, "preset.json"), new PresetManifest
            {
                SchemaVersion = 1,
                Id = "p" + i.ToString("000"),
                Name = "Пресет " + i.ToString("000"),
                Tags = { i % 2 == 0 ? "чётный" : "нечётный" },
                Runtime = PresetRuntime.Scripts
            });
        }

        f.Generation.Browser.Refresh();
        Assert.Equal(500, f.Generation.Browser.VisiblePresets.Count);

        f.Generation.Browser.SearchText = "p499";
        f.Generation.Browser.ApplyFilterNow();
        Assert.Single(f.Generation.Browser.VisiblePresets);
        Assert.Equal("p499", f.Generation.Browser.VisiblePresets[0].Id);
    }

    [AvaloniaFact]
    public void BundledRoot_FeedsBuiltInPresetsAndTemplates()
    {
        using var f = new PresetGenerationFixture();
        string bundled = Path.Combine(f.Root, "bundled");
        Directory.CreateDirectory(Path.Combine(bundled, "Presets"));
        Directory.CreateDirectory(Path.Combine(bundled, "Template"));
        string? old = Environment.GetEnvironmentVariable("CHUNK_BUILDER_BUNDLED_ROOT");
        string? oldPresets = Environment.GetEnvironmentVariable("CHUNK_BUILDER_PRESETS");
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_BUNDLED_ROOT", bundled);
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_PRESETS", null);
        try
        {
            var services = new ChunkBuilder.Services.AppServices();
            Assert.Contains(services.PresetPaths.Roots, root =>
                root.Source == PresetSource.BuiltIn
                && string.Equals(root.Path, Path.Combine(bundled, "Presets"), StringComparison.Ordinal));
            Assert.Contains(services.Templates.Roots, root =>
                string.Equals(root, Path.Combine(bundled, "Template"), StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_BUNDLED_ROOT", old);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_PRESETS", oldPresets);
        }
    }

    [AvaloniaFact]
    public void Settings_RoundTripScriptOptions()
    {
        using var f = new PresetGenerationFixture();
        var vm = new SettingsViewModel(f.Services);

        vm.ScriptWarningThreshold = 500;
        vm.ScriptDefaultLight = 7;
        vm.ScriptBackup = vm.ScriptBackupOptions.Single(o => o.Mode == ScriptBackupMode.None);

        Settings stored = f.Services.Settings.GetCurrent();
        Assert.Equal(500, stored.ScriptChunkWarningThreshold);
        Assert.Equal("none", stored.ScriptBackupMode);
        Assert.Equal(7, stored.ScriptDefaultLight);

        f.Services.Settings.Update(s => s.ScriptChunkWarningThreshold = 77);
        vm.Refresh();
        Assert.Equal(77, vm.ScriptWarningThreshold);
    }

    [AvaloniaFact]
    public async Task ConfirmScriptBackupAsync_HostsDialogAndReturnsChoice()
    {
        ScriptBackupDialogViewModel? captured = null;
        AvaloniaDialogService.DialogHost = vm => captured = vm as ScriptBackupDialogViewModel;
        try
        {
            var service = new AvaloniaDialogService();
            Task<ScriptBackupMode?> task = service.ConfirmScriptBackupAsync(9000, 8192, CancellationToken.None);
            Assert.NotNull(captured);
            captured!.NoneCommand.Execute(null);
            Assert.Equal(ScriptBackupMode.None, await task);
        }
        finally
        {
            AvaloniaDialogService.DialogHost = _ => { };
        }
    }

    [AvaloniaFact]
    public void ScriptBackupDialogView_MountsInHeadlessWindow()
    {
        var vm = new ScriptBackupDialogViewModel(9000, 8192);
        Window window = new() { Width = 640, Height = 480 };
        var view = new ScriptBackupDialogView { DataContext = vm };
        window.Content = view;
        window.Show();
        Assert.NotNull(window.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void BackupDialog_ReturnsChosenMode()
    {
        var vm = new ScriptBackupDialogViewModel(9000, 8192);
        ScriptBackupMode? result = null;
        vm.Closed += choice => result = choice;

        vm.TouchedCommand.Execute(null);
        Assert.Equal(ScriptBackupMode.Touched, result);

        vm.NoneCommand.Execute(null);
        Assert.Equal(ScriptBackupMode.None, result);

        vm.CancelCommand.Execute(null);
        Assert.Null(result);
    }

    [AvaloniaFact]
    public async Task ImportArchive_ExtractsPreset_AndRejectsEscapingEntries()
    {
        using var f = new PresetGenerationFixture();
        using var buffer = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(buffer,
                   System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                var entry = zip.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(text);
            }

            Add("архив/preset.json", """
                {
                  "schemaVersion": 1,
                  "id": "from-archive",
                  "name": "Из архива",
                  "runtime": "scripts",
                  "layers": [
                    {
                      "id": "terrain",
                      "name": "Рельеф",
                      "nodes": [
                        { "id": "surface", "kind": "script", "script": "scripts/gen.cubic", "generator": "г" }
                      ]
                    }
                  ]
                }
                """);
            Add("архив/scripts/gen.cubic", PresetGenerationFixture.SimpleGenerator);
            Add("../evil.txt", "не должен распаковаться");
        }

        buffer.Position = 0;
        f.Dialogs.PresetArchiveStream = buffer;
        await f.Generation.Browser.ImportArchiveAsync();

        Assert.True(Directory.Exists(Path.Combine(f.UserPresets, "from-archive")));
        Assert.Contains(f.Generation.Browser.VisiblePresets, item => item.Id == "from-archive");
        Assert.False(File.Exists(Path.Combine(f.Root, "evil.txt")));
    }

    [AvaloniaFact]
    public async Task Browser_Export_WritesZipThroughPresetService()
    {
        using var f = new PresetGenerationFixture();
        string folder = f.WriteScriptPreset("surface", "Поверхность");
        f.Select(folder);
        var stream = new MemoryStream();
        f.Dialogs.PresetExportStream = stream;

        await f.Generation.Browser.ExportAsync();

        byte[] bytes = stream.ToArray();
        Assert.NotEmpty(bytes);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes),
            System.IO.Compression.ZipArchiveMode.Read);
        Assert.Contains(zip.Entries, entry => entry.FullName.EndsWith("preset.json", StringComparison.Ordinal));
        Assert.Contains(zip.Entries, entry => entry.FullName.EndsWith("gen.cubic", StringComparison.Ordinal));
        Assert.Contains("Экспортировано", f.Generation.Browser.StatusText);
    }

    [AvaloniaFact]
    public void PresetConflictDialog_ReturnsChoice()
    {
        var vm = new PresetConflictDialogViewModel("surface");
        PresetConflictChoice? result = null;
        vm.Closed += choice => result = choice;

        vm.SkipCommand.Execute(null);
        Assert.Equal(PresetConflictChoice.Skip, result);

        vm.OverwriteCommand.Execute(null);
        Assert.Equal(PresetConflictChoice.Overwrite, result);

        vm.RenameCommand.Execute(null);
        Assert.Equal(PresetConflictChoice.Rename, result);
    }
}
