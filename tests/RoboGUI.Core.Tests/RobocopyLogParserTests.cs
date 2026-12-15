using RoboGUI.Core.Robocopy;
using Xunit;

namespace RoboGUI.Core.Tests;

public sealed class RobocopyLogParserTests
{
    private const string Src = @"E:\myCodePrj\RoboGUI\.tmp2\src";
    private const string Dst = @"E:\myCodePrj\RoboGUI\.tmp2\dst";

    [Fact]
    public void ChineseLine_WithTimestamps_IsParsed()
    {
        var line = $"\t    新文件    \t\t       9 2026/12/15 04:41:07\t{Src}\\new.txt";
        var parsed = RobocopyLogParser.TryParseFileLine(line);

        Assert.NotNull(parsed);
        Assert.Equal(CopyItemKind.NewFile, parsed!.Kind);
        Assert.Equal(9, parsed.Bytes);
        Assert.Equal(@$"{Src}\new.txt", parsed.Path);
        Assert.False(parsed.IsDirectory);
        Assert.True(RobocopyLogParser.IsCopiedKind(parsed.Kind));
    }

    [Theory]
    [InlineData("新文件", CopyItemKind.NewFile)]
    [InlineData("较新的", CopyItemKind.Newer)]
    [InlineData("较旧的", CopyItemKind.Older)]
    [InlineData("已更改的", CopyItemKind.Changed)]
    [InlineData("相同", CopyItemKind.Same)]
    [InlineData("*多余文件", CopyItemKind.Extra)]
    [InlineData("*不匹配", CopyItemKind.Mismatch)]
    [InlineData("失败", CopyItemKind.Failed)]
    public void ChineseStatusTokens_AreMapped(string token, CopyItemKind expected)
    {
        var line = $"\t{token}\t\t      12 2026/12/15 04:41:07\t{Src}\\file.txt";
        var parsed = RobocopyLogParser.TryParseFileLine(line);

        Assert.NotNull(parsed);
        Assert.Equal(expected, parsed!.Kind);
        Assert.Equal(12, parsed.Bytes);
    }

    [Fact]
    public void ChineseLine_WithoutTimestamps_IsParsed()
    {
        var line = $"\t    新文件    \t\t       6\t{Src}\\b\\keep.txt";
        var parsed = RobocopyLogParser.TryParseFileLine(line);

        Assert.NotNull(parsed);
        Assert.Equal(CopyItemKind.NewFile, parsed!.Kind);
        Assert.Equal(6, parsed.Bytes);
    }

    [Theory]
    [InlineData("New File", CopyItemKind.NewFile)]
    [InlineData("Newer", CopyItemKind.Newer)]
    [InlineData("Older", CopyItemKind.Older)]
    [InlineData("Changed", CopyItemKind.Changed)]
    [InlineData("Same", CopyItemKind.Same)]
    [InlineData("*EXTRA File", CopyItemKind.Extra)]
    [InlineData("FAILED", CopyItemKind.Failed)]
    public void EnglishStatusTokens_AreMapped(string token, CopyItemKind expected)
    {
        var line = $"\t   {token}   \t\t    1234 2026/12/15 04:41:07\tC:\\src\\file.txt";
        var parsed = RobocopyLogParser.TryParseFileLine(line);

        Assert.NotNull(parsed);
        Assert.Equal(expected, parsed!.Kind);
        Assert.Equal(1234, parsed.Bytes);
    }

    [Fact]
    public void DirectoryLine_IsMarkedDirectory()
    {
        var line = $"\t                   5\t{Src}\\";
        var parsed = RobocopyLogParser.TryParseFileLine(line);

        Assert.NotNull(parsed);
        Assert.True(parsed!.IsDirectory);
        Assert.Equal(CopyItemKind.Directory, parsed.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("      选项: *.* /V /TS /FP /BYTES /S /E /DCOPY:DA /COPY:DAT /NP /R:2 /W:2")]
    [InlineData("       文件:         6         5         1         0         0         1")]
    [InlineData("   ROBOCOPY     ::     Windows 的可靠文件复制")]
    [InlineData("\t\t\t       速度:               4,352 字节/秒。")]
    public void NonFileLines_AreIgnored(string line)
    {
        Assert.Null(RobocopyLogParser.TryParseFileLine(line));
    }

    [Fact]
    public void SummaryRows_AreParsedByStructure()
    {
        Assert.True(RobocopyLogParser.TryParseSummaryRow("       目录:         2         0         2         0         0         0", out var dirs));
        Assert.Equal([2, 0, 2, 0, 0, 0], dirs);

        Assert.True(RobocopyLogParser.TryParseSummaryRow("       文件:         6         5         1         0         0         1", out var files));
        Assert.Equal([6, 5, 1, 0, 0, 1], files);

        Assert.True(RobocopyLogParser.TryParseSummaryRow("       字节:        86        74        12         0         0         9", out var bytes));
        Assert.Equal([86, 74, 12, 0, 0, 9], bytes);

        var summary = RobocopyLogParser.TryBuildSummary([dirs, files, bytes]);
        Assert.NotNull(summary);
        Assert.Equal(6, summary!.FilesTotal);
        Assert.Equal(5, summary.FilesCopied);
        Assert.Equal(74, summary.BytesCopied);
    }

    [Fact]
    public void SummaryRows_EnglishLabelWithSpace_IsParsed()
    {
        Assert.True(RobocopyLogParser.TryParseSummaryRow("   Files :         6         5         1         0         0         1", out var files));
        Assert.Equal([6, 5, 1, 0, 0, 1], files);
    }

    [Theory]
    [InlineData("                  总数        复制        跳过       不匹配        失败        其他")]
    [InlineData("       时间:   0:00:00   0:00:00                       0:00:00   0:00:00")]
    [InlineData("       速度:               4,352 字节/秒。")]
    public void NonSummaryRows_AreRejected(string line)
    {
        Assert.False(RobocopyLogParser.TryParseSummaryRow(line, out _));
    }
}
