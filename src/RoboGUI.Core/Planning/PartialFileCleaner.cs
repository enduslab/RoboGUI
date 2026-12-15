using RoboGUI.Core.Models;

namespace RoboGUI.Core.Planning;

/// <summary>
/// 取消后清理半成品文件。注意：robocopy 会先把目标文件预分配成完整大小再写入，
/// 所以"大小不相等"无法判断是否写了一半；这里改为：被监视器看到写过、且没有出现在
/// 已完成清单里的目标文件一律删除（源文件仍在，最多下次重拷一次，不会丢数据）。
/// </summary>
public static class PartialFileCleaner
{
    public static IReadOnlyList<string> Cleanup(CopyUnit unit, IEnumerable<string> touchedDestPaths, ISet<string> completedSourcePaths)
    {
        var removed = new List<string>();

        foreach (var dest in touchedDestPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(dest))
                {
                    continue;
                }

                var relative = PathUtil.RelativeTo(dest, unit.DestRoot);
                if (relative.Length == 0)
                {
                    continue;
                }

                var source = Path.Combine(unit.SourceRoot, relative);
                if (!File.Exists(source))
                {
                    // 源里没有对应文件（例如镜像删除后的残留），保守起见不删
                    continue;
                }

                if (completedSourcePaths.Contains(source))
                {
                    continue;
                }

                File.Delete(dest);
                removed.Add(dest);
            }
            catch (Exception)
            {
                // 单个文件清理失败继续处理其它文件
            }
        }

        return removed;
    }
}
