using System.Globalization;

namespace ChunkBuilder;

/// <summary>Collision policies: chunk replace by default, chest/sign skip by default.</summary>
public sealed class BsBuildConflictOptions
{
    public const string Replace = "replace";
    public const string Skip = "skip";
    public const string Ask = "ask";

    public string ChunkConflict { get; init; } = Replace;
    public string ChestConflict { get; init; } = Skip;

    /// <summary>Хранимая политика конфликтов: skip | replace | ask (значение settings.json / config).</summary>
    public static bool IsStoredPolicy(string? policy)
        => IsConcretePolicy(policy) || IsAskPolicy(policy);

    /// <summary>План-политика конкретной операции: skip | replace. Ask не является план-политикой.</summary>
    public static bool IsValid(string? policy)
        => IsConcretePolicy(policy);

    /// <summary>Хранимая политика «Спрашивать»: пользователь решает вместо фиксированной замены.</summary>
    public static bool IsAskPolicy(string? policy)
        => string.Equals(policy?.Trim(), Ask, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Stored → план-политика: ask резолвится в fallback (без согласия не перезаписываем — безопасный skip);
    /// неизвестное значение → fallback.
    /// </summary>
    public static string ResolveAsk(string? stored, string fallback)
    {
        if (IsAskPolicy(stored))
            return fallback;
        if (IsConcretePolicy(stored))
            return stored!.Trim().ToLowerInvariant();
        return fallback;
    }

    static bool IsConcretePolicy(string? policy)
        => string.Equals(policy?.Trim(), Replace, StringComparison.OrdinalIgnoreCase)
        || string.Equals(policy?.Trim(), Skip, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Turns an already validated .bsbuild into a read-only operation plan. Offsets are in chunks;
/// chest block coordinates are shifted by offset * 32. Names and regions are always recomputed
/// for the destination. Existing chunks are replaced by default, chests and Sign are skipped.
/// </summary>
public static class BsBuildImporter
{
    public static OperationPlan BuildPlan(string worldRoot, BsBuildArchive archive,
        int offsetCx = 0, int offsetCy = 0, int offsetCz = 0,
        BsBuildConflictOptions? conflicts = null)
    {
        var plan = new OperationPlan
        {
            Type = OperationType.Import,
            WorldPath = worldRoot,
            NeedsBackup = true,
            Description = "Импорт .bsbuild со смещением " + offsetCx + "," + offsetCy + "," + offsetCz
        };

        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
        if (archive == null)
        {
            plan.Errors.Add("Архив не прошел валидацию.");
            return plan;
        }

        plan.Warnings.AddRange(archive.Warnings);

        string chunkPolicy = conflicts is null
            ? BsBuildConflictOptions.Replace
            : BsBuildConflictOptions.ResolveAsk(conflicts.ChunkConflict, BsBuildConflictOptions.Skip);
        string chestPolicy = conflicts is null
            ? BsBuildConflictOptions.Skip
            : BsBuildConflictOptions.ResolveAsk(conflicts.ChestConflict, BsBuildConflictOptions.Skip);
        if (conflicts is not null)
        {
            if (!BsBuildConflictOptions.IsStoredPolicy(conflicts.ChunkConflict))
                plan.Errors.Add("Неизвестная политика конфликта чанков: " + conflicts.ChunkConflict + ".");
            if (!BsBuildConflictOptions.IsStoredPolicy(conflicts.ChestConflict))
                plan.Errors.Add("Неизвестная политика конфликта сундуков: " + conflicts.ChestConflict + ".");
        }

        var destinations = new HashSet<string>(StringComparer.Ordinal);
        long shiftX = (long)offsetCx * ChunkFiles.Size;
        long shiftY = (long)offsetCy * ChunkFiles.Size;
        long shiftZ = (long)offsetCz * ChunkFiles.Size;

        foreach (BsBuildArchiveFile file in archive.Files)
        {
            if (file.Kind == "chunk")
            {
                if (!ChunkFiles.TryParseChunkName(Path.GetFileName(file.Path), out int sourceCx, out int sourceCy, out int sourceCz)
                    || !TryShift(sourceCx, offsetCx, out int cx)
                    || !TryShift(sourceCy, offsetCy, out int cy)
                    || !TryShift(sourceCz, offsetCz, out int cz))
                {
                    plan.Errors.Add("Смещение выводит чанк за пределы координат: " + file.Path + ".");
                    continue;
                }

                string relative = ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz);
                AddFile(plan, relative, file.Bytes, chunkPolicy, destinations);
            }
            else if (file.Kind == "chest")
            {
                if (!BsBuildWriter.TryParseChestName(file.Path, out int gx, out int gy, out int gz))
                {
                    plan.Errors.Add("Неверное имя сундука в архиве: " + file.Path + ".");
                    continue;
                }

                long nx = gx + shiftX;
                long ny = gy + shiftY;
                long nz = gz + shiftZ;
                if (nx < int.MinValue || nx > int.MaxValue || ny < int.MinValue || ny > int.MaxValue
                    || nz < int.MinValue || nz > int.MaxValue)
                {
                    plan.Errors.Add("Смещение выводит сундук за пределы координат: " + file.Path + ".");
                    continue;
                }

                int dx = (int)nx;
                int dy = (int)ny;
                int dz = (int)nz;
                string relative = ChunkFiles.RegionName(ChunkFiles.ChunkIndex(dx), ChunkFiles.ChunkIndex(dy), ChunkFiles.ChunkIndex(dz))
                                  + "/" + dx.ToString(CultureInfo.InvariantCulture) + "_"
                                  + dy.ToString(CultureInfo.InvariantCulture) + "_"
                                  + dz.ToString(CultureInfo.InvariantCulture) + ".chest";
                AddFile(plan, relative, file.Bytes, chestPolicy, destinations);
            }
            else if (file.Kind == "sign")
            {
                // Prefer signs.json when present: it supports offset/dedup/gate.
                if (archive.HasSignsJson)
                {
                    plan.Files.Add(new OperationFile("Sign", PlanAction.Skip));
                    plan.Warnings.Add("Sign пропущен: используется signs.json.");
                    continue;
                }

                bool exists = File.Exists(Path.Combine(worldRoot, "Sign"));
                if (exists)
                {
                    plan.Files.Add(new OperationFile("Sign", PlanAction.Skip));
                    plan.Warnings.Add("Sign уже есть в целевом мире, пропущен: исходный файл не изменён.");
                }
                else if (offsetCx != 0 || offsetCy != 0 || offsetCz != 0)
                {
                    plan.Files.Add(new OperationFile("Sign", PlanAction.Skip));
                    plan.Warnings.Add("Sign пропущен: смещение требует signs.json, а его нет в архиве.");
                }
                else
                {
                    byte[] bytes = file.Bytes;
                    plan.Files.Add(new OperationFile("Sign", PlanAction.Create, () => bytes));
                }
            }
            else if (file.Kind == "signs")
            {
                AddSignsPlan(plan, worldRoot, archive, file.Bytes, shiftX, shiftY, shiftZ);
            }
        }

        plan.ChunkCount = archive.ChunkCount;
        long originX = (long)archive.Manifest.Origin.Cx + offsetCx;
        long originY = (long)archive.Manifest.Origin.Cy + offsetCy;
        long originZ = (long)archive.Manifest.Origin.Cz + offsetCz;
        long endX = originX + archive.Manifest.Size.X - 1;
        long endY = originY + archive.Manifest.Size.Y - 1;
        long endZ = originZ + archive.Manifest.Size.Z - 1;
        if (Fits(originX) && Fits(originY) && Fits(originZ) && Fits(endX) && Fits(endY) && Fits(endZ))
        {
            plan.Span = new ChunkSpan((int)originX, (int)originY, (int)originZ, (int)endX, (int)endY, (int)endZ);
        }

        return plan;
    }

    static void AddSignsPlan(OperationPlan plan, string worldRoot, BsBuildArchive archive, byte[] signsJsonBytes,
        long shiftX, long shiftY, long shiftZ)
    {
        // Raw Sign is kept as backup in archive; signs.json carries editable entries.
        // If raw Sign was already planned/skipped above, signs.json still drives the merge.

        List<SignEntry>? incoming = SignJson.TryDeserialize(signsJsonBytes, out string? jsonError);
        if (incoming == null)
        {
            plan.Errors.Add(jsonError ?? "signs.json повреждён.");
            return;
        }

        var shifted = new List<SignEntry>(incoming.Count);
        foreach (SignEntry e in incoming)
        {
            long nx = e.X + shiftX;
            long ny = e.Y + shiftY;
            long nz = e.Z + shiftZ;
            if (!Fits(nx) || !Fits(ny) || !Fits(nz))
            {
                plan.Errors.Add("Смещение выводит табличку за пределы координат: " + e.X + "," + e.Y + "," + e.Z);
                continue;
            }
            shifted.Add(new SignEntry((int)nx, (int)ny, (int)nz, e.Text));
        }

        if (plan.Errors.Count > 0)
            return;

        string signPath = SignFile.SignPath(worldRoot);
        bool exists = File.Exists(signPath);
        List<SignEntry> targetSigns = new();
        if (exists)
        {
            SignReadResult read = SignFile.ReadFile(signPath);
            if (!read.CanRewrite)
            {
                plan.Files.Add(new OperationFile("Sign", PlanAction.Skip));
                plan.Warnings.Add("Sign в целевом мире не проходит round-trip gate, signs.json не применён: "
                                  + (read.FirstDiff == null
                                      ? (read.Error ?? "ошибка")
                                      : "offset=" + read.FirstDiff.Offset + " expected=" + read.FirstDiff.Expected
                                        + " actual=" + read.FirstDiff.Actual + " windowHex=" + read.FirstDiff.WindowHex));
                return;
            }
            targetSigns = read.Signs;
        }

        var byCoord = new Dictionary<(int, int, int), SignEntry>();
        foreach (SignEntry e in targetSigns)
            byCoord[(e.X, e.Y, e.Z)] = e;

        bool changed = false;
        foreach (SignEntry e in shifted)
        {
            var key = (e.X, e.Y, e.Z);
            if (byCoord.TryGetValue(key, out SignEntry existing))
            {
                // Default collision policy for signs: skip.
                if (string.Equals(existing.Text, e.Text, StringComparison.Ordinal))
                    continue;
                plan.Warnings.Add("Sign коллизия, пропущено: " + e.X + "," + e.Y + "," + e.Z);
                continue;
            }
            byCoord[key] = e;
            changed = true;
        }

        if (!changed && exists)
        {
            if (!plan.Files.Any(f => f.RelativePath == "Sign"))
                plan.Files.Add(new OperationFile("Sign", PlanAction.Skip));
            return;
        }

        List<SignEntry> merged = byCoord.Values
            .OrderBy(e => e.X).ThenBy(e => e.Y).ThenBy(e => e.Z).ThenBy(e => e.Text, StringComparer.Ordinal)
            .ToList();
        byte[] built = SignFile.Build(merged);
        PlanAction action = exists ? PlanAction.Overwrite : PlanAction.Create;
        int signIndex = plan.Files.FindIndex(f => f.RelativePath == "Sign");
        var signFile = new OperationFile("Sign", action, () => built);
        if (signIndex >= 0)
            plan.Files[signIndex] = signFile;
        else
            plan.Files.Add(signFile);
    }

    static bool Fits(long value) => value >= int.MinValue && value <= int.MaxValue;

    static bool TryShift(int value, int offset, out int result)
    {
        long shifted = (long)value + offset;
        result = 0;
        if (shifted < int.MinValue || shifted > int.MaxValue)
            return false;
        result = (int)shifted;
        return true;
    }

    static void AddFile(OperationPlan plan, string relative, byte[] bytes, string policy, HashSet<string> destinations)
    {
        string? safe = WorldPaths.NormalizeRelative(relative);
        if (safe == null)
        {
            plan.Errors.Add("Недопустимый путь назначения: " + relative + ".");
            return;
        }

        if (!destinations.Add(safe))
        {
            plan.Errors.Add("Два файла архива дают один путь назначения: " + safe + ".");
            return;
        }

        bool exists = File.Exists(WorldPaths.ToLocal(plan.WorldPath, safe));
        bool replace = string.Equals(policy, "replace", StringComparison.OrdinalIgnoreCase);
        PlanAction action;
        if (!exists)
            action = PlanAction.Create;
        else if (replace)
            action = PlanAction.Overwrite;
        else
        {
            action = PlanAction.Skip;
            plan.Warnings.Add(safe + ": уже существует, пропущен (" + policy + ").");
        }

        plan.Files.Add(new OperationFile(safe, action, action == PlanAction.Skip ? null : () => bytes));
    }
}
