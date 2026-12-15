namespace RoboGUI.Core.Models;

/// <summary>一个拷贝作业单元：一个源根 + 映射后的目标根 + 排除项。</summary>
public sealed record CopyUnit(
    string SourceRoot,
    string DestRoot,
    IReadOnlyList<string> ExcludedFiles,
    IReadOnlyList<string> ExcludedDirs,
    int FileCount,
    long Bytes,
    IReadOnlyList<string>? IncludeNames = null)
{
    public string Name => PathUtil.SafeFolderName(SourceRoot);

    /// <summary>仅拷贝这些文件名（递归匹配），用于"只重试失败项"。</summary>
    public bool IsWhitelist => IncludeNames is { Count: > 0 };
}

/// <summary>一次"开始拷贝"的完整计划。</summary>
public sealed class CopyPlan
{
    public CopyPlan(IReadOnlyList<CopyUnit> units, IReadOnlyList<ValidationIssue> issues, CopyMode mode)
    {
        Units = units;
        Issues = issues;
        Mode = mode;
    }

    public IReadOnlyList<CopyUnit> Units { get; }

    public IReadOnlyList<ValidationIssue> Issues { get; }

    public CopyMode Mode { get; }

    public int FileCount => Units.Sum(u => u.FileCount);

    public long Bytes => Units.Sum(u => u.Bytes);

    public bool HasErrors => Issues.Any(i => i.Severity == IssueSeverity.Error);

    /// <summary>镜像模式下必须二次确认并强制预演。</summary>
    public bool RequiresConfirmation => Mode == CopyMode.Mirror;
}
