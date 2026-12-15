using RoboGUI.Core.Models;
using RoboGUI.Core.Robocopy;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class RobocopyArgumentBuilderTests
{
    private static CopyUnit Unit(params string[] excludedFiles) => new(
        @"C:\src",
        @"D:\dst\src",
        excludedFiles,
        [],
        10,
        1024);

    [Fact]
    public void DefaultOptions_ProduceSafeArguments()
    {
        var command = RobocopyArgumentBuilder.Build(new RobocopyOptions(), Unit());

        Assert.Equal(@"C:\src", command.Arguments[0]);
        Assert.Equal(@"D:\dst\src", command.Arguments[1]);
        Assert.Contains("/E", command.Arguments);
        Assert.Contains("/COPY:DAT", command.Arguments);
        Assert.Contains("/R:2", command.Arguments);
        Assert.Contains("/W:2", command.Arguments);
        Assert.Contains("/MT:16", command.Arguments);
        Assert.Contains("/XJ", command.Arguments);
        Assert.Contains("/V", command.Arguments);
        Assert.False(command.RequiresConfirmation);
        Assert.False(command.HasErrors);
    }

    [Fact]
    public void Mirror_MarksRequiresConfirmation()
    {
        var options = new RobocopyOptions { Mode = CopyMode.Mirror };
        var command = RobocopyArgumentBuilder.Build(options, Unit());

        Assert.Contains("/MIR", command.Arguments);
        Assert.DoesNotContain("/E", command.Arguments);
        Assert.True(command.RequiresConfirmation);
    }

    [Fact]
    public void DryRun_AddsListOnlySwitch()
    {
        var options = new RobocopyOptions { DryRun = true };
        var command = RobocopyArgumentBuilder.Build(options, Unit());

        Assert.Contains("/L", command.Arguments);
    }

    [Fact]
    public void ExcludedFiles_FollowSingleXfSwitch()
    {
        var command = RobocopyArgumentBuilder.Build(
            new RobocopyOptions(),
            Unit(@"C:\src\a\skip.txt", @"C:\src\b\skip2.txt"));

        var index = command.Arguments.ToList().IndexOf("/XF");
        Assert.True(index > 0);
        Assert.Equal(@"C:\src\a\skip.txt", command.Arguments[index + 1]);
        Assert.Equal(@"C:\src\b\skip2.txt", command.Arguments[index + 2]);
    }

    [Fact]
    public void ThreadsOne_DoesNotEmitMt()
    {
        var options = new RobocopyOptions { Threads = 1 };
        var command = RobocopyArgumentBuilder.Build(options, Unit());

        Assert.DoesNotContain("/MT:1", command.Arguments);
    }



    [Fact]
    public void TooManyExclusions_ReportError()
    {
        var many = Enumerable.Range(0, 900).Select(i => @"C:\src\dir\" + new string('x', 40) + i + ".txt").ToArray();
        var command = RobocopyArgumentBuilder.Build(new RobocopyOptions(), Unit(many));

        Assert.True(command.HasErrors);
    }


    [Fact]
    public void CommandLineText_QuotesPathsWithSpaces()
    {
        var unit = new CopyUnit(@"C:\my src", @"D:\my dst", [], [], 1, 1);
        var command = RobocopyArgumentBuilder.Build(new RobocopyOptions(), unit);

        Assert.StartsWith("robocopy \"C:\\my src\" \"D:\\my dst\"", command.CommandLineText);
    }
}
