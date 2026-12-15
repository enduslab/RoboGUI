using System.Diagnostics;
using RoboGUI.Core.Models;
using RoboGUI.Core.Packing;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Progress;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Scanning;

namespace RoboGUI.Core.Robocopy;

public sealed record UnitOutcome(
    CopyUnit Unit,
    int ExitCode,
    string Summary,
    bool Cancelled,
    long CopiedBytes,
    long CopiedFiles,
    int CleanedPartialFiles,
    RobocopySummary? SummaryTable)
{
    public bool Success => !Cancelled && ExitCodeInterpreter.IsSuccess(ExitCode);
}

public sealed record CopyJobResult(
    bool Cancelled,
    IReadOnlyList<UnitOutcome> Outcomes,
    TimeSpan Elapsed,
    long CopiedBytes,
    long CopiedFiles,
    long SkippedFiles,
    long FailedFiles,
    int CleanedPartialFiles,
    IReadOnlyList<ReportItem> Items,
    bool ItemsTruncated)
{
    public bool Success => !Cancelled && Outcomes.Count > 0 && Outcomes.All(u => u.Success);

    public string SummaryText
    {
        get
        {
            if (Cancelled)
            {
                var cleaned = CleanedPartialFiles > 0 ? $"，已清理 {CleanedPartialFiles} 个未完成文件" : string.Empty;
                return $"已取消（耗时 {Elapsed.TotalSeconds:0.0}s{cleaned}）";
            }

            return $"完成：复制 {CopiedFiles:N0} 个 / 跳过 {SkippedFiles:N0} 个 / 失败 {FailedFiles} 个，耗时 {Elapsed.TotalSeconds:0.0}s";
        }
    }
}

/// <summary>
/// 顺序执行拷贝计划：解析输出 → 更新进度 → 取消后清理半成品文件。
/// </summary>
public sealed class CopyJobExecutor
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>报告明细上限，超出后只保留计数，避免占用过多内存。</summary>
    public const int MaxReportItems = 300_000;

    private readonly RobocopyRunner _runner;

    public CopyJobExecutor(RobocopyRunner? runner = null)
    {
        _runner = runner ?? new RobocopyRunner();
    }

    public async Task<CopyJobResult> ExecuteAsync(
        CopyPlan plan,
        RobocopyOptions options,
        IProgress<CopyProgressSnapshot>? progress = null,
        Action<string>? onLog = null,
        CancellationToken cancellationToken = default)
    {
        var tracker = new CopyProgressTracker();
        var startedAt = DateTime.UtcNow;
        tracker.BeginJob(plan.Bytes, plan.FileCount, plan.Units.Count, startedAt);

        var outcomes = new List<UnitOutcome>();
        var items = new List<ReportItem>();
        var itemsTruncated = false;
        var stopwatch = Stopwatch.StartNew();
        var cancelled = false;
        var cleanedTotal = 0;

        for (var index = 0; index < plan.Units.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var unit = plan.Units[index];

            if (options.UsePacking && !options.DryRun && unit.FileCount > 0)
            {
                tracker.BeginUnit(index, unit.Name, unit.Bytes, DateTime.UtcNow);

                using var packTickCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var packTicker = Task.Run(async () =>
                {
                    while (!packTickCts.IsCancellationRequested)
                    {
                        progress?.Report(tracker.Snapshot(DateTime.UtcNow));
                        try
                        {
                            await Task.Delay(TickInterval, packTickCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                });

                var packResult = await new PackCopyService().CopyAsync(
                    unit,
                    bytes => tracker.OnProcessWrite(bytes, DateTime.UtcNow),
                    item =>
                    {
                        tracker.OnFileEvent(new RobocopyFileLine(item.Kind, item.Bytes, item.Path, item.IsDirectory), DateTime.UtcNow);
                        if (items.Count < MaxReportItems)
                        {
                            items.Add(item);
                        }
                        else
                        {
                            itemsTruncated = true;
                        }
                    },
                    line => onLog?.Invoke(line),
                    cancellationToken).ConfigureAwait(false);

                packTickCts.Cancel();
                try
                {
                    await packTicker.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // 进度刷新失败不影响结果
                }

                if (!packResult.FellBackToDirect)
                {
                    string summary;
                    int exitCode;

                    if (packResult.Cancelled)
                    {
                        summary = $"打包传输已取消（已清理 {packResult.CleanedFiles} 个未完成文件）";
                        exitCode = -1;
                    }
                    else if (packResult.Error is not null || packResult.FailedFiles > 0)
                    {
                        summary = packResult.Error is not null
                            ? "打包传输失败: " + packResult.Error
                            : $"打包传输完成，但 {packResult.FailedFiles} 个文件校验失败";
                        exitCode = 8;
                    }
                    else
                    {
                        summary = $"打包传输（TAR + SHA-256 校验）：复制 {packResult.CopiedFiles} 个 / 跳过 {packResult.SkippedFiles} 个";
                        exitCode = 0;
                    }

                    onLog?.Invoke("-- " + summary);
                    var packedOutcome = new UnitOutcome(
                        unit,
                        exitCode,
                        summary,
                        packResult.Cancelled,
                        tracker.UnitCopiedBytes,
                        tracker.UnitCopiedFiles,
                        packResult.CleanedFiles,
                        null);
                    outcomes.Add(packedOutcome);
                    progress?.Report(tracker.Snapshot(DateTime.UtcNow));

                    if (packResult.Cancelled)
                    {
                        cancelled = true;
                        break;
                    }

                    if (packResult.Error is not null || packResult.FailedFiles > 0)
                    {
                        break;
                    }

                    continue;
                }

                onLog?.Invoke($"[打包] 本单元改用 robocopy 直传：{packResult.FallbackReason ?? "不满足打包条件"}");
            }

            var command = RobocopyArgumentBuilder.Build(options, unit);
            if (command.HasErrors)
            {
                outcomes.Add(new UnitOutcome(unit, -1, "参数校验未通过", false, 0, 0, 0, null));
                break;
            }

            tracker.BeginUnit(index, unit.Name, unit.Bytes, DateTime.UtcNow);
            onLog?.Invoke("> " + command.CommandLineText);

            var completedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var summaryRows = new List<long[]>();
            var watchDestination = !options.DryRun;
            using var watcher = watchDestination ? DestinationWatcher.TryCreate(unit.DestRoot) : null;

            if (watcher is not null)
            {
                watcher.FileActivity += path =>
                {
                    var relative = PathUtil.RelativeTo(path, unit.DestRoot);
                    tracker.SetCurrentFile(relative.Length > 0 ? relative : path);
                };
            }

            using var tickCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var tickTask = Task.Run(async () =>
            {
                while (!tickCts.IsCancellationRequested)
                {
                    progress?.Report(tracker.Snapshot(DateTime.UtcNow));
                    try
                    {
                        await Task.Delay(TickInterval, tickCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            });

            var runResult = await _runner.RunAsync(
                command,
                line =>
                {
                    onLog?.Invoke(line);
                    var fileLine = RobocopyLogParser.TryParseFileLine(line);
                    if (fileLine is not null)
                    {
                        tracker.OnFileEvent(fileLine, DateTime.UtcNow);
                        if (!fileLine.IsDirectory && RobocopyLogParser.IsCopiedKind(fileLine.Kind))
                        {
                            completedSources.Add(fileLine.Path);
                        }

                        if (items.Count < MaxReportItems)
                        {
                            items.Add(new ReportItem(fileLine.Kind, fileLine.Bytes, fileLine.Path, unit.Name, fileLine.IsDirectory));
                        }
                        else
                        {
                            itemsTruncated = true;
                        }
                    }
                    else if (RobocopyLogParser.TryParseSummaryRow(line, out var row))
                    {
                        summaryRows.Add(row);
                    }
                },
                written => tracker.OnProcessWrite(written, DateTime.UtcNow),
                cancellationToken).ConfigureAwait(false);

            tickCts.Cancel();
            try
            {
                await tickTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 界面进度刷新失败不影响拷贝
            }

            var cleaned = 0;
            if (runResult.Cancelled && watcher is not null)
            {
                var removed = PartialFileCleaner.Cleanup(unit, watcher.TouchedPaths, completedSources);
                cleaned = removed.Count;
                cleanedTotal += cleaned;
                foreach (var path in removed)
                {
                    onLog?.Invoke($"[清理] 已删除未完成的半截文件: {path}");
                }

                if (watcher.Overflowed)
                {
                    onLog?.Invoke("[清理] 目标监视缓冲区溢出，可能残留未检测到的半截文件，建议重新执行一次");
                }
            }

            outcomes.Add(new UnitOutcome(
                unit,
                runResult.ExitCode,
                runResult.Summary,
                runResult.Cancelled,
                tracker.UnitCopiedBytes,
                tracker.UnitCopiedFiles,
                cleaned,
                RobocopyLogParser.TryBuildSummary(summaryRows)));

            progress?.Report(tracker.Snapshot(DateTime.UtcNow));

            if (runResult.Cancelled)
            {
                cancelled = true;
                break;
            }

            if (!runResult.Success)
            {
                break;
            }
        }

        stopwatch.Stop();
        return new CopyJobResult(
            cancelled,
            outcomes,
            stopwatch.Elapsed,
            tracker.CopiedBytes,
            tracker.CopiedFiles,
            tracker.SkippedFiles,
            tracker.FailedFiles,
            cleanedTotal,
            items,
            itemsTruncated);
    }
}
