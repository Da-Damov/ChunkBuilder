namespace ChunkBuilder;

/// <summary>
/// A throwaway world folder for headless checks. Lives under /tmp/opencode when available,
/// otherwise the OS temp directory, and is deleted on Dispose.
/// </summary>
public sealed class TestWorld : IDisposable
{
    public string Root { get; }

    TestWorld(string root)
    {
        Root = root;
    }

    public static TestWorld Create(string label, string? seed = "selftest")
    {
        string baseDir = Directory.Exists("/tmp/opencode") ? "/tmp/opencode" : Path.GetTempPath();
        string root = Path.Combine(baseDir, "ChunkBuilder-" + label + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        if (seed != null)
            File.WriteAllText(Path.Combine(root, "seed.txt"), seed);
        return new TestWorld(root);
    }

    public string ChunkPath(int cx, int cy, int cz) => ChunkFiles.ChunkPath(Root, cx, cy, cz);

    public void Dispose()
    {
        if (Directory.Exists(Root))
            Directory.Delete(Root, true);
    }
}
