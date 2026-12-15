using System.Globalization;

namespace RoboGUI.Core.Robocopy;

/// <summary>robocopy 输出的单个文件条目类型。</summary>
public enum CopyItemKind
{
    Unknown = 0,
    NewFile,
    Newer,
    Older,
    Changed,
    Tweaked,
    Same,
    Skipped,
    Extra,
    Mismatch,
    Failed,
    Directory,
}

public sealed record RobocopyFileLine(CopyItemKind Kind, long Bytes, string Path, bool IsDirectory);

/// <summary>robocopy 末尾汇总表（目录/文件/字节 × 总数/复制/跳过/不匹配/失败/其他）。</summary>
public sealed record RobocopySummary(
    long DirsTotal, long DirsCopied, long DirsSkipped, long DirsMismatch, long DirsFailed, long DirsExtras,
    long FilesTotal, long FilesCopied, long FilesSkipped, long FilesMismatch, long FilesFailed, long FilesExtras,
    long BytesTotal, long BytesCopied, long BytesSkipped, long BytesMismatch, long BytesFailed, long BytesExtras);

/// <summary>
/// 解析 robocopy 的控制台输出（配合 /FP /BYTES /TS /V 使用）。
/// 状态词按中英文关键字表映射；汇总表按"首列以冒号结尾 + 6 个数字"的结构解析，不依赖标签文字。
/// </summary>
public static class RobocopyLogParser
{
    private static readonly Dictionary<string, CopyItemKind> StatusTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["new file"] = CopyItemKind.NewFile,
        ["新文件"] = CopyItemKind.NewFile,
        ["newer"] = CopyItemKind.Newer,
        ["较新的"] = CopyItemKind.Newer,
        ["older"] = CopyItemKind.Older,
        ["较旧的"] = CopyItemKind.Older,
        ["changed"] = CopyItemKind.Changed,
        ["已更改的"] = CopyItemKind.Changed,
        ["已更改"] = CopyItemKind.Changed,
        ["same"] = CopyItemKind.Same,
        ["相同"] = CopyItemKind.Same,
        ["tweaked"] = CopyItemKind.Tweaked,
        ["已调整"] = CopyItemKind.Tweaked,
        ["微调"] = CopyItemKind.Tweaked,
        ["extra file"] = CopyItemKind.Extra,
        ["多余文件"] = CopyItemKind.Extra,
        ["mismatch"] = CopyItemKind.Mismatch,
        ["mismatched"] = CopyItemKind.Mismatch,
        ["不匹配"] = CopyItemKind.Mismatch,
        ["failed"] = CopyItemKind.Failed,
        ["失败"] = CopyItemKind.Failed,
        ["skipped"] = CopyItemKind.Skipped,
        ["已跳过"] = CopyItemKind.Skipped,
    };

    public static bool IsCopiedKind(CopyItemKind kind) => kind is
        CopyItemKind.NewFile or CopyItemKind.Newer or CopyItemKind.Older or CopyItemKind.Changed or CopyItemKind.Tweaked or CopyItemKind.Unknown;

    public static bool IsSkippedKind(CopyItemKind kind) => kind is
        CopyItemKind.Same or CopyItemKind.Extra or CopyItemKind.Skipped;

    /// <summary>解析形如 [状态][制表符][大小][时间戳][制表符][完整路径] 的文件行。</summary>
    public static RobocopyFileLine? TryParseFileLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var text = line.TrimEnd();
        var lastTab = text.LastIndexOf('\t');
        if (lastTab < 0)
        {
            return null;
        }

        var path = text[(lastTab + 1)..].Trim().Trim('"');
        if (!LooksLikeAbsolutePath(path))
        {
            return null;
        }

        var head = text[..lastTab];
        var tokens = head.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        var firstNumber = -1;
        for (var i = 0; i < tokens.Length; i++)
        {
            if (TryParseCount(tokens[i], out _))
            {
                firstNumber = i;
                break;
            }
        }

        if (firstNumber < 0)
        {
            // 只有数字的话也可能是目录行（以反斜杠结尾且没有状态词）
            if (path.EndsWith('\\') || path.EndsWith('/'))
            {
                return new RobocopyFileLine(CopyItemKind.Directory, 0, path, true);
            }

            return null;
        }

        if (path.EndsWith('\\') || path.EndsWith('/'))
        {
            return new RobocopyFileLine(CopyItemKind.Directory, 0, path, true);
        }

        TryParseCount(tokens[firstNumber], out var bytes);
        var status = string.Join(' ', tokens.Take(firstNumber)).Trim().TrimStart('*').Trim();
        var kind = status.Length == 0
            ? CopyItemKind.Unknown
            : StatusTokens.TryGetValue(status, out var mapped) ? mapped : CopyItemKind.Unknown;

        return new RobocopyFileLine(kind, bytes, path, false);
    }

    /// <summary>
    /// 解析汇总表的一行（如 "文件:   6  5  1  0  0  1"）。成功时返回 6 个数字。
    /// 英文版标签列与冒号之间有空格（"Files :"），一并兼容。
    /// </summary>
    public static bool TryParseSummaryRow(string? line, out long[] values)
    {
        values = [];
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var rawTokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var hasStandaloneColon = rawTokens.Contains(":");
        var tokens = rawTokens.Where(t => t != ":").ToArray();

        if (tokens.Length != 7 || (!tokens[0].EndsWith(':') && !hasStandaloneColon))
        {
            return false;
        }

        var parsed = new long[6];
        for (var i = 0; i < 6; i++)
        {
            if (!TryParseCount(tokens[i + 1], out parsed[i]))
            {
                return false;
            }
        }

        values = parsed;
        return true;
    }

    public static RobocopySummary? TryBuildSummary(IReadOnlyList<long[]> rows)
    {
        if (rows.Count < 3)
        {
            return null;
        }

        var d = rows[0];
        var f = rows[1];
        var b = rows[2];
        return new RobocopySummary(d[0], d[1], d[2], d[3], d[4], d[5], f[0], f[1], f[2], f[3], f[4], f[5], b[0], b[1], b[2], b[3], b[4], b[5]);
    }

    private static bool LooksLikeAbsolutePath(string path)
    {
        if (path.Length == 0)
        {
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        return path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');
    }

    private static bool TryParseCount(string token, out long value)
    {
        var cleaned = token.Replace(",", string.Empty).Replace(".", string.Empty).Trim();
        return long.TryParse(cleaned, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
