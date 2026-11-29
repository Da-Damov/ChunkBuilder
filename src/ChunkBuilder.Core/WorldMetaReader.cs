using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>Values shown by UI/CLI. Warnings and invalid fields use file names as keys.</summary>
public sealed record WorldMetaInfo(
    string WorldPath,
    string Version,
    string Mode,
    string Seed,
    float Time,
    int SpawnWorldX,
    int SpawnWorldY,
    int SpawnWorldZ,
    int Beds,
    int Plants,
    List<string> Warnings,
    List<string> InvalidFields);

/// <summary>One meta file as read from disk: path, size, decoded value and validity.</summary>
public sealed record WorldMetaFileState(
    string Field,
    string Path,
    long Size,
    bool Exists,
    bool Valid,
    bool InvalidSize,
    string? Value,
    string? Error);

public sealed record WorldMetaReadResult(WorldMetaInfo Info, IReadOnlyList<WorldMetaFileState> Files)
{
    public WorldMetaFileState? File(string field)
        => Files.FirstOrDefault(f => string.Equals(f.Field, field, StringComparison.Ordinal));
}

public static class WorldMetaNames
{
    public const string Version = "version";
    public const string Mode = "mode";
    public const string Seed = "seed.txt";
    public const string Time = "time.dat";
    public const string Spawn = "last.pos";
    public const string Beds = "beds";
    public const string Plants = "Plants";

    public static readonly string[] All = { Version, Mode, Seed, Time, Spawn, Beds, Plants };

    public static bool IsMetaFile(string name)
        => All.Contains(name, StringComparer.Ordinal);
}

/// <summary>
/// Read-only meta reader. Never looks outside the given world folder and never writes files.
/// Text files are reported verbatim (BOM/newlines are warnings, not silent fixes).
/// Binary files with an unexpected size are reported in InvalidFields, except Plants:
/// that file is never validated and is decoded only when it is exactly four bytes.
/// </summary>
public static class WorldMetaReader
{
    public const string DefaultVersion = "2";
    public const float DefaultTime = 0.5f;
    public const int SpawnSize = 12;
    public const int BinarySize = 4;

    public static readonly string[] AllowedModes = { "Story", "Survival", "Hardcore", "Exploring" };

    static readonly UTF8Encoding StrictUtf8 = new(false, true);
    static readonly UTF8Encoding LenientUtf8 = new(false);

    public static bool IsValidMode(string? mode)
        => mode != null && AllowedModes.Contains(mode, StringComparer.Ordinal);

    public static int? ExpectedSize(string field) => field switch
    {
        WorldMetaNames.Time or WorldMetaNames.Beds or WorldMetaNames.Plants => BinarySize,
        WorldMetaNames.Spawn => SpawnSize,
        _ => null
    };

    public static WorldMetaInfo ReadInfo(string worldRoot) => Read(worldRoot).Info;

    public static WorldMetaReadResult Read(string worldRoot)
    {
        if (string.IsNullOrWhiteSpace(worldRoot))
            throw new ArgumentException("Пустой путь мира.", nameof(worldRoot));

        string root = WorldPaths.NormalizeWorld(worldRoot);
        var warnings = new List<string>();
        var invalid = new List<string>();
        var files = new List<WorldMetaFileState>();

        foreach (string name in WorldMetaNames.All)
        {
            string path = Path.Combine(root, name);
            if (!File.Exists(path))
            {
                files.Add(new WorldMetaFileState(name, path, 0, false, false, false, null, "отсутствует"));
                if (name != WorldMetaNames.Plants)
                {
                    warnings.Add(name == WorldMetaNames.Seed
                        ? "Нет seed.txt: похоже, это не папка мира."
                        : "Нет " + name + ": используется значение по умолчанию.");
                }
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files.Add(new WorldMetaFileState(name, path, 0, true, false, false, null, ex.Message));
                warnings.Add("Не удалось прочитать " + name + ": " + ex.Message);
                continue;
            }

            int? expected = ExpectedSize(name);
            bool valid = name == WorldMetaNames.Plants || expected == null || bytes.Length == expected.Value;
            string? value;
            if (!valid)
            {
                invalid.Add(name);
                warnings.Add("Неизвестный размер " + name + ": " + bytes.Length.ToString(CultureInfo.InvariantCulture)
                             + " байт, ожидалось " + expected!.Value.ToString(CultureInfo.InvariantCulture) + ".");
                value = bytes.Length.ToString(CultureInfo.InvariantCulture);
            }
            else if (name is WorldMetaNames.Version or WorldMetaNames.Mode or WorldMetaNames.Seed)
            {
                value = DecodeText(bytes, name, warnings);
            }
            else if (name == WorldMetaNames.Time)
            {
                float time = ReadSingle(bytes);
                value = float.IsFinite(time)
                    ? time.ToString("R", CultureInfo.InvariantCulture)
                    : "NaN";
            }
            else if (name == WorldMetaNames.Spawn)
            {
                value = string.Join(", ", ReadWorldSpawn(bytes, warnings).Select(v => v.ToString(CultureInfo.InvariantCulture)));
            }
            else if (name == WorldMetaNames.Plants)
            {
                value = bytes.Length == BinarySize
                    ? BinaryPrimitives.ReadInt32LittleEndian(bytes).ToString(CultureInfo.InvariantCulture)
                    : null;
            }
            else
            {
                value = BinaryPrimitives.ReadInt32LittleEndian(bytes).ToString(CultureInfo.InvariantCulture);
            }

            files.Add(new WorldMetaFileState(name, path, bytes.Length, true, valid, !valid && expected != null, value,
                valid ? null : "неизвестный размер"));
        }

        string version = Text(files, WorldMetaNames.Version) ?? "";
        string mode = Text(files, WorldMetaNames.Mode) ?? "";
        string seed = Text(files, WorldMetaNames.Seed) ?? "";
        if (version != DefaultVersion || HasTextArtifact(files, WorldMetaNames.Version))
            warnings.Add("version: ожидается \"2\" без BOM и перевода строки.");
        if (!IsValidMode(mode))
            warnings.Add("mode: ожидается Story | Survival | Hardcore | Exploring.");

        float timeValue = DefaultTime;
        WorldMetaFileState? timeState = Find(files,WorldMetaNames.Time);
        if (timeState is { Exists: true, Valid: true })
        {
            float parsed = ReadSingle(File.ReadAllBytes(timeState.Path));
            if (float.IsFinite(parsed))
                timeValue = parsed;
            else
                warnings.Add("time.dat: нечисловое значение, используется 0.5.");
        }

        int[] spawn = { 0, 0, 0 };
        WorldMetaFileState? spawnState = Find(files,WorldMetaNames.Spawn);
        if (spawnState is { Exists: true, Valid: true })
            spawn = ReadWorldSpawn(File.ReadAllBytes(spawnState.Path), warnings);

        int beds = ReadInt(files, WorldMetaNames.Beds, warnings);
        int plants = ReadInt(files, WorldMetaNames.Plants, warnings);

        var info = new WorldMetaInfo(root, version, mode, seed, timeValue,
            spawn[0], spawn[1], spawn[2], beds, plants, warnings, invalid);
        return new WorldMetaReadResult(info, files);
    }

    static WorldMetaFileState? Find(IReadOnlyList<WorldMetaFileState> files, string field)
        => files.FirstOrDefault(f => string.Equals(f.Field, field, StringComparison.Ordinal));

    static string? Text(IReadOnlyList<WorldMetaFileState> files, string field)
        => Find(files, field) is { Exists: true, Valid: true } state ? state.Value : null;

    static bool HasTextArtifact(IReadOnlyList<WorldMetaFileState> files, string field)
    {
        WorldMetaFileState? state = Find(files,field);
        if (state is not { Exists: true, Valid: true })
            return false;
        byte[] bytes = File.ReadAllBytes(state.Path);
        return HasBom(bytes) || HasNewline(bytes);
    }

    static int ReadInt(IReadOnlyList<WorldMetaFileState> files, string field, List<string> warnings)
    {
        WorldMetaFileState? state = Find(files,field);
        if (state is not { Exists: true, Valid: true })
            return 0;
        try
        {
            byte[] bytes = File.ReadAllBytes(state.Path);
            // Plants has no size check: only a four-byte file yields a value.
            return bytes.Length == BinarySize ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add(field + ": " + ex.Message);
            return 0;
        }
    }

    static string DecodeText(byte[] bytes, string name, List<string> warnings)
    {
        bool bom = HasBom(bytes);
        bool newline = HasNewline(bytes);
        if (bom)
            warnings.Add(name + ": найден BOM, ожидается UTF-8 без BOM.");
        if (newline)
            warnings.Add(name + ": найден перевод строки, ожидается текст без перевода строки.");

        try
        {
            string text = StrictUtf8.GetString(bytes);
            return bom && text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
        }
        catch (DecoderFallbackException)
        {
            warnings.Add(name + ": некорректная UTF-8, прочитано как есть.");
            return LenientUtf8.GetString(bytes);
        }
    }

    static bool HasBom(byte[] bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;

    static bool HasNewline(byte[] bytes)
        => bytes.Any(b => b == (byte)'\n' || b == (byte)'\r');

    static float ReadSingle(byte[] bytes)
        => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));

    /// <summary>last.pos holds world XYZ; HUD is (world X, world Z, world Y).</summary>
    static int[] ReadWorldSpawn(byte[] bytes, List<string> warnings)
    {
        var result = new int[3];
        for (int i = 0; i < 3; i++)
        {
            float value = BitConverter.Int32BitsToSingle(
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * 4, 4)));
            result[i] = ToBlockCoordinate(value, WorldMetaNames.Spawn, warnings);
        }

        return result;
    }

    static int ToBlockCoordinate(float value, string name, List<string> warnings)
    {
        if (!float.IsFinite(value))
        {
            warnings.Add(name + ": координата нечисловая, используется 0.");
            return 0;
        }

        double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        if (rounded < int.MinValue || rounded > int.MaxValue)
        {
            warnings.Add(name + ": координата вне диапазона int, используется 0.");
            return 0;
        }

        return (int)rounded;
    }
}
