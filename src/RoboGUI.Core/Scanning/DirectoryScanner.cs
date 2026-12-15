using RoboGUI.Core.Models;

namespace RoboGUI.Core.Scanning;

public sealed class ScanOptions
{
    /// <summary>不深入联接点/符号链接（对应 robocopy /XJ），避免链接环与意外位置。</summary>
    public bool SkipReparsePoints { get; init; } = true;

    /// <summary>遇到无权限目录时是否继续。</summary>
    public bool IgnoreInaccessible { get; init; } = true;
}

/// <summary>目录树扫描器：一次遍历拿到每层的文件数、字节数与子目录结构（用于勾选统计，不必载入文件项）。</summary>
public sealed class DirectoryScanner
{
    public Task<DirNode> ScanAsync(string rootPath, ScanOptions? options = null, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var root = PathUtil.Normalize(rootPath);
        var opts = options ?? new ScanOptions();
        return Task.Run(() => ScanNode(new DirNode(root, PathUtil.SafeFolderName(root)), opts, progress, cancellationToken, new Counter()), cancellationToken);
    }

    /// <summary>载入某个目录的直属文件列表（最多 limit 项），返回该目录实际文件总数。</summary>
    public Task<int> LoadFilesAsync(DirNode node, int limit, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                AttributesToSkip = 0,
            };

            var entries = new List<FileItem>();
            var total = 0;

            try
            {
                var dir = new DirectoryInfo(node.FullPath);
                foreach (var file in dir.EnumerateFiles("*", options).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    total++;
                    if (entries.Count < limit)
                    {
                        entries.Add(new FileItem(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                node.SetError(ex.Message);
            }

            node.Files.Clear();
            foreach (var item in entries)
            {
                node.AttachFile(item);
            }

            node.MarkFilesLoaded();
            node.SetScanSummary(total, node.DirectBytes);
            return total;
        }, cancellationToken);
    }

    private sealed class Counter
    {
        public int Directories;
    }

    private static DirNode ScanNode(DirNode node, ScanOptions options, IProgress<int>? progress, CancellationToken ct, Counter counter)
    {
        ct.ThrowIfCancellationRequested();

        var enumeration = new EnumerationOptions
        {
            IgnoreInaccessible = options.IgnoreInaccessible,
            RecurseSubdirectories = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };

        int fileCount = 0;
        long bytes = 0;

        try
        {
            var dir = new DirectoryInfo(node.FullPath);
            if (!dir.Exists)
            {
                node.SetError("目录不存在");
                node.MarkChildrenLoaded();
                return node;
            }

            foreach (var file in dir.EnumerateFiles("*", enumeration))
            {
                ct.ThrowIfCancellationRequested();
                fileCount++;
                bytes += file.Length;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            node.SetError(ex.Message);
        }

        DirectoryInfo[] subDirs;
        try
        {
            subDirs = new DirectoryInfo(node.FullPath).GetDirectories("*", enumeration);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            node.SetError(ex.Message);
            subDirs = [];
        }

        node.MarkChildrenLoaded();
        node.SetScanSummary(fileCount, bytes);

        foreach (var sub in subDirs)
        {
            ct.ThrowIfCancellationRequested();

            if (options.SkipReparsePoints)
            {
                try
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }

            var child = new DirNode(sub.FullName, sub.Name, node);
            node.AttachChild(child);
            ScanNode(child, options, progress, ct, counter);

            counter.Directories++;
            if (counter.Directories % 64 == 0)
            {
                progress?.Report(counter.Directories);
            }
        }

        return node;
    }
}
