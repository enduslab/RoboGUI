using RoboGUI.Core.Progress;
using RoboGUI.Core.Robocopy;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class CopyProgressTrackerTests
{
    private static readonly DateTime T0 = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    private static CopyProgressTracker CreateStarted()
    {
        var tracker = new CopyProgressTracker();
        tracker.BeginJob(1000, 4, 1, T0);
        tracker.BeginUnit(0, "src", 1000, T0);
        return tracker;
    }

    [Fact]
    public void FileEvents_UpdateCopiedAndSkippedCounters()
    {
        var tracker = CreateStarted();

        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 300, @"C:\src\a", false), T0.AddSeconds(1));
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.Same, 100, @"C:\src\b", false), T0.AddSeconds(1.1));

        var snapshot = tracker.Snapshot(T0.AddSeconds(1.2));

        Assert.Equal(300, snapshot.CopiedBytes);
        Assert.Equal(1, snapshot.CopiedFiles);
        Assert.Equal(100, snapshot.SkippedBytes);
        Assert.Equal(1, snapshot.SkippedFiles);
        Assert.Equal(40, snapshot.Percent);
    }

    [Fact]
    public void ProcessWrites_ContributeInFlightBytes()
    {
        var tracker = CreateStarted();

        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 300, @"C:\src\a", false), T0.AddSeconds(1));
        tracker.OnProcessWrite(800, T0.AddSeconds(2));

        var snapshot = tracker.Snapshot(T0.AddSeconds(2));

        Assert.Equal(500, snapshot.InFlightBytes);
        Assert.Equal(800, snapshot.DoneBytes);
        Assert.Equal(80, snapshot.Percent);
    }

    [Fact]
    public void InFlightBytes_AreClampedToUnitRemaining()
    {
        var tracker = CreateStarted();

        tracker.OnProcessWrite(5000, T0.AddSeconds(2));

        var snapshot = tracker.Snapshot(T0.AddSeconds(2));
        Assert.Equal(1000, snapshot.InFlightBytes);
        Assert.Equal(1000, snapshot.DoneBytes);
        Assert.Equal(100, snapshot.Percent);
    }

    [Fact]
    public void FailedAndMismatch_DoNotCountAsProgress()
    {
        var tracker = CreateStarted();

        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.Failed, 400, @"C:\src\a", false), T0.AddSeconds(1));
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.Mismatch, 400, @"C:\src\b", false), T0.AddSeconds(1));

        var snapshot = tracker.Snapshot(T0.AddSeconds(2));

        Assert.Equal(0, snapshot.CopiedBytes);
        Assert.Equal(2, snapshot.FailedFiles);
        Assert.Equal(0, snapshot.Percent);
    }

    [Fact]
    public void RateAndRemaining_AreComputedFromSamples()
    {
        var tracker = CreateStarted();
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 200, @"C:\src\a", false), T0.AddSeconds(1));
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 200, @"C:\src\b", false), T0.AddSeconds(2));

        var snapshot = tracker.Snapshot(T0.AddSeconds(2));

        Assert.True(snapshot.BytesPerSecond > 50, $"rate={snapshot.BytesPerSecond}");
        Assert.NotNull(snapshot.Remaining);
        Assert.True(snapshot.Remaining!.Value.TotalSeconds > 0);
        Assert.Equal(2, snapshot.CopiedFiles);
    }

    [Fact]
    public void Rate_StaysPositive_WhenParsedBytesCatchUpWithWrites()
    {
        // 回归：采样与速度计算若用不同口径（采样把本单元已解析字节算两遍），
        // 窗口基线会大于当前传输值，速度被算成 0，界面上的速度/剩余时间变成"—"。
        var tracker = CreateStarted();

        tracker.OnProcessWrite(600, T0.AddSeconds(1));
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 500, @"C:\src\a", false), T0.AddSeconds(2));
        tracker.OnProcessWrite(700, T0.AddSeconds(6));
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 100, @"C:\src\b", false), T0.AddSeconds(7));
        tracker.OnProcessWrite(900, T0.AddSeconds(8));

        var snapshot = tracker.Snapshot(T0.AddSeconds(8.5));

        Assert.True(snapshot.BytesPerSecond > 1, $"rate={snapshot.BytesPerSecond}");
        Assert.NotNull(snapshot.Remaining);
    }

    [Fact]
    public void Rate_HoldsLastValue_WhenNoNewBytesArrive()
    {
        // 回归：窗口内没有新字节时保持上一次的速度，而不是衰减成 0。
        var tracker = CreateStarted();

        tracker.OnProcessWrite(600, T0.AddSeconds(1));
        var first = tracker.Snapshot(T0.AddSeconds(2));
        Assert.True(first.BytesPerSecond > 0, $"rate={first.BytesPerSecond}");

        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 0, @"C:\src\empty1", false), T0.AddSeconds(6));
        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.NewFile, 0, @"C:\src\empty2", false), T0.AddSeconds(6.5));
        var later = tracker.Snapshot(T0.AddSeconds(7));

        Assert.Equal(first.BytesPerSecond, later.BytesPerSecond);
    }

    [Fact]
    public void DirectoryLines_AreIgnored()
    {
        var tracker = CreateStarted();

        tracker.OnFileEvent(new RobocopyFileLine(CopyItemKind.Directory, 0, @"C:\src\", true), T0.AddSeconds(1));

        var snapshot = tracker.Snapshot(T0.AddSeconds(1));
        Assert.Equal(0, snapshot.CopiedFiles);
    }

    [Fact]
    public void ZeroByteJob_ReportsHundredPercent()
    {
        var tracker = new CopyProgressTracker();
        tracker.BeginJob(0, 0, 1, T0);
        tracker.BeginUnit(0, "empty", 0, T0);

        var snapshot = tracker.Snapshot(T0.AddSeconds(1));
        Assert.Equal(100, snapshot.Percent);
    }
}
