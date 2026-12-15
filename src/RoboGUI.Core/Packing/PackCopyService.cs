using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text.Json;
using RoboGUI.Core.Models;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Robocopy;

namespace RoboGUI.Core.Packing;

/// <summary>打包清单（作为 TAR 的最后一个条目写入，解包时校验哈希、恢复时间戳与属性）。</summary>
public sealed class PackManifest
{
    public string SourceRoot { get; set; } = string.Empty;

    public string DestRoot { get; set; } = string.Empty;

    public long CreatedUtcTicks { get; set; }

    public List<PackEntry> Entries { get; set; } = [];
}

public sealed class PackEntry
{
    /// <summary>TAR 内的相对路径（正斜杠）。</summary>
    public string TarName { get; set; } = string.Empty;

    public long Length { get; set; }

    public long LastWriteUtcTicks { get; set; }

    public int Attributes { get; set; }

    public string Sha256 { get; set; } = string.Empty;
}

public sealed record PackUnitResult(
    bool FellBackToDirect,
    bool Cancelled,
    string? Error,
    long CopiedFiles,
    long CopiedBytes,
    int SkippedFiles,
    int FailedFiles,
    int CleanedFiles,
    string? FallbackReason);

/// <summary>
/// 小文件打包通道：用 PAX TAR 单流写入目标临时目录，再在目标端解包、逐文件校验 SHA-256、
/// 恢复时间戳与属性，最后删除临时包。只处理普通文件，遇到 ADS/加密/稀疏/链接时整个单元回退 robocopy。
/// </summary>
public sealed class PackCopyService
{
    public const string ManifestEntryName = ".robogui-manifest.json";
    public const string StagingPrefix = ".robogui-staging-";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record SourceFile(string SourcePath, string TarName, long Length, DateTime LastWriteTimeUtc, FileAttributes Attributes);

    public Task<PackUnitResult> CopyAsync(
        CopyUnit unit,
        Action<long>? onPackedBytes,
        Action<ReportItem>? onItem,
        Action<string>? onLog,
        CancellationToken cancellationToken)
        => Task.Run(() => Copy(unit, onPackedBytes, onItem, onLog, cancellationToken), CancellationToken.None);

    private static PackUnitResult Copy(
        CopyUnit unit,
        Action<long>? onPackedBytes,
        Action<ReportItem>? onItem,
        Action<string>? onLog,
        CancellationToken ct)
    {
        var destRoot = unit.DestRoot;
        var candidates = new List<SourceFile>();
        var directories = new List<string>();
        string? fallbackReason = null;

        try
        {
            CollectFiles(unit, candidates, directories, ref fallbackReason, ct);
            if (fallbackReason is not null)
            {
                return new PackUnitResult(true, false, null, 0, 0, 0, 0, 0, fallbackReason);
            }

            // 增量跳过：目标已存在且大小、修改时间都一致的文件不再传输
            var toPack = new List<SourceFile>();
            var skipped = 0;
            foreach (var file in candidates)
            {
                var dest = DestPath(destRoot, file.TarName);
                try
                {
                    var info = new FileInfo(dest);
                    if (info.Exists && info.Length == file.Length && info.LastWriteTimeUtc == file.LastWriteTimeUtc)
                    {
                        skipped++;
                        onItem?.Invoke(new ReportItem(CopyItemKind.Same, file.Length, ToSourcePath(unit.SourceRoot, file.TarName), unit.Name));
                        continue;
                    }
                }
                catch (Exception)
                {
                    // 读不到目标信息就当作需要传输
                }

                toPack.Add(file);
            }

            if (toPack.Count == 0)
            {
                onLog?.Invoke($"[打包] {unit.Name}: 全部 {skipped} 个文件已是最新，无需传输");
                return new PackUnitResult(false, false, null, 0, 0, skipped, 0, 0, null);
            }

            Directory.CreateDirectory(destRoot);
            var staging = Path.Combine(destRoot, StagingPrefix + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(staging);
            var tarPath = Path.Combine(staging, "pack.tar");
            var extractedPaths = new List<string>();

            try
            {
                onLog?.Invoke($"[打包] {unit.Name}: 待传 {toPack.Count} 个文件，跳过 {skipped} 个");

                var manifest = new PackManifest
                {
                    SourceRoot = unit.SourceRoot,
                    DestRoot = destRoot,
                    CreatedUtcTicks = DateTime.UtcNow.Ticks,
                };

                long packedBytes = 0;

                using (var tarStream = new FileStream(tarPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                using (var writer = new TarWriter(tarStream, TarEntryFormat.Pax, leaveOpen: true))
                {
                    // 目录条目（保留空目录结构）
                    foreach (var dir in directories)
                    {
                        ct.ThrowIfCancellationRequested();
                        writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, dir + "/")
                        {
                            ModificationTime = DateTimeOffset.UtcNow,
                        });
                    }

                    foreach (var file in toPack)
                    {
                        ct.ThrowIfCancellationRequested();

                        using var sourceStream = new FileStream(file.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                        using var hashing = new HashingReadStream(sourceStream);

                        var entry = new PaxTarEntry(TarEntryType.RegularFile, file.TarName)
                        {
                            ModificationTime = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero),
                            DataStream = hashing,
                        };

                        writer.WriteEntry(entry);
                        var hash = hashing.GetHashHex();

                        manifest.Entries.Add(new PackEntry
                        {
                            TarName = file.TarName,
                            Length = file.Length,
                            LastWriteUtcTicks = file.LastWriteTimeUtc.Ticks,
                            Attributes = (int)file.Attributes,
                            Sha256 = hash,
                        });

                        packedBytes += file.Length;
                        onPackedBytes?.Invoke(packedBytes);
                    }

                    var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions);
                    var manifestEntry = new PaxTarEntry(TarEntryType.RegularFile, ManifestEntryName)
                    {
                        ModificationTime = DateTimeOffset.UtcNow,
                        DataStream = new MemoryStream(manifestBytes),
                    };
                    writer.WriteEntry(manifestEntry);
                }

                // 解包到最终位置，同时计算解包后字节的哈希
                var extracted = new Dictionary<string, (string Hash, long Size)>(StringComparer.Ordinal);
                PackManifest? readManifest = null;

                using (var tarStream = new FileStream(tarPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
                using (var reader = new TarReader(tarStream))
                {
                    TarEntry? entry;
                    while ((entry = reader.GetNextEntry()) is not null)
                    {
                        ct.ThrowIfCancellationRequested();

                        if (entry.EntryType == TarEntryType.Directory)
                        {
                            var dirName = entry.Name.Replace('\\', '/').TrimEnd('/');
                            if (dirName.Length > 0)
                            {
                                var dirDest = DestPath(destRoot, dirName);
                                if (PathUtil.IsSameOrUnder(dirDest, destRoot))
                                {
                                    Directory.CreateDirectory(dirDest);
                                }
                            }

                            continue;
                        }

                        if (entry.EntryType != TarEntryType.RegularFile)
                        {
                            continue;
                        }

                        var name = entry.Name.Replace('\\', '/');

                        if (string.Equals(name, ManifestEntryName, StringComparison.Ordinal))
                        {
                            using var ms = new MemoryStream();
                            entry.DataStream?.CopyTo(ms);
                            readManifest = JsonSerializer.Deserialize<PackManifest>(ms.ToArray(), JsonOptions);
                            continue;
                        }

                        var dest = DestPath(destRoot, name);
                        if (!PathUtil.IsSameOrUnder(dest, destRoot) || string.Equals(dest, destRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException("归档条目路径越界: " + name);
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                        {
                            if (entry.DataStream is not null)
                            {
                                var buffer = new byte[1 << 16];
                                int read;
                                while ((read = entry.DataStream.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    hash.AppendData(buffer, 0, read);
                                    output.Write(buffer, 0, read);
                                }
                            }
                        }

                        extractedPaths.Add(dest);
                        extracted[name] = (Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), new FileInfo(dest).Length);
                    }
                }

                if (readManifest is null)
                {
                    throw new InvalidDataException("归档缺少清单");
                }

                long copiedFiles = 0;
                long copiedBytes = 0;
                var failed = 0;

                foreach (var item in readManifest.Entries)
                {
                    var dest = DestPath(destRoot, item.TarName);
                    var sourcePath = ToSourcePath(unit.SourceRoot, item.TarName);

                    if (!extracted.TryGetValue(item.TarName, out var actual)
                        || actual.Size != item.Length
                        || !string.Equals(actual.Hash, item.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        failed++;
                        onLog?.Invoke("[校验失败] " + sourcePath);
                        onItem?.Invoke(new ReportItem(CopyItemKind.Failed, item.Length, sourcePath, unit.Name));
                        TryDeleteFile(dest);
                        continue;
                    }

                    try
                    {
                        File.SetLastWriteTimeUtc(dest, new DateTime(item.LastWriteUtcTicks, DateTimeKind.Utc));
                        File.SetAttributes(dest, (FileAttributes)item.Attributes);
                    }
                    catch (Exception)
                    {
                        // 时间戳/属性恢复失败不影响数据正确性
                    }

                    copiedFiles++;
                    copiedBytes += item.Length;
                    onItem?.Invoke(new ReportItem(CopyItemKind.NewFile, item.Length, sourcePath, unit.Name));
                }

                return new PackUnitResult(false, false, failed > 0 ? $"{failed} 个文件校验失败" : null, copiedFiles, copiedBytes, skipped, failed, 0, null);
            }
            catch (OperationCanceledException)
            {
                var cleaned = 0;
                foreach (var path in extractedPaths)
                {
                    if (TryDeleteFile(path))
                    {
                        cleaned++;
                    }
                }

                onLog?.Invoke($"[清理] 打包传输已取消，已删除 {cleaned} 个未完成的解包文件");
                return new PackUnitResult(false, true, null, 0, 0, skipped, 0, cleaned, null);
            }
            finally
            {
                TryDeleteDirectory(staging);
            }
        }
        catch (OperationCanceledException)
        {
            return new PackUnitResult(false, true, null, 0, 0, 0, 0, 0, null);
        }
        catch (Exception ex)
        {
            return new PackUnitResult(false, false, ex.Message, 0, 0, 0, 0, 0, null);
        }
    }

    private static void CollectFiles(CopyUnit unit, List<SourceFile> files, List<string> directories, ref string? fallbackReason, CancellationToken ct)
    {
        var excludedDirs = new HashSet<string>(unit.ExcludedDirs, StringComparer.OrdinalIgnoreCase);
        var excludedFiles = new HashSet<string>(unit.ExcludedFiles, StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        stack.Push(unit.SourceRoot);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            if (excludedDirs.Contains(dir))
            {
                continue;
            }

            DirectoryInfo info;
            try
            {
                info = new DirectoryInfo(dir);
                if (!info.Exists)
                {
                    fallbackReason = "源目录不存在: " + dir;
                    return;
                }

                if (!string.Equals(dir, unit.SourceRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var relativeDir = PathUtil.RelativeTo(dir, unit.SourceRoot);
                    if (relativeDir.Length > 0)
                    {
                        directories.Add(relativeDir.Replace('\\', '/'));
                    }
                }

                foreach (var file in info.EnumerateFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    if (excludedFiles.Contains(file.FullName))
                    {
                        continue;
                    }

                    var support = PackSupportChecker.Check(file.FullName);
                    if (support != PackSupport.Packable)
                    {
                        fallbackReason = $"文件 {file.FullName} 不能打包（{PackSupportChecker.Describe(support)}）";
                        return;
                    }

                    var relative = PathUtil.RelativeTo(file.FullName, unit.SourceRoot);
                    files.Add(new SourceFile(file.FullName, relative.Replace('\\', '/'), file.Length, file.LastWriteTimeUtc, file.Attributes));
                }

                foreach (var sub in info.EnumerateDirectories())
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        fallbackReason = "目录包含联接点/符号链接: " + sub.FullName;
                        return;
                    }

                    stack.Push(sub.FullName);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                fallbackReason = "枚举源目录失败: " + ex.Message;
                return;
            }
        }
    }

    private static string DestPath(string destRoot, string tarName)
        => Path.Combine(destRoot, tarName.Replace('/', Path.DirectorySeparatorChar));

    private static string ToSourcePath(string sourceRoot, string tarName)
        => Path.Combine(sourceRoot, tarName.Replace('/', Path.DirectorySeparatorChar));

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                return true;
            }
        }
        catch (Exception)
        {
            // 忽略单个文件清理失败
        }

        return false;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
            // 忽略临时目录清理失败
        }
    }
}
