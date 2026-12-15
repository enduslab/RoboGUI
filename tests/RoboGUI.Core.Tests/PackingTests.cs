using RoboGUI.Core.Models;
using RoboGUI.Core.Packing;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class PackingTests : IDisposable
{
    private const string UnicodeFile = "中文 名 空格.txt";

    private readonly string _root;
    private readonly DateTime _stamp = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc).AddTicks(1234567);

    public PackingTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "robogui-m5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "sub", "deep"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "empty-dir"));
        Directory.CreateDirectory(Path.Combine(_root, "dst"));
        File.WriteAllText(Path.Combine(_root, "src", "a.txt"), "alpha");
        File.WriteAllText(Path.Combine(_root, "src", "empty.dat"), string.Empty);
        File.WriteAllBytes(Path.Combine(_root, "src", "sub", "bin.dat"), Enumerable.Range(0, 5000).Select(i => (byte)(i * 31)).ToArray());
        File.WriteAllText(Path.Combine(_root, "src", "sub", "deep", UnicodeFile), "unicode content");

        foreach (var file in Directory.GetFiles(Path.Combine(_root, "src"), "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, _stamp);
        }
    }

    private string Src => Path.Combine(_root, "src");

    private string Dst => Path.Combine(_root, "dst");

    [Fact]
    public void PackSupport_PlainFileIsPackable()
    {
        Assert.Equal(PackSupport.Packable, PackSupportChecker.Check(Path.Combine(Src, "a.txt")));
    }

    [Fact]
    public async Task PackCopy_CopiesTree_PreservesContentAndTimestamp()
    {
        var unit = new CopyUnit(Src, Path.Combine(Dst, "src"), [], [], 4, 0);
        var items = new List<ReportItem>();

        var result = await new PackCopyService().CopyAsync(unit, null, items.Add, null, CancellationToken.None);

        Assert.False(result.FellBackToDirect);
        Assert.Null(result.Error);
        Assert.Equal(0, result.FailedFiles);
        Assert.Equal(4, result.CopiedFiles);
        Assert.Equal(0, result.SkippedFiles);

        var destRoot = Path.Combine(Dst, "src");
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(destRoot, "a.txt")));
        Assert.Equal(0, new FileInfo(Path.Combine(destRoot, "empty.dat")).Length);
        Assert.Equal(5000, new FileInfo(Path.Combine(destRoot, "sub", "bin.dat")).Length);
        Assert.Equal("unicode content", File.ReadAllText(Path.Combine(destRoot, "sub", "deep", UnicodeFile)));
        Assert.Equal(_stamp, File.GetLastWriteTimeUtc(Path.Combine(destRoot, "sub", "bin.dat")));
        Assert.Equal(4, items.Count(i => i.Kind == CopyItemKind.NewFile));
        Assert.True(Directory.Exists(Path.Combine(destRoot, "empty-dir")));
        Assert.False(Directory.EnumerateDirectories(destRoot, PackCopyService.StagingPrefix + "*").Any());
    }

    [Fact]
    public async Task PackCopy_SecondRun_SkipsUnchanged_AndCopiesChangedOnly()
    {
        var unit = new CopyUnit(Src, Path.Combine(Dst, "src"), [], [], 4, 0);
        var service = new PackCopyService();

        var first = await service.CopyAsync(unit, null, null, null, CancellationToken.None);
        var second = await service.CopyAsync(unit, null, null, null, CancellationToken.None);

        Assert.Equal(4, first.CopiedFiles);
        Assert.Equal(0, second.CopiedFiles);
        Assert.Equal(4, second.SkippedFiles);

        // 修改一个文件（追加内容改变大小），只应重新传这一个
        File.AppendAllText(Path.Combine(Src, "a.txt"), "changed");
        File.SetLastWriteTimeUtc(Path.Combine(Src, "a.txt"), _stamp.AddSeconds(5));

        var third = await service.CopyAsync(unit, null, null, null, CancellationToken.None);

        Assert.Equal(1, third.CopiedFiles);
        Assert.Equal(3, third.SkippedFiles);
        Assert.Equal("alphachanged", File.ReadAllText(Path.Combine(Dst, "src", "a.txt")));
        Assert.Equal(_stamp.AddSeconds(5), File.GetLastWriteTimeUtc(Path.Combine(Dst, "src", "a.txt")));
    }

    [Fact]
    public async Task PackCopy_AlternateDataStream_FallsBackToDirect()
    {
        var adsTarget = Path.Combine(Src, "a.txt");
        try
        {
            using var ads = new FileStream(adsTarget + ":secret", FileMode.Create, FileAccess.Write);
            ads.WriteByte(1);
        }
        catch (Exception)
        {
            return; // 非 NTFS 环境跳过
        }

        Assert.Equal(PackSupport.HasAlternateDataStream, PackSupportChecker.Check(adsTarget));

        var unit = new CopyUnit(Src, Path.Combine(Dst, "src"), [], [], 4, 0);
        var result = await new PackCopyService().CopyAsync(unit, null, null, null, CancellationToken.None);

        Assert.True(result.FellBackToDirect);
        Assert.Contains("备用数据流", result.FallbackReason);
        Assert.False(Directory.Exists(Path.Combine(Dst, "src")));
    }

    [Fact]
    public async Task Executor_WithPacking_CopiesViaPack_AndSecondRunSkips()
    {
        var node = await new DirectoryScanner().ScanAsync(Src);
        var options = new RobocopyOptions { UsePacking = true };
        var plan = CopyPlanner.Build([node], Dst, options);

        var executor = new CopyJobExecutor();
        var first = await executor.ExecuteAsync(plan, options);

        Assert.True(first.Success, first.SummaryText);
        Assert.Equal(4, first.CopiedFiles);
        Assert.Equal(4, first.Items.Count(i => i.Kind == CopyItemKind.NewFile));
        Assert.True(File.Exists(Path.Combine(Dst, "src", "sub", "deep", UnicodeFile)));
        Assert.Null(first.Outcomes[0].SummaryTable);

        var second = await executor.ExecuteAsync(plan, options);

        Assert.True(second.Success, second.SummaryText);
        Assert.Equal(0, second.CopiedFiles);
        Assert.Equal(4, second.SkippedFiles);
    }

    [Fact]
    public async Task Executor_WithPacking_AdsFileFallsBackToRobocopy()
    {
        var adsTarget = Path.Combine(Src, "a.txt");
        try
        {
            using var ads = new FileStream(adsTarget + ":secret", FileMode.Create, FileAccess.Write);
            ads.WriteByte(1);
        }
        catch (Exception)
        {
            return; // 非 NTFS 环境跳过
        }

        var node = await new DirectoryScanner().ScanAsync(Src);
        var options = new RobocopyOptions { UsePacking = true, Threads = 2 };
        var plan = CopyPlanner.Build([node], Dst, options);

        var result = await new CopyJobExecutor().ExecuteAsync(plan, options);

        Assert.True(result.Success, result.SummaryText);
        Assert.NotNull(result.Outcomes[0].SummaryTable); // 走了 robocopy，有汇总表
        Assert.True(File.Exists(Path.Combine(Dst, "src", "a.txt")));
        Assert.True(File.Exists(Path.Combine(Dst, "src", "sub", "bin.dat")));
        Assert.False(Directory.EnumerateDirectories(Path.Combine(Dst, "src"), PackCopyService.StagingPrefix + "*").Any());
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
