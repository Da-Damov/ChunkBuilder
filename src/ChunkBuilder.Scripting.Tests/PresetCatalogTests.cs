using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class PresetCatalogTests
{
    [Fact]
    public void TwoRoots_UserPresetShadowsBuiltIn()
    {
        using var fixture = new PresetFixture();
        fixture.WritePreset("builtin-surface", PresetTestData.Manifest("surface", "Встроенная"));
        Directory.Move(Path.Combine(fixture.PresetsRoot, "builtin-surface"),
            Path.Combine(fixture.BuiltInRoot, "surface"));
        fixture.WritePreset("user-surface", PresetTestData.Manifest("surface", "Пользовательская"));

        var catalog = new PresetCatalog(new[] { fixture.BuiltInRoot, fixture.PresetsRoot });

        List<PresetEntry> surfaces = catalog.Entries.Where(e => e.Id == "surface").ToList();
        Assert.Equal(2, surfaces.Count);
        PresetEntry winner = Assert.Single(surfaces.Where(e => e.ShadowedBy == null));
        Assert.Equal(PresetSource.User, winner.Source);
        Assert.Equal("Пользовательская", winner.Name);
        PresetEntry shadowed = Assert.Single(surfaces.Where(e => e.ShadowedBy != null));
        Assert.Equal(PresetSource.BuiltIn, shadowed.Source);
        Assert.Contains(catalog.Diagnostics, d => d.Code == PresetDiagnosticCodes.IdDuplicate);
    }

    [Fact]
    public void BrokenJson_DoesNotThrow_AndIsMarked()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "broken");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName), "{ это не json");

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        PresetEntry entry = Assert.Single(catalog.Entries);
        Assert.Equal("broken", entry.Id);
        Assert.True(entry.IsBroken);
        Assert.Contains(entry.Diagnostics, d => d.Code == PresetDiagnosticCodes.JsonInvalid);
        Assert.Null(catalog.Load(entry).Manifest);
    }

    [Fact]
    public void FolderWithoutManifest_IsNotIndexed_ButReported()
    {
        using var fixture = new PresetFixture();
        Directory.CreateDirectory(Path.Combine(fixture.PresetsRoot, "empty"));

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        Assert.Empty(catalog.Entries);
        Assert.Contains(catalog.Diagnostics, d => d.Code == PresetDiagnosticCodes.ManifestMissing);
    }

    [Fact]
    public void UnsupportedSchema_IsReadOnly()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("future",
            PresetTestData.Manifest("future").Replace("\"schemaVersion\": 2", "\"schemaVersion\": 3", StringComparison.Ordinal));

        PresetEntry entry = Assert.Single(new PresetCatalog(new[] { fixture.PresetsRoot }).Entries);
        PresetLoadResult load = new PresetCatalog(new[] { fixture.PresetsRoot }).Load(entry);

        Assert.True(load.ReadOnly);
        Assert.NotNull(load.Manifest);
        Assert.Contains(load.Diagnostics, d => d.Code == PresetDiagnosticCodes.SchemaUnsupported);
        // Read-only, not damaged: the browser/editor can still open it with a banner.
        Assert.False(entry.IsBroken);
        Assert.False(load.Entry.IsBroken);
        Assert.Equal(folder, entry.FolderPath);
    }

    [Fact]
    public void ScriptPreset_NegativeSeed_IsValid()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("negative",
            "{ \"schemaVersion\": 2, \"id\": \"negative\", \"name\": \"negative\", \"seed\": -5, \"layers\": [] }");

        PresetLoadResult load = fixture.Service.Load(folder);

        Assert.NotNull(load.Manifest);
        Assert.Equal(-5, load.Manifest!.Seed);
        Assert.DoesNotContain(load.Diagnostics, d => d.Severity == PresetSeverity.Error);
    }

    [Fact]
    public void ParentEscape_IsRejected()
    {
        using var fixture = new PresetFixture();
        File.WriteAllText(Path.Combine(fixture.PresetsRoot, "outside.cubic"), "функция f(чанк):\n    вернуть\n");
        string folder = fixture.WritePreset("escape", "{ \"schemaVersion\": 2, \"id\": \"escape\", \"name\": \"Побег\", \"layers\": [ \"layers/01-слой\" ] }", withScript: false);
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой"));
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"l\", \"name\": \"L\", \"steps\": [ "
            + "{ \"id\": \"n\", \"script\": \"../outside.cubic\" } ] }");

        PresetEntry entry = Assert.Single(new PresetCatalog(new[] { fixture.PresetsRoot }).Entries);

        Assert.Contains(entry.Diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid);
        Assert.True(entry.IsBroken);
    }

    [Fact]
    public void AbsolutePath_IsRejected()
    {
        using var fixture = new PresetFixture();
        string absolute = Path.Combine(fixture.PresetsRoot, "absolute.cubic");
        File.WriteAllText(absolute, "функция f(чанк):\n    вернуть\n");
        string folder = fixture.WritePreset("absolute", "{ \"schemaVersion\": 2, \"id\": \"absolute\", \"name\": \"Абсолютный\", \"layers\": [ \"layers/01-слой\" ] }", withScript: false);
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой"));
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"l\", \"name\": \"L\", \"steps\": [ "
            + "{ \"id\": \"n\", \"script\": \"" + absolute.Replace("\\", "\\\\") + "\" } ] }");

        PresetEntry entry = Assert.Single(new PresetCatalog(new[] { fixture.PresetsRoot }).Entries);

        Assert.Contains(entry.Diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid);
    }

    [Fact]
    public void SymlinkedFileOutside_IsRejected()
    {
        using var fixture = new PresetFixture();
        string preset = fixture.WritePreset("link",
            "{ \"schemaVersion\": 2, \"id\": \"link\", \"name\": \"Link\", \"layers\": [ \"layers/01-слой\" ] }",
            withScript: false);
        string outside = Path.Combine(fixture.Root.Root, "outside.cubic");
        File.WriteAllText(outside, "функция f(чанк):\n    вернуть\n");
        Directory.CreateDirectory(Path.Combine(preset, "layers", "01-слой", "scripts"));
        File.WriteAllText(Path.Combine(preset, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"l\", \"name\": \"L\", \"steps\": [ "
            + "{ \"id\": \"n\", \"script\": \"scripts/link.cubic\" } ] }");
        try
        {
            File.CreateSymbolicLink(Path.Combine(preset, "layers", "01-слой", "scripts", "link.cubic"), outside);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return; // no symlink support
        }

        PresetEntry entry = Assert.Single(new PresetCatalog(new[] { fixture.PresetsRoot }).Entries);

        Assert.Contains(entry.Diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid);
    }

    [Fact]
    public void SymlinkedFolderOutside_IsSkippedWithDiagnostic()
    {
        using var fixture = new PresetFixture();
        string outside = Path.Combine(fixture.Root.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, PresetJson.FileName), PresetTestData.Manifest("outside"));
        string link = Path.Combine(fixture.PresetsRoot, "link");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return; // no symlink support
        }

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        Assert.Empty(catalog.Entries);
        Assert.Contains(catalog.Diagnostics, d => d.Code == PresetDiagnosticCodes.PathInvalid
                                                 && d.Message.Contains("Симлинк", StringComparison.Ordinal));
    }

    [Fact]
    public void HiddenServiceFolders_AreSkipped()
    {
        using var fixture = new PresetFixture();
        fixture.WritePreset(".draft", PresetTestData.Manifest("draft"));
        fixture.WritePreset(".trash", PresetTestData.Manifest("trash"));
        fixture.WritePreset("visible", PresetTestData.Manifest("visible"));

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        Assert.Equal(new[] { "visible" }, catalog.Entries.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void Entries_AreOrderedByIdOrdinal()
    {
        using var fixture = new PresetFixture();
        fixture.WritePreset("z-folder", PresetTestData.Manifest("z"));
        fixture.WritePreset("a-folder", PresetTestData.Manifest("a"));
        fixture.WritePreset("m-folder", PresetTestData.Manifest("m"));

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        Assert.Equal(new[] { "a", "m", "z" }, catalog.Entries.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void NullCollections_DoNotBreakTheScan()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "manual");
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой", "scripts"));
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", "layer.json"),
            "{ \"schemaVersion\": 1, \"id\": \"l\", \"name\": \"L\", \"steps\": null }");
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"manual\", \"name\": \"Ручной\", \"tags\": null, "
            + "\"layers\": [ \"layers/01-слой\" ], \"run\": null }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", "scripts", "г.cubic"),
            PresetTestData.GeneratorScript);

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        PresetEntry entry = Assert.Single(catalog.Entries);
        Assert.Equal("manual", entry.Id);
        Assert.False(entry.IsBroken);
        PresetLoadResult load = catalog.Load(entry);
        Assert.NotNull(load.Manifest);
        Assert.Empty(load.Manifest!.Tags);
        Assert.NotNull(load.Manifest.Run);
        Assert.NotNull(load.Layers[0].Layer);
    }

    [Fact]
    public void FiveHundredEntries_AreIndexed()
    {
        using var fixture = new PresetFixture();
        for (int i = 0; i < 500; i++)
        {
            string id = "p" + i.ToString("000", System.Globalization.CultureInfo.InvariantCulture);
            fixture.WritePreset(id, PresetTestData.Manifest(id, id, ""), withScript: false);
        }

        var catalog = new PresetCatalog(new[] { fixture.PresetsRoot });

        Assert.Equal(500, catalog.Entries.Count);
        Assert.Equal("p000", catalog.Entries[0].Id);
        Assert.Equal("p499", catalog.Entries[^1].Id);
        Assert.All(catalog.Entries, e => Assert.False(e.IsBroken));
    }
}
