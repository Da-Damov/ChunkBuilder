namespace ChunkBuilder.Services;

/// <summary>
/// Приватный каталог для миров, импортированных через Android SAF. Core работает с обычным
/// локальным путём; UI только создаёт место для копирования файлов/распаковки потока.
/// </summary>
public static class WorldWorkspace
{
    public static string CreateImportRoot(string label)
    {
        string safe = Path.GetFileName((label ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(safe) || safe is "." or "..")
            safe = "world";

        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ChunkBuilder", "WorldImports",
            safe + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        return root;
    }
}
