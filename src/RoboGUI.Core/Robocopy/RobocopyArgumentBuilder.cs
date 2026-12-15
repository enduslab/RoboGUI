using System.Globalization;
using System.Text;
using RoboGUI.Core.Models;

namespace RoboGUI.Core.Robocopy;

/// <summary>一条可以交给 robocopy 执行的完整命令行。</summary>
public sealed record RobocopyCommand(
    string Source,
    string Destination,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<ValidationIssue> Issues,
    bool RequiresConfirmation)
{
    public string CommandLineText => "robocopy " + string.Join(" ", Arguments.Select(QuoteForDisplay));

    public bool HasErrors => Issues.Any(i => i.Severity == IssueSeverity.Error);

    public static string QuoteForDisplay(string argument)
    {
        if (argument.Length == 0)
        {
            return "\"\"";
        }

        if (!argument.Any(c => c is ' ' or '\t' or '"'))
        {
            return argument;
        }

        var builder = new StringBuilder(argument.Length + 2);
        builder.Append('"');
        foreach (var ch in argument)
        {
            if (ch == '"')
            {
                builder.Append('\\');
            }

            builder.Append(ch);
        }

        builder.Append('"');
        return builder.ToString();
    }
}

/// <summary>
/// 由面板选项生成 robocopy 参数。所有关键默认值在这里收紧（/R、/W、/XJ）。
/// </summary>
public static class RobocopyArgumentBuilder
{
    /// <summary>Windows 命令行上限 32767，留出余量。</summary>
    public const int MaxCommandLineLength = 30000;

    public static RobocopyCommand Build(RobocopyOptions options, CopyUnit unit)
    {
        var issues = new List<ValidationIssue>();
        var args = new List<string>(24)
        {
            unit.SourceRoot,
            unit.DestRoot,
        };

        if (unit.IsWhitelist)
        {
            // robocopy 的文件参数必须紧跟在 源/目标 之后，且只能是文件名（递归匹配子目录）
            args.AddRange(unit.IncludeNames!);
        }

        var mirrorAllowed = options.Mode == CopyMode.Mirror && !unit.IsWhitelist;
        if (options.Mode == CopyMode.Mirror && unit.IsWhitelist)
        {
            issues.Add(ValidationIssue.Warning("白名单（只重试失败项）模式下自动使用 /E，避免镜像删除其他文件"));
        }

        args.Add(mirrorAllowed ? "/MIR" : "/E");
        args.Add("/COPY:DAT");
        args.Add(options.PreserveDirectoryTimestamps ? "/DCOPY:DAT" : "/DCOPY:DA");
        args.Add($"/R:{Math.Max(0, options.Retries)}");
        args.Add($"/W:{Math.Max(0, options.WaitSeconds)}");

        if (options.Threads > 1)
        {
            args.Add($"/MT:{Math.Clamp(options.Threads, 1, 128)}");
        }

        if (options.SkipJunctions)
        {
            args.Add("/XJ");
        }

        args.Add("/NP");

        if (options.OutputDetail)
        {
            args.Add("/FP");
            args.Add("/BYTES");
            args.Add("/TS");
        }

        if (options.Verbose)
        {
            args.Add("/V");
        }

        if (options.DryRun)
        {
            args.Add("/L");
        }

        if (unit.ExcludedFiles.Count > 0)
        {
            issues.Add(ValidationIssue.Info($"本单元排除 {unit.ExcludedFiles.Count} 个文件"));
            args.Add("/XF");
            args.AddRange(unit.ExcludedFiles);
        }

        if (unit.ExcludedDirs.Count > 0)
        {
            issues.Add(ValidationIssue.Info($"本单元排除 {unit.ExcludedDirs.Count} 个目录"));
            args.Add("/XD");
            args.AddRange(unit.ExcludedDirs);
        }

        var requiresConfirmation = mirrorAllowed;

        var estimatedLength = args.Sum(a => a.Length + 3) + 12;
        if (estimatedLength > MaxCommandLineLength)
        {
            issues.Add(ValidationIssue.Error(
                $"命令行长度约 {estimatedLength} 字符，超过上限。排除项过多（{unit.ExcludedFiles.Count} 个文件），请减少排除数量"));
        }

        return new RobocopyCommand(unit.SourceRoot, unit.DestRoot, args, issues, requiresConfirmation);
    }
}
