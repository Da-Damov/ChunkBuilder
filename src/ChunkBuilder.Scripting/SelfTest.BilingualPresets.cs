namespace ChunkBuilder.Scripting;

/// <summary>
/// Headless checks of the shipped built-in preset with Russian and English cubic syntax
/// (the «city» preset: several large .cubic scripts in a group with multiple layers).
/// Uses TestWorld for the run and never an actual game world.
/// </summary>
public static partial class ScriptSelfTest
{
    const string BilingualPresetId = "city";

    static string FindBuiltInPresetsRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "Presets");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Папка Presets не найдена от " + AppContext.BaseDirectory);
    }

    static string CheckBuiltInBilingualPresets()
    {
        string presetsRoot = FindBuiltInPresetsRoot();
        string folder = Path.Combine(presetsRoot, BilingualPresetId);
        if (!Directory.Exists(folder))
            return "presets: встроенный пресет city не найден";

        PresetLoadResult load = PresetCatalog.LoadFolder(folder, PresetSource.BuiltIn);
        if (!load.Ok || load.Manifest == null)
            return "presets: city не загрузился: " + string.Join("; ", load.Diagnostics);
        PresetManifest manifest = load.Manifest;
        if (manifest.Runtime != PresetRuntime.Scripts)
            return "presets: city должен быть runtime=scripts";
        if (manifest.Layers.Count < 2)
            return "presets: city должен содержать группу из нескольких слоёв";

        PresetCompileResult compiled = PresetCompiler.Compile(manifest, folder);
        if (!compiled.Ok)
            return "presets: city не компилируется: " + string.Join("; ", compiled.Diagnostics);
        int expectedInstances = manifest.Layers.Sum(layer => layer.Nodes.Count(node => node.Kind == PresetNodeKind.Script && node.Enabled));
        if (compiled.Instances.Count != expectedInstances)
            return "presets: city должен содержать " + expectedInstances + " экземпляров, получено " + compiled.Instances.Count;

        // Проверка локализации: в наборе есть русские и английские ключевые слова синтаксиса.
        string[] scripts = Directory.GetFiles(Path.Combine(folder, "scripts"), "*.cubic");
        if (scripts.Length < 1)
            return "presets: city должен содержать хотя бы один скрипт";
        bool russian = false;
        bool english = false;
        foreach (string scriptPath in scripts)
        {
            string text = File.ReadAllText(scriptPath);
            if (text.Contains("функция") || text.Contains("@генератор") || text.Contains(" для ")
                || text.Contains(" если ") || text.Contains(" параметр "))
            {
                russian = true;
            }

            if (text.Contains("function") || text.Contains("@generator") || text.Contains(" for ")
                || text.Contains(" if ") || text.Contains(" parameter "))
            {
                english = true;
            }
        }

        if (!russian || !english)
            return "presets: city не содержит русского и английского синтаксиса";

        // Прогон пресета на синтетическом мире (TestWorld) с проверкой детерминизма.
        using TestWorld world = TestWorld.Create("city-preset", seed: null);
        string worldPath = Path.Combine(world.Root, "world");
        Directory.CreateDirectory(worldPath);
        var data = new DataPaths(Path.Combine(world.Root, "data"));

        PresetRunOptions firstOptions = new()
        {
            PresetRoot = folder,
            Manifest = manifest,
            WorldPath = worldPath,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Threads = 2,
            OverwriteExisting = false,
            DataPaths = data
        };

        OperationResult first = PresetOperation.Run(firstOptions);
        if (first.Status != "ok")
            return "presets: прогон city " + first.Status + ": " + string.Join("; ", first.Errors);
        string chunkPath = ChunkFiles.ChunkPath(worldPath, 0, 0, 0);
        if (!File.Exists(chunkPath))
            return "presets: чанк city не записан";
        if (!ChunkRle.TryValidate(File.ReadAllBytes(chunkPath), out string rleError))
            return "presets: " + rleError;
        byte[] firstBytes = File.ReadAllBytes(chunkPath);

        PresetRunOptions secondOptions = new()
        {
            PresetRoot = folder,
            Manifest = manifest,
            WorldPath = worldPath,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Threads = 2,
            OverwriteExisting = true,
            DataPaths = data
        };

        OperationResult second = PresetOperation.Run(secondOptions);
        if (second.Status != "ok")
            return "presets: второй прогон city " + second.Status + ": " + string.Join("; ", second.Errors);
        byte[] secondBytes = File.ReadAllBytes(chunkPath);
        if (!firstBytes.AsSpan().SequenceEqual(secondBytes))
            return "presets: city не детерминирован";

        return "ok";
    }
}
