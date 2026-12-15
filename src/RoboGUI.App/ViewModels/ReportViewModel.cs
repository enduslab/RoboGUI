using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RoboGUI.Core;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Models;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Robocopy;

namespace RoboGUI.App.ViewModels;

/// <summary>报告里的一行作业单元摘要；失败的单元在界面上用危险色标出。</summary>
public sealed record ReportUnitLine(string Text, bool IsFailed);

public sealed partial class ReportViewModel : ObservableObject
{
    private readonly CopyReport _report;

    public ReportViewModel(CopyReport report, bool allowRetry = true)
    {
        _report = report;

        ResultTitle = report.Cancelled
            ? (report.DryRun ? Loc.Get("Report.PreviewCancelled") : Loc.Get("Report.Cancelled"))
            : report.Success
                ? (report.DryRun ? Loc.Get("Report.PreviewSuccess") : Loc.Get("Report.Success"))
                : Loc.Get("Report.Failed");
        ResultSubtitle = BuildSubtitle(report);
        ExtraNote = report.ItemsTruncated ? Loc.Get("Report.TruncatedNote") : string.Empty;

        var suffix = Loc.Get("Report.CountSuffix");
        CopiedValue = (SumTable(report, t => t.FilesCopied) ?? report.CopiedFiles).ToString("N0") + suffix;
        SkippedValue = (SumTable(report, t => t.FilesSkipped) ?? report.SkippedFiles).ToString("N0") + suffix;
        ExtraValue = (SumTable(report, t => t.FilesExtras) ?? report.CountOf(CopyItemKind.Extra)).ToString("N0") + suffix;
        FailedValue = (SumTable(report, t => t.FilesFailed + t.FilesMismatch) ?? report.CountOf(CopyItemKind.Failed, CopyItemKind.Mismatch)).ToString("N0") + suffix;
        CopiedBytesValue = SizeFormatter.Format(SumTable(report, t => t.BytesCopied) ?? report.CopiedBytes);
        TimeValue = FormatDuration(TimeSpan.FromSeconds(Math.Max(0, report.ElapsedSeconds)));

        foreach (var unit in report.Units)
        {
            var cleaned = unit.CleanedPartialFiles > 0 ? $"（清理 {unit.CleanedPartialFiles} 个未完成文件）" : string.Empty;
            UnitLines.Add(new ReportUnitLine($"{unit.Unit.Name}  →  {unit.Unit.DestRoot}    {unit.Summary}{cleaned}", !unit.Success));
        }

        var badgeUnit = report.Units.FirstOrDefault(u => !u.Success) ?? report.Units.LastOrDefault();
        ExitCodeBadgeText = badgeUnit is null ? string.Empty : Loc.Format("Report.ExitCode", badgeUnit.ExitCode);
        IsSuccess = report.Success;

        CanRetry = allowRetry && report.HasFailedItems;
        Refresh();
    }

    public ObservableCollection<ReportItem> VisibleItems { get; } = [];

    public ObservableCollection<ReportUnitLine> UnitLines { get; } = [];

    public ObservableCollection<string> FilterOptions { get; } =
    [
        Loc.Get("Report.Filter.All"),
        Loc.Get("Report.Filter.Copied"),
        Loc.Get("Report.Filter.Skipped"),
        Loc.Get("Report.Filter.Extra"),
        Loc.Get("Report.Filter.Failed"),
    ];

    public string ResultTitle { get; }

    public string ResultSubtitle { get; }

    /// <summary>报告头右侧的退出码徽标（优先取第一个失败单元的退出码）。</summary>
    public string ExitCodeBadgeText { get; }

    public bool HasExitCode => !string.IsNullOrEmpty(ExitCodeBadgeText);

    public bool IsSuccess { get; }

    public string CopiedValue { get; }

    public string SkippedValue { get; }

    public string ExtraValue { get; }

    public string FailedValue { get; }

    public string CopiedBytesValue { get; }

    public string TimeValue { get; }

    public string ExtraNote { get; }

    public bool HasUnits => UnitLines.Count > 0;

    [ObservableProperty]
    private int _filterIndex;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _itemsSummary = string.Empty;

    [ObservableProperty]
    private string _exportMessage = string.Empty;

    [ObservableProperty]
    private bool _canRetry;

    public event Action? RetryRequested;

    partial void OnFilterIndexChanged(int value) => Refresh();

    partial void OnSearchTextChanged(string value) => Refresh();

    [RelayCommand]
    private void ExportCsv()
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.Get("Report.ExportCsvTitle"),
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"robogui-report-{_report.StartedAtUtc.ToLocalTime():yyyyMMdd-HHmmss}.csv",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, "\uFEFF" + ReportExporter.ToCsv(VisibleItems), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            ExportMessage = Loc.Format("Report.ExportCsvOk", dialog.FileName);
        }
        catch (Exception ex)
        {
            ExportMessage = Loc.Format("Report.ExportCsvFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void ExportHtml()
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.Get("Report.ExportHtmlTitle"),
            Filter = "HTML 文件 (*.html)|*.html",
            FileName = $"robogui-report-{_report.StartedAtUtc.ToLocalTime():yyyyMMdd-HHmmss}.html",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, ReportExporter.ToHtml(_report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            ExportMessage = Loc.Format("Report.ExportHtmlOk", dialog.FileName);
        }
        catch (Exception ex)
        {
            ExportMessage = Loc.Format("Report.ExportCsvFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void RetryFailed()
    {
        if (CanRetry)
        {
            RetryRequested?.Invoke();
        }
    }

    private void Refresh()
    {
        VisibleItems.Clear();
        var search = SearchText.Trim();
        const int displayCap = 50_000;

        foreach (var item in _report.Items)
        {
            if (item.IsDirectory || !MatchesFilter(item))
            {
                continue;
            }

            if (search.Length > 0 && item.Path.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            VisibleItems.Add(item);
            if (VisibleItems.Count >= displayCap)
            {
                break;
            }
        }

        ItemsSummary = VisibleItems.Count >= displayCap
            ? Loc.Format("Report.ItemsShownCapped", displayCap, _report.Items.Count)
            : Loc.Format("Report.ItemsShown", VisibleItems.Count, _report.Items.Count);
    }

    private bool MatchesFilter(ReportItem item) => FilterIndex switch
    {
        1 => RobocopyLogParser.IsCopiedKind(item.Kind),
        2 => item.Kind is CopyItemKind.Same or CopyItemKind.Skipped or CopyItemKind.Extra,
        3 => item.Kind == CopyItemKind.Extra,
        4 => item.Kind is CopyItemKind.Failed or CopyItemKind.Mismatch,
        _ => true,
    };

    private static long? SumTable(CopyReport report, Func<RobocopySummary, long> selector)
    {
        var tables = report.Units.Where(u => u.SummaryTable is not null).Select(u => u.SummaryTable!).ToList();
        return tables.Count == 0 ? null : tables.Sum(selector);
    }

    private static string BuildSubtitle(CopyReport report)
    {
        var mode = report.Mode == CopyMode.Mirror ? Loc.Get("Report.ModeMirror") : Loc.Get("Report.ModeCopy");
        var kind = report.DestinationMode == DestinationMode.IncludeSourceName ? Loc.Get("Report.LayoutInclude") : Loc.Get("Report.LayoutFlatten");
        var started = report.StartedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        var dryRun = report.DryRun ? Loc.Get("Report.DryRunSuffix") : string.Empty;
        return Loc.Format("Report.Subtitle", started, mode, kind, dryRun, report.TotalFiles, SizeFormatter.Format(report.TotalBytes));
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalSeconds < 60)
        {
            return Loc.Format("Duration.Seconds", value.TotalSeconds);
        }

        if (value.TotalMinutes < 60)
        {
            return Loc.Format("Duration.MinSec", (int)value.TotalMinutes, value.Seconds);
        }

        return Loc.Format("Duration.HourMin", (int)value.TotalHours, value.Minutes);
    }
}
