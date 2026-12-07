using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Headless-приёмка подраздела «Генерация → Скрипты»: проверка скриптов, слои и экземпляры,
/// порог предупреждения, диалог бэкапа, прогон и отмена, монтаж представления.
/// </summary>
public class ScriptsHeadlessTests
{
    private sealed class Fixture : IDisposable
    {
        private readonly string? oldConfig = Environment.GetEnvironmentVariable("CHUNK_BUILDER_CONFIG");
        private readonly string? oldData = Environment.GetEnvironmentVariable("CHUNK_BUILDER_DATA");

        public Fixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "chunkbuilder-scripts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", Path.Combine(Root, "config"));
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", Path.Combine(Root, "data"));

            Services = new AppServices();
            Dialogs = new FakeDialogService();
            Home = new HomeViewModel(Services, Dialogs, () => CancellationToken.None);
            Generation = new GenerationViewModel(Home, Services, Dialogs) { AutoPreview = false };
            Scripts = Generation.Scripts;

            World = Path.Combine(Root, "world");
            Directory.CreateDirectory(World);
            File.WriteAllText(Path.Combine(World, "seed.txt"), "12345");
            Home.WorldPath = World;

            ScriptsFolder = Path.Combine(Root, "скрипты");
            Directory.CreateDirectory(ScriptsFolder);
        }

        public string Root { get; }
        public AppServices Services { get; }
        public FakeDialogService Dialogs { get; }
        public HomeViewModel Home { get; }
        public GenerationViewModel Generation { get; }
        public ScriptsViewModel Scripts { get; }
        public string World { get; }
        public string ScriptsFolder { get; }

        public void Script(string text, string name) =>
            File.WriteAllText(Path.Combine(ScriptsFolder, name), text);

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
            Generation.CancelPendingPreview();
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

    const string Generators =
        "@генератор(\"пещеры\", слой=\"пещеры\")\n" +
        "функция пещеры(чанк):\n" +
        "    параметр плотность = 0.6\n" +
        "    чанк.поставить(\"stone\", 0, 0, 0)\n";

    const string Recipe =
        "режим = ручной\n" +
        "слои = [\"рельеф\", \"пещеры\"]\n" +
        "\n" +
        "пещеры_обычные = использовать \"генераторы::пещеры\" с { плотность: 0.4 }\n";

    const string SimpleGenerator =
        "@генератор(\"г\")\n" +
        "функция г(чанк):\n" +
        "    чанк.поставить(\"stone\", 0, 0, 0)\n";

    [AvaloniaFact]
    public async Task Compile_FillsLayersInstancesAndParameters()
    {
        using var f = new Fixture();
        f.Script(Generators, "генераторы.cubic");
        f.Script(Recipe, "рецепт.cubic");

        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        Assert.True(f.Scripts.HasScripts);
        Assert.Contains("Папка:", f.Scripts.ScriptsKindText, StringComparison.Ordinal);
        await f.Scripts.CompileAsync();

        Assert.True(f.Scripts.CanRun);
        Assert.False(f.Scripts.HasDiagnosticErrors);
        Assert.Equal(2, f.Scripts.Layers.Count);
        Assert.Equal("рельеф", f.Scripts.Layers[0].Name);
        Assert.False(f.Scripts.Layers[0].HasInstances);
        Assert.Equal("пещеры", f.Scripts.Layers[1].Name);

        var instance = Assert.Single(f.Scripts.Layers[1].Instances);
        Assert.Equal("пещеры_обычные", instance.Name);
        Assert.Equal("генераторы::пещеры", instance.Generator);
        Assert.Equal("пещеры", instance.Layer);
        Assert.Equal("состояние: чанк", instance.StateText);
        var parameter = Assert.Single(instance.Parameters);
        Assert.Equal("плотность", parameter.Name);
        Assert.Equal("число", parameter.TypeLabel);
        Assert.Equal("0.4", parameter.ValueText);
        Assert.True(f.Scripts.IsManualRecipe);
    }

    [AvaloniaFact]
    public async Task Compile_ErrorScript_ShowsDiagnosticsAndHidesLayers()
    {
        using var f = new Fixture();
        f.Script("функция сломано(:\n    чанк.поставить(\"stone\", 0, 0, 0)\n", "сломано.cubic");

        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();

        Assert.False(f.Scripts.CanRun);
        Assert.True(f.Scripts.HasDiagnostics);
        Assert.True(f.Scripts.HasDiagnosticErrors);
        Assert.Empty(f.Scripts.Layers);
        Assert.Contains(f.Scripts.Diagnostics, d => d.IsError && d.Location.Contains("сломано.cubic", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ThresholdWarning_UsesValueFromSettings()
    {
        using var f = new Fixture();
        f.Script(SimpleGenerator, "генераторы.cubic");
        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка

        f.Services.Settings.Update(s => s.ScriptChunkWarningThreshold = 1);
        f.Scripts.Refresh();

        Assert.Equal(1, f.Scripts.Threshold);
        Assert.True(f.Scripts.ShowThresholdWarning);
        Assert.Contains("порог предупреждения", f.Scripts.ThresholdWarningText, StringComparison.Ordinal);
        Assert.Contains("Чанков в диапазоне: 2", f.Scripts.PlanText, StringComparison.Ordinal);

        f.Services.Settings.Update(s => s.ScriptChunkWarningThreshold = 0);
        f.Scripts.Refresh();
        Assert.False(f.Scripts.ShowThresholdWarning);
    }

    [AvaloniaFact]
    public async Task Run_WritesChunkAndOpensBackupDialogOverThreshold()
    {
        using var f = new Fixture();
        f.Script(SimpleGenerator, "генераторы.cubic");
        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка
        f.Services.Settings.Update(s => s.ScriptChunkWarningThreshold = 1);
        f.Scripts.Refresh();
        f.Dialogs.ScriptBackupResult = ScriptBackupMode.None;

        await f.Scripts.RunAsync();

        Assert.Equal(1, f.Dialogs.ScriptBackupCalls);
        Assert.NotNull(f.Scripts.LastReport);
        Assert.Equal("ok", f.Scripts.LastReport!.Status);
        Assert.EndsWith("ok", f.Scripts.StatusText, StringComparison.Ordinal);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
        Assert.True(File.Exists(ChunkFiles.ChunkPath(f.World, 1, 0, 0)));
        Assert.Equal(100, f.Scripts.ProgressPercent);
        Assert.Equal(2, f.Scripts.ProgressTotal);
    }

    [AvaloniaFact]
    public async Task Run_BackupDialogCancel_WritesNothing()
    {
        using var f = new Fixture();
        f.Script(SimpleGenerator, "генераторы.cubic");
        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();
        f.SetRange(0, 0, 0, 32, 0, 0);
        f.Services.Settings.Update(s => s.ScriptChunkWarningThreshold = 1);
        f.Scripts.Refresh();
        f.Dialogs.ScriptBackupResult = null;

        await f.Scripts.RunAsync();

        Assert.Equal(1, f.Dialogs.ScriptBackupCalls);
        Assert.Null(f.Scripts.LastReport);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
        Assert.Contains("отменена", f.Scripts.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task Run_Cancel_StopsLongScriptWithoutWriting()
    {
        using var f = new Fixture();
        f.Script(
            "@генератор(\"долго\")\n" +
            "функция долго(чанк):\n" +
            "    счёт = 0\n" +
            "    пока счёт < 100000000:\n" +
            "        счёт = счёт + 1\n",
            "долго.cubic");
        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();

        Task run = f.Scripts.RunAsync();
        await Task.Delay(100);
        f.Scripts.CancelCommand.Execute(null);
        await run;

        Assert.EndsWith("cancelled", f.Scripts.StatusText, StringComparison.Ordinal);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(f.World, 0, 0, 0)));
    }

    [AvaloniaFact]
    public async Task Compile_NoGenerators_DisablesRun()
    {
        using var f = new Fixture();
        f.Script("# пустой модуль без генераторов\n", "пусто.cubic");

        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();

        Assert.Empty(f.Scripts.Layers);
        Assert.False(f.Scripts.CanRun);
        Assert.Contains("экземпляров нет", f.Scripts.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Settings_RoundTripScriptOptions()
    {
        using var f = new Fixture();
        var vm = new SettingsViewModel(f.Services);

        vm.ScriptWarningThreshold = 500;
        vm.ScriptDefaultLight = 7;
        vm.ScriptBackup = vm.ScriptBackupOptions.Single(o => o.Mode == ScriptBackupMode.None);

        ChunkBuilder.Settings stored = f.Services.Settings.GetCurrent();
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
        var view = new ChunkBuilder.Views.Dialogs.ScriptBackupDialogView { DataContext = vm };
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
    public void Generation_ShowScripts_Toggles()
    {
        using var f = new Fixture();
        Assert.False(f.Generation.ShowScripts);

        f.Generation.ShowScriptsCommand.Execute(null);
        Assert.True(f.Generation.ShowScripts);

        f.Generation.ShowGeneratorCommand.Execute(null);
        Assert.False(f.Generation.ShowScripts);
    }

    [AvaloniaFact]
    public async Task ScriptsView_MountsInHeadlessWindow()
    {
        using var f = new Fixture();
        f.Script(SimpleGenerator, "генераторы.cubic");
        f.Scripts.OpenScripts(f.ScriptsFolder, isFolder: true);
        await f.Scripts.CompileAsync();
        if (Avalonia.Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();

        Window window = new() { Width = 900, Height = 700 };
        var view = new ScriptsView { DataContext = f.Scripts };
        window.Content = view;
        window.Show();
        Assert.NotNull(window.Content);
        window.Close();
    }

    [AvaloniaFact]
    public async Task GenerationView_SwitchesToScriptsSection()
    {
        using var f = new Fixture();
        if (Avalonia.Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();

        Window window = new() { Width = 900, Height = 700 };
        var view = new GenerationView { DataContext = f.Generation };
        window.Content = view;
        window.Show();

        f.Generation.ShowScriptsCommand.Execute(null);
        Assert.True(f.Generation.ShowScripts);
        window.Close();
        await Task.CompletedTask;
    }
}
