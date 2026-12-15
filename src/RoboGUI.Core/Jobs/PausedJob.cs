using System.Text.Json.Serialization;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Models;

namespace RoboGUI.Core.Jobs;

/// <summary>可序列化的作业单元快照（对应 CopyUnit）。</summary>
public sealed class PausedUnit
{
    public string SourceRoot { get; set; } = string.Empty;

    public string DestRoot { get; set; } = string.Empty;

    public List<string> ExcludedFiles { get; set; } = [];

    public List<string> ExcludedDirs { get; set; } = [];

    public int FileCount { get; set; }

    public long Bytes { get; set; }

    public List<string>? IncludeNames { get; set; }

    public static PausedUnit From(CopyUnit unit) => new()
    {
        SourceRoot = unit.SourceRoot,
        DestRoot = unit.DestRoot,
        ExcludedFiles = [.. unit.ExcludedFiles],
        ExcludedDirs = [.. unit.ExcludedDirs],
        FileCount = unit.FileCount,
        Bytes = unit.Bytes,
        IncludeNames = unit.IncludeNames is null ? null : [.. unit.IncludeNames],
    };

    public CopyUnit ToCopyUnit() => new(SourceRoot, DestRoot, ExcludedFiles, ExcludedDirs, FileCount, Bytes, IncludeNames);
}

/// <summary>被暂停的拷贝任务断点：包含尚未完成的作业单元与当时的选项。</summary>
public sealed class PausedJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public DateTime StartedAtUtc { get; set; }

    public DateTime PausedAtUtc { get; set; }

    public string DestPath { get; set; } = string.Empty;

    public long CompletedFiles { get; set; }

    public long CompletedBytes { get; set; }

    public long RemainingFiles { get; set; }

    public long RemainingBytes { get; set; }

    public List<PausedUnit> Units { get; set; } = [];

    public RobocopyOptions Options { get; set; } = new();

    [JsonIgnore]
    public string SourceText => Units.Count == 0
        ? string.Empty
        : Units[0].SourceRoot + (Units.Count > 1 ? " " + Loc.Format("Paused.SourceMore", Units.Count) : string.Empty);

    [JsonIgnore]
    public string TitleText => $"{SourceText}  →  {DestPath}";

    [JsonIgnore]
    public string DetailText
    {
        get
        {
            var pausedLocal = DateTime.SpecifyKind(PausedAtUtc, DateTimeKind.Utc).ToLocalTime();
            return Loc.Format("Paused.Detail", RemainingFiles, SizeFormatter.Format(RemainingBytes), CompletedFiles, pausedLocal);
        }
    }
}
