using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class ReportingTests : IDisposable
{
    private readonly string _root;

    public ReportingTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "robogui-m4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "sub"));
        Directory.CreateDirectory(Path.Combine(_root, "dst"));
        File.WriteAllText(Path.Combine(_root, "src", "a.txt"), "aaa");
        File.WriteAllText(Path.Combine(_root, "src", "b.txt"), "bbb");
        File.WriteAllText(Path.Combine(_root, "src", "sub", "c.txt"), "ccc");
    }

    private static ReportItem Item(CopyItemKind kind, string path, string unit = "src") => new(kind, 100, path, unit);

    [Fact]
    public void Csv_EscapesSpecialCharacters()
    {
        var csv = ReportExporter.ToCsv(
        [
            new ReportItem(CopyItemKind.NewFile, 12, @"C:\a,b\""quoted"".txt", "unitA"),
            new ReportItem(CopyItemKind.Same, 0, @"C:\plain\file.txt", "unitB"),
        ]);

        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("类型,大小(字节),路径,作业单元", lines[0].TrimEnd('\r'));
        Assert.Contains("\"C:\\a,b\\\"\"quoted\"\".txt\"", lines[1]);
        Assert.Contains(",unitA", lines[1]);
        Assert.StartsWith("相同（跳过）,0,C:\\plain\\file.txt,unitB", lines[2]);
    }

    [Fact]
    public void Html_ContainsSummaryAndEscapesPaths()
    {
        var report = new CopyReport
        {
            StartedAtUtc = DateTime.UtcNow,
            FinishedAtUtc = DateTime.UtcNow,
            CopiedFiles = 2,
            SkippedFiles = 1,
            Items =
            [
                new ReportItem(CopyItemKind.NewFile, 10, @"C:\x\<script>a.txt", "src"),
                new ReportItem(CopyItemKind.Failed, 5, @"C:\x\b.txt", "src"),
            ],
            Units =
            [
                new UnitOutcome(
                    new CopyUnit(@"C:\x", @"D:\y\x", [], [], 2, 15),
                    1,
                    "ok",
                    false,
                    10,
                    1,
                    0,
                    new RobocopySummary(1, 1, 0, 0, 0, 0, 3, 2, 1, 0, 0, 0, 100, 90, 10, 0, 0, 0)),
            ],
        };

        var html = ReportExporter.ToHtml(report);

        Assert.Contains("RoboGUI 拷贝报告", html);
        Assert.DoesNotContain("<script>a.txt", html);
        Assert.Contains("&lt;script&gt;a.txt", html);
        Assert.Contains("失败/不匹配", html);
        Assert.Contains("文件明细（2 条）", html);
    }

    [Fact]
    public void Store_SavesAndLoadsReport()
    {
        var report = new CopyReport
        {
            StartedAtUtc = DateTime.UtcNow,
            FinishedAtUtc = DateTime.UtcNow,
            CopiedFiles = 1,
            Items = [new ReportItem(CopyItemKind.NewFile, 3, @"C:\src\a.txt", "src")],
        };

        var dir = ReportStore.Save(report, ["line1", "line2"], ["robocopy x y"], Path.Combine(_root, "runs"));

        Assert.True(File.Exists(Path.Combine(dir, "report.json")));
        Assert.Equal(2, File.ReadAllLines(Path.Combine(dir, "robocopy.log")).Length);
        Assert.Equal("robocopy x y", File.ReadAllLines(Path.Combine(dir, "commands.txt"))[0]);

        var loaded = ReportStore.Load(Path.Combine(dir, "report.json"));
        Assert.NotNull(loaded);
        Assert.Equal(1, loaded!.CopiedFiles);
        Assert.Equal(CopyItemKind.NewFile, loaded.Items[0].Kind);
        Assert.Equal(@"C:\src\a.txt", loaded.Items[0].Path);
    }

    [Fact]
    public void RetryPlanner_ReturnsNullWhenNothingFailed()
    {
        var original = new CopyPlan([new CopyUnit(@"C:\src", @"D:\dst\src", [], [], 1, 1)], [], CopyMode.Copy);

        Assert.Null(RetryPlanner.Build(original, [Item(CopyItemKind.NewFile, @"C:\src\a.txt")]));
    }

    [Fact]
    public void RetryPlanner_BuildsWhitelistFromFailedAndMismatch()
    {
        var original = new CopyPlan([new CopyUnit(@"C:\src", @"D:\dst\src", [], [], 5, 500)], [], CopyMode.Mirror);

        var plan = RetryPlanner.Build(original,
        [
            Item(CopyItemKind.Failed, @"C:\src\sub\a.txt"),
            Item(CopyItemKind.Mismatch, @"C:\src\b.txt"),
            Item(CopyItemKind.Failed, @"C:\src\sub\a.txt"), // 重复
        ]);

        Assert.NotNull(plan);
        Assert.Equal(CopyMode.Copy, plan!.Mode);
        var unit = Assert.Single(plan.Units);
        Assert.Equal(["a.txt", "b.txt"], unit.IncludeNames!.OrderBy(n => n).ToArray());
        Assert.Equal(2, unit.FileCount);
        Assert.Equal(200, unit.Bytes);
    }

    [Fact]
    public void RetryPlanner_TooManyNames_FallsBackToFullUnit()
    {
        var original = new CopyPlan([new CopyUnit(@"C:\src", @"D:\dst\src", [], [], 200, 200)], [], CopyMode.Copy);
        var failed = Enumerable.Range(0, RetryPlanner.MaxIncludeNames + 5)
            .Select(i => Item(CopyItemKind.Failed, $@"C:\src\f{i}.txt"))
            .ToList();

        var plan = RetryPlanner.Build(original, failed);

        Assert.NotNull(plan);
        var unit = Assert.Single(plan.Units);
        Assert.False(unit.IsWhitelist);
        Assert.Equal(200, unit.FileCount);
    }

    [Fact]
    public void ArgumentBuilder_WhitelistNamesFollowDestination_AndMirrorDegradesToE()
    {
        var unit = new CopyUnit(@"C:\src", @"D:\dst\src", [], [], 1, 10, IncludeNames: ["a.txt", "b.txt"]);
        var command = RobocopyArgumentBuilder.Build(new RobocopyOptions { Mode = CopyMode.Mirror }, unit);

        Assert.Equal(@"C:\src", command.Arguments[0]);
        Assert.Equal(@"D:\dst\src", command.Arguments[1]);
        Assert.Equal("a.txt", command.Arguments[2]);
        Assert.Equal("b.txt", command.Arguments[3]);
        Assert.Contains("/E", command.Arguments);
        Assert.DoesNotContain("/MIR", command.Arguments);
        Assert.False(command.RequiresConfirmation);
        Assert.Contains(command.Issues, i => i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public async Task Executor_CollectsReportItems_AndSavesReport()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst");
        var node = await new DirectoryScanner().ScanAsync(src);
        var options = new RobocopyOptions { Threads = 2 };
        var plan = CopyPlanner.Build([node], dst, options);

        var result = await new CopyJobExecutor().ExecuteAsync(plan, options);

        Assert.True(result.Success, result.SummaryText);
        Assert.False(result.ItemsTruncated);
        Assert.Equal(3, result.Items.Count(i => i.Kind == CopyItemKind.NewFile));
        Assert.All(result.Items.Where(i => !i.IsDirectory), i => Assert.Equal("src", i.UnitName));

        var report = ReportBuilder.Build(plan, options, result, DateTime.UtcNow, DateTime.UtcNow);
        Assert.Equal(3, report.Items.Count(i => i.Kind == CopyItemKind.NewFile));
        Assert.False(report.HasFailedItems);
        Assert.NotNull(report.Units[0].SummaryTable);
    }

    [Fact]
    public async Task Executor_WhitelistUnit_CopiesOnlyNamedFiles()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dstretry");
        var options = new RobocopyOptions { Threads = 2 };
        var unit = new CopyUnit(src, Path.Combine(dst, "src"), [], [], 1, 3, IncludeNames: ["b.txt"]);
        var plan = new CopyPlan([unit], [], CopyMode.Copy);

        var result = await new CopyJobExecutor().ExecuteAsync(plan, options);

        Assert.True(result.Success, result.SummaryText);
        Assert.True(File.Exists(Path.Combine(dst, "src", "b.txt")));
        Assert.False(File.Exists(Path.Combine(dst, "src", "a.txt")));
        Assert.False(File.Exists(Path.Combine(dst, "src", "sub", "c.txt")));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception)
        {
            // 忽略清理异常
        }
    }
}
