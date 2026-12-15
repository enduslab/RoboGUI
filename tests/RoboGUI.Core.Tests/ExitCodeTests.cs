using RoboGUI.Core.Robocopy;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class ExitCodeTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    [InlineData(16, false)]
    public void IsSuccess_FollowsRobocopyContract(int code, bool expected)
    {
        Assert.Equal(expected, ExitCodeInterpreter.IsSuccess(code));
    }

    [Fact]
    public void Describe_ReturnsNonEmptyText()
    {
        foreach (var code in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 16, 99 })
        {
            Assert.False(string.IsNullOrWhiteSpace(ExitCodeInterpreter.Describe(code)));
        }
    }
}

public sealed class PathUtilTests
{
    [Theory]
    [InlineData(@"C:\a\b", @"C:\a", true)]
    [InlineData(@"C:\a\b", @"C:\a\b", true)]
    [InlineData(@"C:\a", @"C:\a\b", false)]
    [InlineData(@"C:\ab", @"C:\a", false)]
    public void IsSameOrUnder_RespectsSeparatorBoundary(string child, string parent, bool expected)
    {
        Assert.Equal(expected, PathUtil.IsSameOrUnder(child, parent));
    }

    [Fact]
    public void Normalize_TrimsTrailingSeparator()
    {
        Assert.Equal(@"C:\a\b", PathUtil.Normalize(@"C:\a\b\"));
    }

    [Fact]
    public void SafeFolderName_HandlesDriveRoot()
    {
        Assert.Equal("C", PathUtil.SafeFolderName(@"C:\"));
    }

    [Fact]
    public void RelativeTo_ReturnsTail()
    {
        Assert.Equal(@"b\c.txt", PathUtil.RelativeTo(@"C:\a\b\c.txt", @"C:\a"));
    }
}
