using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Robocopy;

namespace RoboGUI.Core.Reporting;

/// <summary>归档的某次运行摘要（历史列表用）。</summary>
public sealed record RunArchive(
    string Folder,
    DateTime StartedLocal,
    bool Cancelled,
    bool DryRun,
    bool Success,
    long CopiedFiles,
    long SkippedFiles,
    long FailedFiles,
    double ElapsedSeconds,
    string Source)
{
    public string StartedText => StartedLocal.ToString("yyyy-MM-dd HH:mm:ss");

    public string ResultText => Cancelled
        ? Loc.Get("Run.ResultCancelled")
        : Success ? (DryRun ? Loc.Get("Run.ResultDrySuccess") : Loc.Get("Run.ResultSuccess")) : Loc.Get("Run.ResultFailed");

    public string ElapsedText => $"{ElapsedSeconds:0.0}s";

    public string CountsText => Loc.Format("Archive.Counts", CopiedFiles, SkippedFiles, FailedFiles);
}

/// <summary>把每次运行的报告与原始日志归档到 runs 目录下，并自动保留最近若干次。</summary>
public static class ReportStore
{
    public const int DefaultKeepRuns = 30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultRunsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RoboGUI",
        "runs");

    /// <summary>写入 report.json / robocopy.log / commands.txt，并按 keepRuns 清理旧归档，返回归档目录。</summary>
    public static string Save(
        CopyReport report,
        IReadOnlyList<string> logLines,
        IReadOnlyList<string> commandLines,
        string? runsRoot = null,
        int keepRuns = DefaultKeepRuns)
    {
        var root = string.IsNullOrWhiteSpace(runsRoot) ? DefaultRunsRoot : runsRoot;
        var directory = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(directory);

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(Path.Combine(directory, "report.json"), ReportExporter.ToJson(report), utf8);
        File.WriteAllLines(Path.Combine(directory, "robocopy.log"), logLines, utf8);
        File.WriteAllLines(Path.Combine(directory, "commands.txt"), commandLines, utf8);

        Prune(root, keepRuns);
        return directory;
    }

    /// <summary>读取归档的报告（查看历史运行用）。</summary>
    public static CopyReport? Load(string reportJsonPath)
    {
        try
        {
            var json = File.ReadAllText(reportJsonPath);
            return JsonSerializer.Deserialize<CopyReport>(json, JsonOptions);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static CopyReport? LoadReport(string archiveFolder) => Load(Path.Combine(archiveFolder, "report.json"));

    /// <summary>列出最近的运行归档（按时间倒序）。</summary>
    public static IReadOnlyList<RunArchive> List(string? runsRoot = null, int max = 50)
    {
        var root = string.IsNullOrWhiteSpace(runsRoot) ? DefaultRunsRoot : runsRoot;
        var result = new List<RunArchive>();

        try
        {
            if (!Directory.Exists(root))
            {
                return result;
            }

            foreach (var folder in Directory.GetDirectories(root)
                         .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
                         .Take(Math.Max(0, max)))
            {
                var report = LoadReport(folder);
                if (report is null)
                {
                    continue;
                }

                var hasTables = report.Units.Any(u => u.SummaryTable is not null);
                var failed = hasTables
                    ? report.Units.Sum(u => (u.SummaryTable?.FilesFailed ?? 0) + (u.SummaryTable?.FilesMismatch ?? 0))
                    : Math.Max(report.FailedFiles, report.CountOf(CopyItemKind.Failed, CopyItemKind.Mismatch));

                result.Add(new RunArchive(
                    folder,
                    report.StartedAtUtc.ToLocalTime(),
                    report.Cancelled,
                    report.DryRun,
                    report.Success,
                    report.CopiedFiles,
                    report.SkippedFiles,
                    failed,
                    report.ElapsedSeconds,
                    report.Sources.FirstOrDefault() ?? string.Empty));
            }
        }
        catch (Exception)
        {
            // 列表读取失败时返回已读取的部分
        }

        return result;
    }

    private static void Prune(string root, int keepRuns)
    {
        if (keepRuns <= 0)
        {
            return;
        }

        try
        {
            var folders = Directory.GetDirectories(root)
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
                .Skip(keepRuns)
                .ToList();

            foreach (var folder in folders)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception)
                {
                    // 单个旧归档删除失败不影响保存
                }
            }
        }
        catch (Exception)
        {
            // 清理失败不影响归档写入
        }
    }
}
