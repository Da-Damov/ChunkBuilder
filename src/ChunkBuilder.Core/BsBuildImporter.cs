using System.Globalization;

namespace ChunkBuilder;

/// <summary>Collision policies: chunk replace by default, chest/sign skip by default.</summary>
public sealed class BsBuildConflictOptions
{
    public string ChunkConflict { get; init; } = "replace";
    public string ChestConflict { get; init; } = "skip";

    public static bool IsValid(string? policy)
        => string.Equals(policy, "replace", StringComparison.OrdinalIgnoreCase)
           || string.Equals(policy, "skip", StringComparison.OrdinalIgnoreCase);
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

        string chunkPolicy = conflicts?.ChunkConflict ?? "replace";
        string chestPolicy = conflicts?.ChestConflict ?? "skip";
        if (!BsBuildConflictOptions.IsValid(chunkPolicy))
            plan.Errors.Add("Неизвестная политика конфликта чанков: " + chunkPolicy + ".");
        if (!BsBuildConflictOptions.IsValid(chestPolicy))
            plan.Errors.Add("Неизвестная политика конфликта сундуков: " + chestPolicy + ".");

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
                bool exists = File.Exists(Path.Combine(worldRoot, "Sign"));
                if (exists)
                {
                    plan.Files.Add(new OperationFile("Sign", PlanAction.Skip));
                    plan.Warnings.Add("Sign уже есть в целевом мире, пропущен: исходный файл не изменён.");
                }
                else
                {
                    byte[] bytes = file.Bytes;
                    plan.Files.Add(new OperationFile("Sign", PlanAction.Create, () => bytes));
                }
            }
            else if (file.Kind == "signs")
            {
                plan.Files.Add(new OperationFile("signs.json", PlanAction.Skip));
                plan.Warnings.Add("signs.json пропущен: таблички обрабатываются отдельной операцией.");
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
