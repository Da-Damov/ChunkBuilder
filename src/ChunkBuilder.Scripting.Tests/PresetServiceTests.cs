using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class PresetServiceTests
{
    static PresetManifest NewManifest(string id, string name) => new()
    {
        SchemaVersion = 1,
        Id = id,
        Name = name,
        Runtime = PresetRuntime.Scripts,
        Layers = new List<PresetLayer>()
    };

    [Fact]
    public void Save_WritesToTheUserRoot()
    {
        using var fixture = new PresetFixture();
        PresetManifest manifest = NewManifest("saved", "Сохранённый");

        PresetSaveResult result = fixture.Service.Save(manifest);

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Equal(Path.Combine(fixture.Paths.UserRoot, "saved"), result.FolderPath);
        Assert.True(File.Exists(Path.Combine(result.FolderPath, PresetJson.FileName)));
        PresetLoadResult reloaded = fixture.Service.Load(result.FolderPath);
        Assert.Equal("saved", reloaded.Manifest!.Id);
        Assert.Equal("Сохранённый", reloaded.Manifest.Name);
        Assert.Equal(PresetSource.User, reloaded.Entry.Source);
    }

    [Fact]
    public void Save_RejectsFolderNamesWithSeparators()
    {
        using var fixture = new PresetFixture();

        PresetSaveResult result = fixture.Service.Save(NewManifest("saved", "С"), "a/b");

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid);
    }

    [Fact]
    public void RoundTrip_PreservesKnownAndUnknownFields()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("surface", PresetTestData.Manifest("surface", "Поверхность",
            extra: "\"custom\": { \"keep\": [1, 2] }"));
        PresetLoadResult loaded = fixture.Service.Load(folder);
        Assert.NotNull(loaded.Manifest);

        PresetSaveResult saved = fixture.Service.Save(loaded.Manifest!, "surface-copy");
        PresetLoadResult again = fixture.Service.Load(saved.FolderPath);

        Assert.Equal("surface", again.Manifest!.Id);
        Assert.Equal("Поверхность", again.Manifest.Name);
        Assert.NotNull(again.Manifest.Extra);
        Assert.True(again.Manifest.Extra!.ContainsKey("custom"));
        Assert.Equal(System.Text.Json.JsonValueKind.Object, again.Manifest.Extra["custom"].ValueKind);
    }

    [Fact]
    public void Delete_MovesTheFolderToTrash()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("victim");
        PresetEntry entry = fixture.Service.Load(folder).Entry;

        Assert.True(fixture.Service.Delete(entry, out string error), error);

        Assert.False(Directory.Exists(folder));
        Assert.True(Directory.Exists(Path.Combine(fixture.Paths.TrashDir, "victim")));
    }

    [Fact]
    public void Delete_RefusesBuiltInPresets()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.BuiltInRoot, "surface");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName), PresetTestData.Manifest("surface"));
        PresetEntry entry = PresetCatalog.LoadFolder(folder, PresetSource.BuiltIn).Entry;

        Assert.False(fixture.Service.Delete(entry, out string error));

        Assert.Contains("Встроенный", error, StringComparison.Ordinal);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void Duplicate_CopiesFilesAndUpdatesId()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("original", PresetTestData.Manifest("original", "Оригинал"));
        PresetEntry entry = fixture.Service.Load(folder).Entry;

        PresetEntry? copy = fixture.Service.Duplicate(entry, "copy", "Копия", out IReadOnlyList<PresetDiagnostic> diagnostics);

        Assert.NotNull(copy);
        Assert.Empty(diagnostics);
        Assert.Equal("copy", copy!.Id);
        Assert.Equal("Копия", copy.Name);
        Assert.True(File.Exists(Path.Combine(copy.FolderPath, "scripts", "генераторы.cubic")));
        PresetLoadResult reloaded = fixture.Service.Load(copy.FolderPath);
        Assert.Equal("copy", reloaded.Manifest!.Id);
        Assert.Equal("Копия", reloaded.Manifest.Name);
    }

    [Fact]
    public void Duplicate_RejectsExistingTarget()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("original");
        fixture.WritePreset("copy");
        PresetEntry entry = fixture.Service.Load(folder).Entry;

        Assert.Null(fixture.Service.Duplicate(entry, "copy", "Копия", out IReadOnlyList<PresetDiagnostic> diagnostics));

        Assert.Contains(diagnostics, d => d.Code == PresetDiagnosticCodes.IdDuplicate);
    }

    [Fact]
    public void ReadWriteScript_UsesTheUserRoot()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("editable");

        Assert.True(fixture.Service.WriteScript(folder, "scripts/новый.cubic", "@генератор(\"н\")\nфункция н(чанк):\n    вернуть\n",
            out IReadOnlyList<PresetDiagnostic> writeDiagnostics), string.Join("\n", writeDiagnostics));

        string? text = fixture.Service.ReadScript(folder, "scripts/новый.cubic",
            out IReadOnlyList<PresetDiagnostic> readDiagnostics);
        Assert.Empty(readDiagnostics);
        Assert.Contains("@генератор(\"н\")", text, StringComparison.Ordinal);
    }

    [Fact]
    public void WriteScript_RefusesBuiltInAndEscapes()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.BuiltInRoot, "surface");
        Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName), PresetTestData.Manifest("surface"));

        Assert.False(fixture.Service.WriteScript(folder, "scripts/x.cubic", "функция f(чанк):\n    вернуть\n",
            out IReadOnlyList<PresetDiagnostic> builtIn));
        Assert.Contains(builtIn, d => d.Code == PresetDiagnosticCodes.PathInvalid);

        string user = fixture.WritePreset("user");
        Assert.False(fixture.Service.WriteScript(user, "../escape.cubic", "функция f(чанк):\n    вернуть\n",
            out IReadOnlyList<PresetDiagnostic> escape));
        Assert.Contains(escape, d => d.Code == PresetDiagnosticCodes.PathInvalid);
    }

    [Fact]
    public void Draft_RoundTrip()
    {
        using var fixture = new PresetFixture();
        Assert.Null(fixture.Service.LoadDraft());

        PresetSaveResult saved = fixture.Service.SaveDraft(NewManifest("draft", "Черновик"));

        // Drafts live in their own folder (.draft/<id>/preset.json), preset-format.md §11.
        Assert.True(File.Exists(Path.Combine(fixture.Service.DraftPath("draft"), PresetJson.FileName)));
        PresetLoadResult? draft = fixture.Service.LoadDraft();
        Assert.Equal("draft", draft!.Manifest!.Id);
        Assert.Equal("Черновик", draft.Manifest.Name);
        Assert.True(saved.Ok);

        fixture.Service.ClearDraft();
        Assert.Null(fixture.Service.LoadDraft());
    }

    [Fact]
    public void ImportFolder_CopiesIntoTheUserRoot()
    {
        using var fixture = new PresetFixture();
        string source = Path.Combine(fixture.Root.Root, "incoming");
        Directory.CreateDirectory(Path.Combine(source, "scripts"));
        File.WriteAllText(Path.Combine(source, PresetJson.FileName), PresetTestData.Manifest("incoming", "Входящий"));
        File.WriteAllText(Path.Combine(source, "scripts", "генераторы.cubic"), PresetTestData.GeneratorScript);

        PresetImportResult result = fixture.Service.ImportFolder(source);

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Equal(Path.Combine(fixture.Paths.UserRoot, "incoming"), result.Entry!.FolderPath);
        Assert.True(File.Exists(Path.Combine(result.Entry.FolderPath, "scripts", "генераторы.cubic")));
    }

    [Fact]
    public void ImportFolder_ConflictPolicyIsDecidedByTheCaller()
    {
        using var fixture = new PresetFixture();
        string source = Path.Combine(fixture.Root.Root, "incoming");
        Directory.CreateDirectory(Path.Combine(source, "scripts"));
        File.WriteAllText(Path.Combine(source, PresetJson.FileName), PresetTestData.Manifest("incoming", "Входящий"));
        File.WriteAllText(Path.Combine(source, "scripts", "генераторы.cubic"), PresetTestData.GeneratorScript);
        Assert.True(fixture.Service.ImportFolder(source).Ok);

        PresetImportResult ask = fixture.Service.ImportFolder(source);
        Assert.Equal("incoming", ask.ConflictId);
        Assert.Null(ask.Entry);

        PresetImportResult renamed = fixture.Service.ImportFolder(source, PresetImportConflict.Rename);
        Assert.True(renamed.Ok, string.Join("\n", renamed.Diagnostics));
        Assert.Equal("incoming-copy", renamed.Entry!.Id);

        PresetImportResult skipped = fixture.Service.ImportFolder(source, PresetImportConflict.Skip);
        Assert.Null(skipped.Entry);
        Assert.DoesNotContain(skipped.Diagnostics, d => d.Severity == PresetSeverity.Error);

        PresetImportResult overwritten = fixture.Service.ImportFolder(source, PresetImportConflict.Overwrite);
        Assert.True(overwritten.Ok, string.Join("\n", overwritten.Diagnostics));
        Assert.True(Directory.Exists(Path.Combine(fixture.Paths.TrashDir, "incoming")));
    }

    [Fact]
    public void ImportArchive_ExtractsAndImports()
    {
        using var fixture = new PresetFixture();
        string source = Path.Combine(fixture.Root.Root, "source");
        Directory.CreateDirectory(Path.Combine(source, "scripts"));
        File.WriteAllText(Path.Combine(source, PresetJson.FileName), PresetTestData.Manifest("source"));
        File.WriteAllText(Path.Combine(source, "scripts", "генераторы.cubic"), PresetTestData.GeneratorScript);
        using var zip = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(zip,
                   System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string relative = "surface/" + Path.GetRelativePath(source, file).Replace('\\', '/');
                System.IO.Compression.ZipArchiveEntry entry = archive.CreateEntry(relative);
                using Stream output = entry.Open();
                using FileStream input = File.OpenRead(file);
                input.CopyTo(output);
            }
        }

        zip.Position = 0;
        PresetImportResult result = fixture.Service.ImportArchive(zip);

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.True(File.Exists(Path.Combine(result.Entry!.FolderPath, "scripts", "генераторы.cubic")));
    }

    [Fact]
    public void ImportArchive_RejectsEntriesEscapingTheStagingFolder()
    {
        using var fixture = new PresetFixture();
        using var zip = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(zip,
                   System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            System.IO.Compression.ZipArchiveEntry entry = archive.CreateEntry("../escape.txt");
            using Stream output = entry.Open();
            output.WriteByte(1);
        }

        zip.Position = 0;
        PresetImportResult result = fixture.Service.ImportArchive(zip);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid);
        Assert.False(File.Exists(Path.Combine(fixture.Paths.DataRoot, "escape.txt")));
    }

    [Fact]
    public void Export_WritesADeterministicArchive()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        PresetEntry entry = fixture.Service.Load(folder).Entry;
        string firstPath = Path.Combine(fixture.Root.Root, "first.zip");
        string secondPath = Path.Combine(fixture.Root.Root, "second.zip");

        PresetExportResult first = fixture.Service.Export(entry, firstPath);
        PresetExportResult second = fixture.Service.Export(entry, secondPath);

        Assert.True(first.Ok, string.Join("\n", first.Diagnostics));
        Assert.True(second.Ok, string.Join("\n", second.Diagnostics));
        Assert.Equal(first.Files, second.Files);
        Assert.Equal(File.ReadAllBytes(firstPath), File.ReadAllBytes(secondPath));
        using System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(firstPath);
        Assert.Contains(zip.Entries, e => e.FullName == PresetJson.FileName);
        Assert.Contains(zip.Entries, e => e.FullName == "scripts/генераторы.cubic");
    }

    [Fact]
    public void PromoteDraft_MovesTheDraftFolderIntoTheUserRoot()
    {
        using var fixture = new PresetFixture();
        var manifest = NewManifest("draft", "Черновик");
        fixture.Service.SaveDraft(manifest);
        string draftFolder = fixture.Service.DraftPath("draft");
        Directory.CreateDirectory(Path.Combine(draftFolder, "scripts"));
        File.WriteAllText(Path.Combine(draftFolder, "scripts", "x.cubic"),
            PresetTestData.GeneratorScript);

        PresetEntry? promoted = fixture.Service.PromoteDraft(manifest, "promoted", "Итог", false,
            out IReadOnlyList<PresetDiagnostic> diagnostics);

        Assert.NotNull(promoted);
        Assert.DoesNotContain(diagnostics, d => d.Severity == PresetSeverity.Error);
        Assert.Equal("promoted", promoted!.Id);
        Assert.Equal("Итог", promoted.Name);
        Assert.False(Directory.Exists(draftFolder));
        Assert.True(File.Exists(Path.Combine(promoted.FolderPath, "scripts", "x.cubic")));
    }

    [Fact]
    public void ListFiles_ReturnsScriptsAndBuildsInOrdinalOrder()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("files");
        Directory.CreateDirectory(Path.Combine(folder, "builds"));
        File.WriteAllBytes(Path.Combine(folder, "builds", "дом.bsbuild"), new byte[] { 1, 2, 3 });

        IReadOnlyList<string> files = fixture.Service.ListFiles(folder);

        Assert.Contains("scripts/генераторы.cubic", files);
        Assert.Contains("builds/дом.bsbuild", files);
        Assert.DoesNotContain(PresetJson.FileName, files);
        Assert.Equal(files.OrderBy(f => f, StringComparer.Ordinal), files);
    }

    [Fact]
    public void ImportBuildAndScript_CopyIntoAWritablePreset()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("import");
        string build = Path.Combine(fixture.Root.Root, "внешняя.bsbuild");
        File.WriteAllBytes(build, new byte[] { 1, 2, 3 });
        string script = Path.Combine(fixture.Root.Root, "внешний.cubic");
        File.WriteAllText(script, PresetTestData.GeneratorScript);

        Assert.True(fixture.Service.ImportBuild(folder, build, out string? buildRelative,
            out IReadOnlyList<PresetDiagnostic> buildDiagnostics), string.Join("\n", buildDiagnostics));
        Assert.Equal("builds/внешняя.bsbuild", buildRelative);
        Assert.True(File.Exists(Path.Combine(folder, buildRelative!)));

        Assert.True(fixture.Service.ImportScript(folder, script, out string? scriptRelative,
            out IReadOnlyList<PresetDiagnostic> scriptDiagnostics), string.Join("\n", scriptDiagnostics));
        Assert.Equal("scripts/внешний.cubic", scriptRelative);
        Assert.True(File.Exists(Path.Combine(folder, scriptRelative!)));
        Assert.True(fixture.Service.Exists(folder, scriptRelative!));
    }

    [Fact]
    public void ImportBuild_RefusesABuiltInPreset()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("builtin-import");
        string moved = Path.Combine(fixture.BuiltInRoot, "builtin-import");
        Directory.Move(folder, moved);
        string build = Path.Combine(fixture.Root.Root, "x.bsbuild");
        File.WriteAllBytes(build, new byte[] { 1 });

        Assert.False(fixture.Service.ImportBuild(moved, build, out _,
            out IReadOnlyList<PresetDiagnostic> diagnostics));
        Assert.Contains(diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid);
    }

    [Fact]
    public void UserPresetExists_OnlyInsideTheUserRoot()
    {
        using var fixture = new PresetFixture();
        fixture.WritePreset("mine");

        Assert.True(fixture.Service.UserPresetExists("mine"));
        Assert.False(fixture.Service.UserPresetExists("other"));
        Assert.False(fixture.Service.UserPresetExists("../mine"));
    }
}
