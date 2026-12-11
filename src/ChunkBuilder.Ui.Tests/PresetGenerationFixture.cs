using System;
using System.Collections.Generic;
using System.IO;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Общая песочница раздела «Генерация»: временные config/data/корни пресетов, мир и VM.
/// Пресеты пишутся тестовыми сервисами Core, а не UI.
/// </summary>
public sealed class PresetGenerationFixture : IDisposable
{
    private readonly string? oldConfig = Environment.GetEnvironmentVariable("CHUNK_BUILDER_CONFIG");
    private readonly string? oldData = Environment.GetEnvironmentVariable("CHUNK_BUILDER_DATA");
    private readonly string? oldPresets = Environment.GetEnvironmentVariable("CHUNK_BUILDER_PRESETS");

    public PresetGenerationFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "chunkbuilder-generation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", Path.Combine(Root, "config"));
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", Path.Combine(Root, "data"));
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_PRESETS", Path.Combine(Root, "builtin-presets"));

        Services = new AppServices();
        Dialogs = new FakeDialogService();
        Home = new HomeViewModel(Services, Dialogs, () => CancellationToken.None);
        Generation = new GenerationViewModel(Home, Services, Dialogs);
        Generation.Preview.AutoPreview = false;
        Generation.Preview.PreviewDelayMs = 1;

        World = Path.Combine(Root, "world");
        Directory.CreateDirectory(World);
        File.WriteAllText(Path.Combine(World, "seed.txt"), "12345");
        Home.WorldPath = World;

        UserPresets = Services.PresetPaths.UserRoot;
        BuiltInPresets = Services.PresetPaths.BuiltInRoot;
        Directory.CreateDirectory(UserPresets);
        Directory.CreateDirectory(BuiltInPresets);
    }

    public string Root { get; }
    public AppServices Services { get; }
    public FakeDialogService Dialogs { get; }
    public HomeViewModel Home { get; }
    public GenerationViewModel Generation { get; }
    public string World { get; }
    public string UserPresets { get; }
    public string BuiltInPresets { get; }

    public const string SimpleGenerator =
        "@генератор(\"г\", слой=\"рельеф\")\n" +
        "функция г(чанк):\n" +
        "    чанк.поставить(\"stone\", 0, 0, 0)\n";

    /// <summary>Координаты в порядке HUD: X, Z, Y. Записывает в диапазон раздела «Генерация».</summary>
    public void SetRange(int fromX, int fromZ, int fromY, int toX, int toZ, int toY)
    {
        var range = Generation.ChunkRange;
        range.FromXText = fromX.ToString(System.Globalization.CultureInfo.InvariantCulture);
        range.FromYText = fromZ.ToString(System.Globalization.CultureInfo.InvariantCulture);
        range.FromZText = fromY.ToString(System.Globalization.CultureInfo.InvariantCulture);
        range.ToXText = toX.ToString(System.Globalization.CultureInfo.InvariantCulture);
        range.ToYText = toZ.ToString(System.Globalization.CultureInfo.InvariantCulture);
        range.ToZText = toY.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public string WriteScriptPreset(string id, string name, string scriptText = SimpleGenerator,
        Action<PresetManifest>? edit = null, bool builtIn = false)
    {
        string root = builtIn ? BuiltInPresets : UserPresets;
        string folder = Path.Combine(root, id);
        Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        File.WriteAllText(Path.Combine(folder, "scripts", "gen.cubic"), scriptText);

        var manifest = new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = id,
            Name = name,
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
        };
        edit?.Invoke(manifest);
        PresetJson.Save(Path.Combine(folder, "preset.json"), manifest);
        return folder;
    }

    public string WriteTerrainPreset(string id, string name, GenerationMode mode = GenerationMode.Terrain,
        Action<PresetManifest>? edit = null, bool builtIn = false)
    {
        string root = builtIn ? BuiltInPresets : UserPresets;
        string folder = Path.Combine(root, id);
        Directory.CreateDirectory(folder);
        var manifest = new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = id,
            Name = name,
            Runtime = PresetRuntime.Terrain,
            Terrain = new TerrainPresetSettings
            {
                Mode = mode,
                Seed = 12345,
                BaseHeight = 20,
                Amplitude = 15,
                Frequency = 0.05,
                FadeWidth = 8,
                WaterLevel = 0,
                RiverDepth = 5,
                CoalPercent = 30,
                IronPercent = 20,
                GoldPercent = 10,
                Waterfalls = true,
                SunLevel = 1
            }
        };
        edit?.Invoke(manifest);
        PresetJson.Save(Path.Combine(folder, "preset.json"), manifest);
        return folder;
    }

    public void WriteBrokenPreset(string folderName, string json)
    {
        string folder = Path.Combine(UserPresets, folderName);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "preset.json"), json);
    }

    public void Select(string folder)
    {
        Generation.PresetPicker.RefreshPresets();
        Generation.PresetPicker.RefreshDrafts();
        Generation.PresetPicker.SelectPreset(folder);
    }

    public void Dispose()
    {
        Generation.CancelPendingPreview();
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", oldConfig);
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", oldData);
        Environment.SetEnvironmentVariable("CHUNK_BUILDER_PRESETS", oldPresets);
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
