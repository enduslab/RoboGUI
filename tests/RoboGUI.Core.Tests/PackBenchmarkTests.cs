using System.Diagnostics;
using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using Xunit;
using Xunit.Abstractions;

namespace RoboGUI.Core.Tests;

/// <summary>设置环境变量 ROBOGUI_BENCH=1 才会真正执行的基准对比（默认空跑，避免拖慢常规测试）。</summary>
public sealed class PackBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public PackBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task Compare_Robocopy_Vs_Pack_ForManySmallFiles()
    {
        if (Environment.GetEnvironmentVariable("ROBOGUI_BENCH") != "1")
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "robogui-bench-" + Guid.NewGuid().ToString("N"));

        try
        {
            const int dirsCount = 60;
            const int filesPerDir = 50;
            const int fileSize = 2048;
            var totalFiles = dirsCount * filesPerDir;

            var src = Path.Combine(root, "src");
            var random = new Random(42);
            for (var d = 0; d < dirsCount; d++)
            {
                var dir = Path.Combine(src, $"d{d:000}");
                Directory.CreateDirectory(dir);
                for (var f = 0; f < filesPerDir; f++)
                {
                    var bytes = new byte[fileSize];
                    random.NextBytes(bytes);
                    File.WriteAllBytes(Path.Combine(dir, $"f{f:000}.bin"), bytes);
                }
            }

            var node = await new DirectoryScanner().ScanAsync(src);
            _output.WriteLine($"files={totalFiles}, {fileSize} B each, total={(long)totalFiles * fileSize / 1024} KB");

            var rcOptions = new RobocopyOptions { Threads = 16 };
            var rcPlan = CopyPlanner.Build([node], Path.Combine(root, "dst-rc"), rcOptions);
            var watch = Stopwatch.StartNew();
            var rcResult = await new CopyJobExecutor().ExecuteAsync(rcPlan, rcOptions);
            watch.Stop();
            _output.WriteLine($"robocopy /MT:16 : {watch.Elapsed.TotalSeconds:0.000}s  success={rcResult.Success}  copied={rcResult.CopiedFiles}");
            Assert.True(rcResult.Success, rcResult.SummaryText);

            var packOptions = new RobocopyOptions { UsePacking = true };
            var packPlan = CopyPlanner.Build([node], Path.Combine(root, "dst-pack"), packOptions);
            watch.Restart();
            var packResult = await new CopyJobExecutor().ExecuteAsync(packPlan, packOptions);
            watch.Stop();
            _output.WriteLine($"pack (TAR+SHA256): {watch.Elapsed.TotalSeconds:0.000}s  success={packResult.Success}  copied={packResult.CopiedFiles}");
            Assert.True(packResult.Success, packResult.SummaryText);
            Assert.Equal(totalFiles, packResult.CopiedFiles);
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (Exception)
            {
                // 忽略清理异常
            }
        }
    }
}
