using RoboGUI.Core.Models;

namespace RoboGUI.Core.Planning;

/// <summary>把勾选结果翻译成"作业单元 + 排除项 + 校验问题"。每个选中的源根生成一个单元。</summary>
public static class CopyPlanner
{
    public static CopyPlan Build(IReadOnlyList<DirNode> roots, string destRoot, RobocopyOptions options)
    {
        var issues = new List<ValidationIssue>();
        var units = new List<CopyUnit>();
        var dest = PathUtil.Normalize(destRoot);

        if (roots.Count == 0)
        {
            issues.Add(ValidationIssue.Error("请先选择源文件夹"));
        }

        if (dest.Length == 0)
        {
            issues.Add(ValidationIssue.Error("请选择目标文件夹"));
        }
        else if (!Directory.Exists(dest))
        {
            issues.Add(ValidationIssue.Warning("目标文件夹尚不存在，执行前需要先创建", dest));
        }

        foreach (var root in roots)
        {
            if (root.State == SelectionState.Unchecked)
            {
                continue;
            }

            if (!Directory.Exists(root.FullPath))
            {
                issues.Add(ValidationIssue.Error($"源目录不存在: {root.FullPath}"));
                continue;
            }

            if (dest.Length == 0)
            {
                continue;
            }

            var unitDest = options.Destination == DestinationMode.IncludeSourceName
                ? Path.Combine(dest, root.Name)
                : dest;

            if (PathUtil.IsSameOrUnder(unitDest, root.FullPath))
            {
                issues.Add(ValidationIssue.Error(
                    "目标目录位于源目录内部，robocopy 会无限递归复制",
                    $"{unitDest} ⊂ {root.FullPath}"));
            }
            else if (PathUtil.IsSameOrUnder(root.FullPath, unitDest))
            {
                var message = "源目录位于目标目录内部，镜像模式可能删除源文件";
                issues.Add(options.Mode == CopyMode.Mirror
                    ? ValidationIssue.Error(message, $"{root.FullPath} ⊂ {unitDest}")
                    : ValidationIssue.Warning(message, $"{root.FullPath} ⊂ {unitDest}"));
            }

            var (excludedFiles, excludedDirs) = CollectExclusions(root);
            var (fileCount, bytes) = CollectTotals(root);

            if (fileCount == 0)
            {
                issues.Add(ValidationIssue.Warning($"没有任何选中的文件: {root.FullPath}"));
            }

            if (root.FullPath.Length + 60 > 260)
            {
                issues.Add(ValidationIssue.Warning("源路径接近 260 字符上限，部分目标路径可能超长", root.FullPath));
            }

            if (Directory.Exists(unitDest))
            {
                issues.Add(options.Mode == CopyMode.Mirror
                    ? ValidationIssue.Warning("镜像模式会删除目标中源里不存在的文件/目录，建议先点「预演 /L」", unitDest)
                    : ValidationIssue.Info("目标目录已存在：robocopy 会跳过相同文件、复制时间或大小不同的文件", unitDest));
            }

            units.Add(new CopyUnit(root.FullPath, unitDest, excludedFiles, excludedDirs, fileCount, bytes));
        }

        if (dest.Length > 0 && units.Count > 0)
        {
            var free = DiskSpace.TryGetFreeBytes(dest);
            if (free is long available)
            {
                var needed = units.Sum(u => u.Bytes);
                if (needed > available)
                {
                    issues.Add(ValidationIssue.Error(
                        $"目标磁盘可用空间不足：需要约 {SizeFormatter.Format(needed)}，可用 {SizeFormatter.Format(available)}", dest));
                }
                else if (needed > available * 0.9)
                {
                    issues.Add(ValidationIssue.Warning(
                        $"目标磁盘可用空间紧张：需要约 {SizeFormatter.Format(needed)}，可用 {SizeFormatter.Format(available)}", dest));
                }
            }
        }

        var duplicate = units
            .GroupBy(u => u.DestRoot, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            issues.Add(ValidationIssue.Error(
                "多个源目录映射到同一个目标目录，请改用「包含源文件夹名」方式",
                duplicate.Key));
        }

        if (options.Mode == CopyMode.Mirror)
        {
            issues.Add(ValidationIssue.Info("镜像模式会删除目标中源里不存在的内容，执行前将强制预演"));
        }

        if (options.UsePacking)
        {
            var totalFiles = units.Sum(u => u.FileCount);
            long totalBytes = units.Sum(u => u.Bytes);
            var avg = totalFiles > 0 ? totalBytes / totalFiles : 0;
            issues.Add(ValidationIssue.Info(
                "已启用小文件打包通道：每个单元先打成 TAR 传到目标临时目录，再解包并逐文件 SHA-256 校验；遇到 ADS/加密/稀疏/链接文件时该单元自动回退 robocopy 直传",
                totalFiles > 0 ? $"平均 {SizeFormatter.Format(avg)}/文件，共 {totalFiles:N0} 个文件；目标端解包仍需逐文件创建，本地盘/移动介质收益通常大于网络共享" : null));
        }

        return new CopyPlan(units, issues, options.Mode);
    }

    private static (List<string> Files, List<string> Dirs) CollectExclusions(DirNode root)
    {
        var files = new List<string>();
        var dirs = new List<string>();

        Walk(root);

        return (files, dirs);

        void Walk(DirNode node)
        {
            if (node.State == SelectionState.Unchecked)
            {
                dirs.Add(node.FullPath);
                return;
            }

            foreach (var name in node.ExcludedFiles)
            {
                files.Add(Path.Combine(node.FullPath, name));
            }

            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }
    }

    private static (int FileCount, long Bytes) CollectTotals(DirNode root)
    {
        var count = 0;
        long bytes = 0;

        Walk(root);
        return (count, bytes);

        void Walk(DirNode node)
        {
            if (node.State == SelectionState.Unchecked)
            {
                return;
            }

            count += Math.Max(0, node.DirectFileCount - node.ExcludedCount);
            bytes += node.SelectedDirectBytes;

            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }
    }
}
