using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using Xunit;

namespace RoboGUI.Core.Tests;

/// <summary>端到端：扫描 → 计划 → 参数 → 真正调用 robocopy，验证文件级排除确实生效。</summary>
public sealed class RobocopyRunnerTests : IDisposable
{
    private readonly string _root;

    public RobocopyRunnerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "robogui-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "sub"));
        Directory.CreateDirectory(Path.Combine(_root, "dst"));
        File.WriteAllText(Path.Combine(_root, "src", "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(_root, "src", "skip.txt"), "skip");
        File.WriteAllText(Path.Combine(_root, "src", "sub", "deep.txt"), "deep");
    }

    [Fact]
    public async Task EndToEnd_ExcludedFileIsNotCopied()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst");

        var scanner = new DirectoryScanner();
        var node = await scanner.ScanAsync(src);
        await scanner.LoadFilesAsync(node, 50);
        node.Files.Single(f => f.Name == "skip.txt").IsSelected = false;

        var plan = CopyPlanner.Build([node], dst, new RobocopyOptions { Threads = 4 });
        var unit = Assert.Single(plan.Units);
        var command = RobocopyArgumentBuilder.Build(new RobocopyOptions { Threads = 4 }, unit);

        var result = await new RobocopyRunner().RunAsync(command);

        Assert.True(result.Success, result.Summary);
        Assert.True(File.Exists(Path.Combine(dst, "src", "keep.txt")));
        Assert.True(File.Exists(Path.Combine(dst, "src", "sub", "deep.txt")));
        Assert.False(File.Exists(Path.Combine(dst, "src", "skip.txt")));
    }

    [Fact]
    public async Task EndToEnd_UncheckedSubDirectoryIsNotCopied()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst");

        var node = await new DirectoryScanner().ScanAsync(src);
        node.Children.Single(c => c.Name == "sub").SetSelection(SelectionState.Unchecked);

        var options = new RobocopyOptions { Threads = 4 };
        var plan = CopyPlanner.Build([node], dst, options);
        var command = RobocopyArgumentBuilder.Build(options, Assert.Single(plan.Units));

        var result = await new RobocopyRunner().RunAsync(command);

        Assert.True(result.Success, result.Summary);
        Assert.True(File.Exists(Path.Combine(dst, "src", "keep.txt")));
        Assert.False(Directory.Exists(Path.Combine(dst, "src", "sub")));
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
