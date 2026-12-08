using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Themes.Fluent2;
using Avalonia.VisualTree;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

public class GenerationFeaturesTests
{
    [AvaloniaFact]
    public async Task ScriptPreview_AreaSize_ChangesMapDimensions()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность");
        f.Select(Path.Combine(f.UserPresets, "surface"));
        f.SetRange(0, 0, 0, 96, 0, 0); // 4×1 чанков

        f.Generation.Preview.PreviewChunkSize = 1;
        await f.Generation.Preview.RunNowAsync();
        Heightmap small = f.Generation.Preview.PreviewMap!;

        f.Generation.Preview.PreviewChunkSize = 4;
        await f.Generation.Preview.RunNowAsync();
        Heightmap large = f.Generation.Preview.PreviewMap!;

        Assert.True(large.Width > small.Width,
            $"small={small.Width}x{small.Depth} large={large.Width}x{large.Depth}");
    }

    [AvaloniaFact]
    public async Task ScriptPreview_AreaSize_ExpandsWhenRangeIsSmall()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность");
        f.Select(Path.Combine(f.UserPresets, "surface"));
        f.SetRange(0, 0, 0, 0, 0, 0); // диапазон 1 чанк

        f.Generation.Preview.PreviewChunkSize = 1;
        await f.Generation.Preview.RunNowAsync();
        Heightmap small = f.Generation.Preview.PreviewMap!;

        f.Generation.Preview.PreviewChunkSize = 4;
        await f.Generation.Preview.RunNowAsync();
        Heightmap large = f.Generation.Preview.PreviewMap!;

        Assert.Equal(32, small.Width);
        Assert.Equal(128, large.Width);
        Assert.Contains("показано вокруг него", f.Generation.Preview.AreaText);
    }

    [AvaloniaFact]
    public void ClickingSizeOption_UpdatesPreviewChunkSize()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность");
        f.Select(Path.Combine(f.UserPresets, "surface"));

        if (Application.Current is { } app && !app.Styles.OfType<Fluent2Theme>().Any())
            app.Styles.Add(new Fluent2Theme());

        var window = new Window { Width = 900, Height = 700 };
        var view = new ScriptPreviewView { DataContext = f.Generation.Preview };
        window.Content = view;
        window.Show();

        var all = window.GetVisualDescendants().OfType<ToggleButton>().ToList();
        ToggleButton target = all.First(b => (b.Content as string) == "8×8");
        Point point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)
                      ?? new Point(0, 0);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);

        Assert.Equal(8, f.Generation.Preview.PreviewChunkSize);
        Assert.True(target.IsChecked);

        ToggleButton one = all.First(b => (b.Content as string) == "1×1");
        Point point1 = one.TranslatePoint(new Point(one.Bounds.Width / 2, one.Bounds.Height / 2), window)
                       ?? new Point(0, 0);
        window.MouseDown(point1, MouseButton.Left);
        window.MouseUp(point1, MouseButton.Left);

        Assert.Equal(1, f.Generation.Preview.PreviewChunkSize);
        Assert.True(one.IsChecked);
        Assert.False(target.IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public void GenerationView_MountsAtNarrowWidth()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность");
        f.Select(Path.Combine(f.UserPresets, "surface"));
        f.Generation.GenerateNewWorld = true;

        if (Application.Current is { } app && !app.Styles.OfType<Fluent2Theme>().Any())
            app.Styles.Add(new Fluent2Theme());
        if (Application.Current?.Resources is ResourceDictionary resources)
            resources["EnumToBool"] = new ChunkBuilder.Converters.EnumToBoolConverter();

        var window = new Window { Width = 380, Height = 640 };
        window.Content = new GenerationView { DataContext = f.Generation };
        window.Show();

        Assert.NotNull(window.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void EditingBuiltInLayer_ForksAndAppliesChange()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("builtin", "Встроенный", builtIn: true);
        f.Select(Path.Combine(f.BuiltInPresets, "builtin"));
        PresetEditorViewModel editor = f.Generation.Editor;

        editor.Layers[0].Name = "Слой X";

        Assert.False(editor.IsBuiltIn);
        Assert.Equal("Слой X", editor.Layers[0].Name);
        string copy = Directory.GetDirectories(f.UserPresets).Single();
        Assert.Contains("Слой X", File.ReadAllText(Path.Combine(copy, "preset.json")));
    }

    [AvaloniaFact]
    public async Task GenerateNewWorld_CreatesMetaAndGeneratesChunks()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("surface", "Поверхность");
        f.Select(Path.Combine(f.UserPresets, "surface"));
        f.SetRange(0, 0, 0, 32, 0, 0); // 2 чанка по X
        f.Generation.GenerateNewWorld = true;
        f.Generation.NewWorldName = "Новый";
        f.Generation.NewWorldSeed = "424242";
        f.Generation.NewWorldVersion = "2";
        f.Generation.NewSpawnX = 1;
        f.Generation.NewSpawnZ = 2;
        f.Generation.NewSpawnY = 3;
        f.Generation.SelectNewWorldModeCommand.Execute(WorldMode.Exploring);

        await f.Generation.RunAsync();

        string folder = Path.Combine(f.World, "Новый");
        Assert.True(Directory.Exists(folder));
        Assert.Equal("424242", File.ReadAllText(Path.Combine(folder, "seed.txt")));
        Assert.Equal("Exploring", File.ReadAllText(Path.Combine(folder, "mode")));
        Assert.Equal("2", File.ReadAllText(Path.Combine(folder, "version")));
        Assert.Equal(12, new FileInfo(Path.Combine(folder, "last.pos")).Length);
        Assert.Equal(folder, f.Home.WorldPath);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(folder, 0, 0, 0)));
    }

    [AvaloniaFact]
    public void EditingBuiltInPreset_ForksIntoUserPreset()
    {
        using var f = new PresetGenerationFixture();
        f.WriteScriptPreset("builtin", "Встроенный", builtIn: true);
        f.Select(Path.Combine(f.BuiltInPresets, "builtin"));
        PresetEditorViewModel editor = f.Generation.Editor;
        Assert.True(editor.IsBuiltIn);

        editor.Seed = 777;

        Assert.False(editor.IsBuiltIn);
        Assert.StartsWith("Встроенный-", editor.Name);
        string[] copies = Directory.GetDirectories(f.UserPresets);
        Assert.Single(copies);
        Assert.Contains("\"seed\": 777", File.ReadAllText(Path.Combine(copies[0], "preset.json")));
        Assert.DoesNotContain("\"seed\": 777",
            File.ReadAllText(Path.Combine(f.BuiltInPresets, "builtin", "preset.json")));

        editor.Seed = 888;
        Assert.Single(Directory.GetDirectories(f.UserPresets));
    }
}
