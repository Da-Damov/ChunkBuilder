namespace ChunkBuilder.Services;

/// <summary>
/// Приватные каталоги UI: SAF-импорт и черновики шаблонов. Core работает с обычным
/// локальным путём; UI только создаёт место для копирования файлов/распаковки потока.
/// </summary>
public static class WorldWorkspace
{
    public static string CreateImportRoot(string label)
        => CreateRoot("WorldImports", label);

    /// <summary>Черновик шаблона: оригинал из Template/ остаётся нетронутым.</summary>
    public static string CreateTemplateDraftRoot(string label)
        => CreateRoot("TemplateDrafts", label);

    /// <summary>Приватная копия папки/файла скриптов на Android, где SAF не даёт локальный путь.</summary>
    public static string CreateScriptsRoot(string label)
        => CreateRoot("Scripts", label);

    /// <summary>Промежуточный каталог импорта пресета/архива, когда SAF не даёт локальный путь.</summary>
    public static string CreatePresetImportRoot(string label)
        => CreateRoot("PresetImports", label);

    static string CreateRoot(string category, string label)
    {
        string safe = Path.GetFileName((label ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(safe) || safe is "." or "..")
            safe = "world";

        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ChunkBuilder", category,
            safe + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        return root;
    }
}
