using RoboGUI.Core.Jobs;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using RoboGUI.Core.Settings;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class WorkflowTests : IDisposable
{
    private readonly string _root;

    public WorkflowTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "robogui-m6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        Directory.CreateDirectory(Path.Combine(_root, "dst"));
        File.WriteAllText(Path.Combine(_root, "src", "a.txt"), "aaa");
        File.WriteAllText(Path.Combine(_root, "src", "b.txt"), "bbb");
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var path = Path.Combine(_root, "settings.json");
        var settings = new AppSettings
        {
            SourcePath = @"C:\src",
            DestPath = @"D:\dst",
            Mode = CopyMode.Mirror,
            Destination = DestinationMode.FlattenContents,
            Threads = 32,
            Retries = 5,
            WaitSeconds = 10,
            SkipJunctions = false,
            UsePacking = true,
        };

        SettingsStore.Save(settings, path);
        var loaded = SettingsStore.Load(path);

        Assert.Equal(@"C:\src", loaded.SourcePath);
        Assert.Equal(@"D:\dst", loaded.DestPath);
        Assert.Equal(CopyMode.Mirror, loaded.Mode);
        Assert.Equal(DestinationMode.FlattenContents, loaded.Destination);
        Assert.Equal(32, loaded.Threads);
        Assert.Equal(5, loaded.Retries);
        Assert.Equal(10, loaded.WaitSeconds);
        Assert.False(loaded.SkipJunctions);
        Assert.True(loaded.UsePacking);
    }

    [Fact]
    public void Settings_MissingOrBroken_ReturnsDefaults()
    {
        var missing = SettingsStore.Load(Path.Combine(_root, "nope.json"));
        Assert.Equal(16, missing.Threads);
        Assert.Equal(CopyMode.Copy, missing.Mode);

        var broken = Path.Combine(_root, "broken.json");
        File.WriteAllText(broken, "{ not json");
        var loaded = SettingsStore.Load(broken);
        Assert.Equal(16, loaded.Threads);
    }

    [Fact]
    public void ReportStore_PrunesOldArchives_AndListsNewestFirst()
    {
        var runsRoot = Path.Combine(_root, "runs");

        for (var i = 0; i < 5; i++)
        {
            ReportStore.Save(
                new CopyReport
                {
                    StartedAtUtc = DateTime.UtcNow.AddMinutes(i),
                    FinishedAtUtc = DateTime.UtcNow.AddMinutes(i),
                    CopiedFiles = i,
                    Success = true,
                    Sources = [@"C:\src"],
                },
                [],
                [],
                runsRoot,
                keepRuns: 3);
            Thread.Sleep(5);
        }

        Assert.Equal(3, Directory.GetDirectories(runsRoot).Length);

        var list = ReportStore.List(runsRoot);

        Assert.Equal(3, list.Count);
        Assert.True(list[0].StartedLocal >= list[1].StartedLocal);
        Assert.True(list[1].StartedLocal >= list[2].StartedLocal);
    }

    [Fact]
    public async Task Executor_DryRun_ListsWouldBeFilesWithoutWriting()
    {
        var src = Path.Combine(_root, "src");
        var dst = Path.Combine(_root, "dst");
        var node = await new DirectoryScanner().ScanAsync(src);
        var options = new RobocopyOptions { DryRun = true, Threads = 2 };
        var plan = CopyPlanner.Build([node], dst, options);

        var result = await new CopyJobExecutor().ExecuteAsync(plan, options);

        Assert.True(result.Success, result.SummaryText);
        Assert.False(File.Exists(Path.Combine(dst, "src", "a.txt")));
        Assert.False(File.Exists(Path.Combine(dst, "src", "b.txt")));
        Assert.Contains(result.Items, i => i.Kind == CopyItemKind.NewFile && i.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Items, i => i.Kind == CopyItemKind.NewFile && i.Path.EndsWith("b.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PausedJobStore_SaveListDelete_RoundTrip()
    {
        var root = Path.Combine(_root, "paused");
        var unit = new CopyUnit(
            @"C:\src\a",
            @"D:\dst\a",
            [@"C:\src\a\x.txt"],
            [@"C:\src\a\sub"],
            3,
            300,
            ["f1.txt", "f2.txt"]);
        var job = new PausedJob
        {
            StartedAtUtc = DateTime.UtcNow,
            PausedAtUtc = DateTime.UtcNow,
            DestPath = @"D:\dst",
            CompletedFiles = 2,
            CompletedBytes = 200,
            RemainingFiles = 3,
            RemainingBytes = 300,
            Units = [PausedUnit.From(unit)],
            Options = new RobocopyOptions
            {
                Threads = 8,
                UsePacking = true,
                Mode = CopyMode.Mirror,
            },
        };

        PausedJobStore.Save(job, root);
        var loaded = Assert.Single(PausedJobStore.List(root));

        Assert.Equal(@"D:\dst", loaded.DestPath);
        Assert.Equal(2, loaded.CompletedFiles);
        Assert.Equal(8, loaded.Options.Threads);
        Assert.True(loaded.Options.UsePacking);
        Assert.Equal(CopyMode.Mirror, loaded.Options.Mode);

        var restored = Assert.Single(loaded.Units).ToCopyUnit();
        Assert.Equal(@"C:\src\a", restored.SourceRoot);
        Assert.Equal(@"D:\dst\a", restored.DestRoot);
        Assert.Equal([@"C:\src\a\x.txt"], restored.ExcludedFiles);
        Assert.Equal([@"C:\src\a\sub"], restored.ExcludedDirs);
        Assert.Equal(["f1.txt", "f2.txt"], restored.IncludeNames!);
        Assert.Equal(3, restored.FileCount);
        Assert.Contains("剩余 3 个文件", loaded.DetailText);

        PausedJobStore.Delete(job.Id, root);
        Assert.Empty(PausedJobStore.List(root));
    }

    [Fact]
    public async Task Resume_RemainingUnit_SkipsAlreadyCopiedFiles()
    {
        var src = Path.Combine(_root, "src");
        var destRoot = Path.Combine(_root, "dstresume");
        var stamp = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // 模拟暂停前已复制完 a.txt（时间戳与源一致）
        File.SetLastWriteTimeUtc(Path.Combine(src, "a.txt"), stamp);
        File.SetLastWriteTimeUtc(Path.Combine(src, "b.txt"), stamp);
        Directory.CreateDirectory(Path.Combine(destRoot, "src"));
        File.Copy(Path.Combine(src, "a.txt"), Path.Combine(destRoot, "src", "a.txt"), overwrite: true);
        File.SetLastWriteTimeUtc(Path.Combine(destRoot, "src", "a.txt"), stamp);

        var node = await new DirectoryScanner().ScanAsync(src);
        var options = new RobocopyOptions { Threads = 2 };
        var plan = CopyPlanner.Build([node], destRoot, options);

        var result = await new CopyJobExecutor().ExecuteAsync(plan, options);

        Assert.True(result.Success, result.SummaryText);
        Assert.Equal(1, result.CopiedFiles);
        Assert.Equal(1, result.SkippedFiles);
        Assert.Equal("aaa", File.ReadAllText(Path.Combine(destRoot, "src", "a.txt")));
        Assert.Equal("bbb", File.ReadAllText(Path.Combine(destRoot, "src", "b.txt")));
    }

    [Fact]
    public void Settings_ThemeAndLanguage_RoundTrip()
    {
        var path = Path.Combine(_root, "settings-theme.json");
        SettingsStore.Save(new AppSettings { Theme = AppTheme.Dark, Language = UiLanguage.En }, path);
        var loaded = SettingsStore.Load(path);

        Assert.Equal(AppTheme.Dark, loaded.Theme);
        Assert.Equal(UiLanguage.En, loaded.Language);
    }

    [Fact]
    public void Localization_SwitchesTextsAndRestoresChinese()
    {
        try
        {
            Loc.SetLanguage(UiLanguage.En);
            Assert.Equal("Copy options", Loc.Get("Options.Title"));
            Assert.Equal("Failed", ReportExporter.KindText(CopyItemKind.Failed));
            Assert.Equal("All files copied successfully", ExitCodeInterpreter.Describe(1));
        }
        finally
        {
            Loc.SetLanguage(UiLanguage.Zh);
        }

        Assert.Equal("新增", ReportExporter.KindText(CopyItemKind.NewFile));
        Assert.Equal("拷贝选项", Loc.Get("Options.Title"));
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
