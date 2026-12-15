using RoboGUI.Core.Models;
using RoboGUI.Core.Reporting;

namespace RoboGUI.Core.Planning;

/// <summary>
/// 根据报告中的失败/不匹配文件构造"只重试失败项"的计划。
/// robocopy 的文件参数只接受文件名（递归匹配子目录），所以按文件名重试；
/// 同名文件会被顺带复制（内容相同会被跳过，无害）。失败文件过多时退回整单元重跑。
/// </summary>
public static class RetryPlanner
{
    public const int MaxIncludeNames = 80;

    public static CopyPlan? Build(CopyPlan original, IEnumerable<ReportItem> failedItems)
    {
        var groups = failedItems
            .Where(i => i.Kind is Robocopy.CopyItemKind.Failed or Robocopy.CopyItemKind.Mismatch && !i.IsDirectory)
            .GroupBy(i => i.UnitName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count == 0)
        {
            return null;
        }

        var units = new List<CopyUnit>();
        var issues = new List<ValidationIssue>();

        foreach (var group in groups)
        {
            var unit = original.Units.FirstOrDefault(u => u.Name.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            if (unit is null)
            {
                continue;
            }

            var distinct = group.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var names = distinct
                .Select(i => Path.GetFileName(i.Path))
                .Where(n => !string.IsNullOrEmpty(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (names.Count == 0)
            {
                continue;
            }

            if (names.Count > MaxIncludeNames)
            {
                units.Add(unit with { IncludeNames = null });
                issues.Add(ValidationIssue.Info($"失败文件超过 {MaxIncludeNames} 个，改为重跑整个单元", unit.Name));
                continue;
            }

            units.Add(unit with
            {
                IncludeNames = names,
                ExcludedFiles = [],
                ExcludedDirs = [],
                FileCount = names.Count,
                Bytes = distinct.Sum(i => i.Bytes),
            });
            issues.Add(ValidationIssue.Info($"将重试 {names.Count} 个失败文件", unit.Name));
        }

        if (units.Count == 0)
        {
            return null;
        }

        issues.Add(ValidationIssue.Info("重试使用 /E（不复用镜像删除），且只处理失败文件"));
        return new CopyPlan(units, issues, CopyMode.Copy);
    }
}
