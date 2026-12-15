using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Scanning;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class CopyPlannerTests : IDisposable
{
    private readonly string _root;

    public CopyPlannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "robogui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "a"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "b"));
        Directory.CreateDirectory(Path.Combine(_root, "dst"));
        File.WriteAllText(Path.Combine(_root, "src", "root.txt"), "r");
        File.WriteAllText(Path.Combine(_root, "src", "a", "a1.txt"), "a1");
        File.WriteAllText(Path.Combine(_root, "src", "a", "a2.txt"), "a2");
        File.WriteAllText(Path.Combine(_root, "src", "b", "b1.txt"), "b1");
    }

    private string Src => Path.Combine(_root, "src");

    private string Dst => Path.Combine(_root, "dst");

    [Fact]
    public async Task DefaultPlan_KeepsSourceFolderName()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        var plan = CopyPlanner.Build([root], Dst, new RobocopyOptions());

        Assert.False(plan.HasErrors);
        var unit = Assert.Single(plan.Units);
        Assert.Equal(Path.Combine(Dst, "src"), unit.DestRoot);
        Assert.Equal(4, unit.FileCount);
        Assert.Empty(unit.ExcludedFiles);
        Assert.Empty(unit.ExcludedDirs);
    }

    [Fact]
    public async Task FlattenPlan_PutsContentsIntoDestination()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        var options = new RobocopyOptions { Destination = DestinationMode.FlattenContents };
        var plan = CopyPlanner.Build([root], Dst, options);

        var unit = Assert.Single(plan.Units);
        Assert.Equal(Dst, unit.DestRoot);
    }

    [Fact]
    public async Task UncheckedSubDirectory_BecomesXdEntry()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        var b = root.Children.Single(c => c.Name == "b");
        b.SetSelection(SelectionState.Unchecked);

        var plan = CopyPlanner.Build([root], Dst, new RobocopyOptions());

        var unit = Assert.Single(plan.Units);
        Assert.Contains(Path.Combine(Src, "b"), unit.ExcludedDirs);
        Assert.Equal(3, unit.FileCount);
    }

    [Fact]
    public async Task UncheckedSingleFile_BecomesXfEntry()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        var a = root.Children.Single(c => c.Name == "a");
        await new DirectoryScanner().LoadFilesAsync(a, 100);
        a.Files.Single(f => f.Name == "a1.txt").IsSelected = false;

        var plan = CopyPlanner.Build([root], Dst, new RobocopyOptions());

        var unit = Assert.Single(plan.Units);
        Assert.Contains(Path.Combine(Src, "a", "a1.txt"), unit.ExcludedFiles);
        Assert.Equal(3, unit.FileCount);
    }

    [Fact]
    public async Task FullyUncheckedSource_ProducesNoUnits()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        root.SetSelection(SelectionState.Unchecked);

        var plan = CopyPlanner.Build([root], Dst, new RobocopyOptions());

        Assert.Empty(plan.Units);
    }

    [Fact]
    public async Task DestinationInsideSource_IsAnError()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        var options = new RobocopyOptions { Destination = DestinationMode.FlattenContents };

        var plan = CopyPlanner.Build([root], Path.Combine(Src, "inner"), options);

        Assert.True(plan.HasErrors);
    }

    [Fact]
    public async Task Scan_CountsFilesAndBytesPerDirectory()
    {
        var root = await new DirectoryScanner().ScanAsync(Src);
        var a = root.Children.Single(c => c.Name == "a");

        Assert.Equal(1, root.DirectFileCount);
        Assert.Equal(2, a.DirectFileCount);
        Assert.Equal(2, root.Children.Count);
        Assert.True(root.DirectBytes > 0);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception)
        {
            // 测试清理失败不影响结论
        }
    }
}
