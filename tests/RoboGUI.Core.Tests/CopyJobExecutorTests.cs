using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Progress;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class CopyJobExecutorTests : IDisposable
{
    private readonly string _root;

    public CopyJobExecutorTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "robogui-m3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "sub"));
        Directory.CreateDirectory(Path.Combine(_root, "dst"));
        File.WriteAllText(Path.Combine(_root, "src", "a.txt"), "aaa");
        File.WriteAllText(Path.Combine(_root, "src", "b.txt"), "bbb");
        File.WriteAllText(Path.Combine(_root, "src", "sub", "c.txt"), "ccc");
    }

    private sealed class CollectingProgress : IProgress<CopyProgressSnapshot>
    {
        private readonly object _gate = new();
        public List<CopyProgressSnapshot> Items { get; } = [];

        public void Report(CopyProgressSnapshot value)
        {
            lock (_gate)
            {
                Items.Add(value);
            }
        }

        public CopyProgressSnapshot Last
        {
            get
            {
                lock (_gate)
                {
                    return Items[^1];
                }
            }
        }
    }

    [Fact]
    public async Task Execute_CopiesFiles_AndReportsCompleteProgress()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst");
        var node = await new DirectoryScanner().ScanAsync(src);
        var options = new RobocopyOptions { Threads = 2 };
        var plan = CopyPlanner.Build([node], dst, options);

        var progress = new CollectingProgress();
        var result = await new CopyJobExecutor().ExecuteAsync(plan, options, progress);

        Assert.True(result.Success, result.SummaryText);
        Assert.Equal(3, result.CopiedFiles);
        Assert.Equal(plan.Bytes, result.CopiedBytes);
        Assert.True(File.Exists(Path.Combine(dst, "src", "a.txt")));
        Assert.True(File.Exists(Path.Combine(dst, "src", "sub", "c.txt")));

        var outcome = Assert.Single(result.Outcomes);
        Assert.NotNull(outcome.SummaryTable);
        Assert.Equal(3, outcome.SummaryTable!.FilesTotal);
        Assert.Equal(3, outcome.SummaryTable.FilesCopied);

        Assert.NotEmpty(progress.Items);
        Assert.Equal(100, progress.Last.Percent);
        Assert.True(progress.Items.All(p => p.Percent >= 0 && p.Percent <= 100));
    }

    [Fact]
    public async Task Execute_SecondRun_SkipsIdenticalFiles()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst");
        var node = await new DirectoryScanner().ScanAsync(src);
        var options = new RobocopyOptions { Threads = 2 };
        var plan = CopyPlanner.Build([node], dst, options);

        var executor = new CopyJobExecutor();
        var first = await executor.ExecuteAsync(plan, options);
        var second = await executor.ExecuteAsync(plan, options);

        Assert.True(first.Success, first.SummaryText);
        Assert.True(second.Success, second.SummaryText);
        Assert.Equal(0, second.CopiedFiles);
        Assert.Equal(3, second.SkippedFiles);
        Assert.Equal(0, second.CopiedBytes);
    }

    [Fact]
    public void Cleanup_RemovesOnlyUncompletedTouchedFiles()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst", "src");
        Directory.CreateDirectory(dst);
        var doneDst = Path.Combine(dst, "a.txt");
        var partialDst = Path.Combine(dst, "b.txt");
        var orphanDst = Path.Combine(dst, "orphan.txt");
        File.WriteAllText(doneDst, "aaa");
        File.WriteAllText(partialDst, "bb");  // 模拟只写了一半（robocopy 预分配时长度会相等，所以按完成清单判断）
        File.WriteAllText(orphanDst, "zzz");

        var unit = new CopyUnit(src, dst, [], [], 2, 6);
        var touched = new[] { doneDst, partialDst, orphanDst };
        var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(src, "a.txt") };

        var removed = PartialFileCleaner.Cleanup(unit, touched, completed);

        Assert.Single(removed);
        Assert.True(File.Exists(doneDst));
        Assert.False(File.Exists(partialDst));
        Assert.True(File.Exists(orphanDst));
    }

    [Fact]
    public async Task DestinationWatcher_ReportsCreatedFile()
    {
        var watchRoot = Path.Combine(_root, "watch");
        Directory.CreateDirectory(Path.Combine(watchRoot, "sub"));
        using var watcher = DestinationWatcher.TryCreate(watchRoot);
        Assert.NotNull(watcher);

        var target = Path.Combine(watchRoot, "sub", "x.txt");
        File.WriteAllText(target, "hello");

        var found = false;
        for (var i = 0; i < 80 && !found; i++)
        {
            found = watcher!.TouchedPaths.Any(p => p.EndsWith("x.txt", StringComparison.OrdinalIgnoreCase));
            if (!found)
            {
                await Task.Delay(50);
            }
        }

        Assert.True(found, "FSW 未在 4 秒内报告新建文件");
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
