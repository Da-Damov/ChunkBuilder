using ChunkBuilder.Scripting;

namespace ChunkBuilder.Services;

/// <summary>
/// Единственная точка создания сервисов для UI. Бизнес-логика не дублируется:
/// ViewModel'ы работают только с публичными контрактами.
/// </summary>
public sealed class AppServices
{
    public AppServices()
    {
        ConfigPaths = ConfigPaths.FromEnvironment();
        Settings = new SettingsService(ConfigPaths);
        Theme = new ThemeService(ConfigPaths);
        UiPreferences = new UiPreferencesService(ConfigPaths);
        string? configuredRoot = Settings.GetCurrent().BackupRoot;
        DataPaths = string.IsNullOrWhiteSpace(configuredRoot)
            ? DataPaths.FromEnvironment()
            : new DataPaths(configuredRoot);

        RecentWorlds = new RecentWorldsService(ConfigPaths, Settings);

        // На Android встроенные Presets/Template лежат в assets и распаковываются хостом
        // в приватный каталог; он передаёт корень через CHUNK_BUILDER_BUNDLED_ROOT.
        string? bundledRoot = Environment.GetEnvironmentVariable("CHUNK_BUILDER_BUNDLED_ROOT");
        Templates = string.IsNullOrWhiteSpace(bundledRoot)
            ? new WorldTemplatesService(ConfigPaths, Settings)
            : new WorldTemplatesService(new[]
            {
                Path.Combine(bundledRoot, WorldTemplatesService.CatalogFolderName),
                Path.Combine(DataPaths.FromEnvironment().Root, WorldTemplatesService.CatalogFolderName)
            }, Settings);

        // Пресеты генерации живут в каталоге данных и не переезжают вместе с папкой бэкапов
        // (generation-presets/preset-format.md §2). CHUNK_BUILDER_PRESETS переопределяет
        // встроенный корень для разработки и тестов.
        string? builtInPresets = Environment.GetEnvironmentVariable("CHUNK_BUILDER_PRESETS");
        if (string.IsNullOrWhiteSpace(builtInPresets) && !string.IsNullOrWhiteSpace(bundledRoot))
            builtInPresets = Path.Combine(bundledRoot, "Presets");
        PresetPaths = PresetPaths.FromEnvironment(builtInPresets);
        Presets = new PresetCatalog(PresetPaths.Roots);
        PresetService = new PresetService(PresetPaths);
        PresetWorkspace = new PresetWorkspace(PresetPaths, PresetService);

        ApplyDataPaths();
        DataPaths.EnsureCreated();
        ConfigPaths.EnsureCreated();
        DataPaths.CleanupStaleTemp();
    }

    public ConfigPaths ConfigPaths { get; }
    public SettingsService Settings { get; }
    /// <summary>Тема — UI-настройка, хранится отдельно от settings.json.</summary>
    public ThemeService Theme { get; }
    /// <summary>Размеры иконок/шрифтов UI, хранятся отдельно от Core Settings.</summary>
    public UiPreferencesService UiPreferences { get; }
    public RecentWorldsService RecentWorlds { get; }
    public WorldTemplatesService Templates { get; }
    public DataPaths DataPaths { get; private set; }

    /// <summary>Корни, каталог и сервис редактирования пресетов генерации.</summary>
    public PresetPaths PresetPaths { get; }
    public PresetCatalog Presets { get; }
    public PresetService PresetService { get; }
    public PresetWorkspace PresetWorkspace { get; }

    public BackupService Backups { get; private set; } = null!;
    public RestoreService Restore { get; private set; } = null!;
    public OperationRunner Runner { get; private set; } = null!;
    public WorldMetaService Meta { get; private set; } = null!;
    public WorldRenameService WorldRename { get; private set; } = null!;
    public WorldTemplateCopyService TemplateCopy { get; private set; } = null!;

    /// <summary>Пересоздаёт сервисы данных после смены папки бэкапов в настройках.</summary>
    public void UseBackupRoot(string? root)
    {
        Settings.Update(s => s.BackupRoot = string.IsNullOrWhiteSpace(root) ? null : root.Trim());
        DataPaths = string.IsNullOrWhiteSpace(root) ? DataPaths.FromEnvironment() : new DataPaths(root.Trim());
        ApplyDataPaths();
        DataPaths.EnsureCreated();
    }

    public void ReloadSettings()
    {
        Settings.Reload();
        UseBackupRoot(Settings.GetCurrent().BackupRoot);
    }

    private void ApplyDataPaths()
    {
        Backups = new BackupService(DataPaths);
        Restore = new RestoreService(DataPaths);
        Runner = new OperationRunner(DataPaths);
        Meta = new WorldMetaService(DataPaths);
        WorldRename = new WorldRenameService(DataPaths, RecentWorlds, Settings);
        TemplateCopy = new WorldTemplateCopyService(Templates, DataPaths);
    }
}
