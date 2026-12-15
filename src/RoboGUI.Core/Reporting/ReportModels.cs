using System.Text.Json.Serialization;
using RoboGUI.Core.Models;
using RoboGUI.Core.Robocopy;

namespace RoboGUI.Core.Reporting;

/// <summary>报告中的单条文件记录（来自 robocopy 输出行）。</summary>
public sealed record ReportItem(CopyItemKind Kind, long Bytes, string Path, string UnitName, bool IsDirectory = false)
{
    [JsonIgnore]
    public string KindText => ReportExporter.KindText(Kind);

    [JsonIgnore]
    public string SizeText => SizeFormatter.Format(Bytes);
}

/// <summary>一次拷贝运行的完整结果报告（可序列化为 report.json）。</summary>
public sealed class CopyReport
{
    public DateTime StartedAtUtc { get; set; }

    public DateTime FinishedAtUtc { get; set; }

    public double ElapsedSeconds { get; set; }

    public CopyMode Mode { get; set; }

    public DestinationMode DestinationMode { get; set; }

    public bool DryRun { get; set; }

    public bool Cancelled { get; set; }

    public bool Success { get; set; }

    public int TotalFiles { get; set; }

    public long TotalBytes { get; set; }

    public long CopiedFiles { get; set; }

    public long CopiedBytes { get; set; }

    public long SkippedFiles { get; set; }

    public long FailedFiles { get; set; }

    public int CleanedPartialFiles { get; set; }

    public bool ItemsTruncated { get; set; }

    public List<string> Sources { get; set; } = [];

    public List<UnitOutcome> Units { get; set; } = [];

    public List<ReportItem> Items { get; set; } = [];

    public IEnumerable<ReportItem> FailedItems =>
        Items.Where(i => i.Kind is CopyItemKind.Failed or CopyItemKind.Mismatch);

    public int CountOf(params CopyItemKind[] kinds) => Items.Count(i => kinds.Contains(i.Kind));

    public bool HasFailedItems => Items.Any(i => i.Kind is CopyItemKind.Failed or CopyItemKind.Mismatch);
}

/// <summary>把执行结果整理成可落盘的报告对象。</summary>
public static class ReportBuilder
{
    public static CopyReport Build(CopyPlan plan, RobocopyOptions options, CopyJobResult result, DateTime startedAtUtc, DateTime finishedAtUtc)
    {
        return new CopyReport
        {
            StartedAtUtc = startedAtUtc,
            FinishedAtUtc = finishedAtUtc,
            ElapsedSeconds = result.Elapsed.TotalSeconds,
            Mode = options.Mode,
            DestinationMode = options.Destination,
            DryRun = options.DryRun,
            Cancelled = result.Cancelled,
            Success = result.Success,
            TotalFiles = plan.FileCount,
            TotalBytes = plan.Bytes,
            CopiedFiles = result.CopiedFiles,
            CopiedBytes = result.CopiedBytes,
            SkippedFiles = result.SkippedFiles,
            FailedFiles = result.FailedFiles,
            CleanedPartialFiles = result.CleanedPartialFiles,
            ItemsTruncated = result.ItemsTruncated,
            Sources = plan.Units.Select(u => u.SourceRoot).ToList(),
            Units = result.Outcomes.ToList(),
            Items = result.Items.ToList(),
        };
    }
}
