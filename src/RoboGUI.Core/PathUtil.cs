namespace RoboGUI.Core;

public static class PathUtil
{
    /// <summary>去掉首尾空白与包裹的引号，并转成绝对路径。非法路径原样返回语义上的空串。</summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var text = path.Trim().Trim('"');
        if (text.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            var full = Path.GetFullPath(text);
            if (full.Length > 3)
            {
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }

            return full;
        }
        catch (Exception)
        {
            return text;
        }
    }

    /// <summary>child 是否等于 parent 或位于 parent 之下。</summary>
    public static bool IsSameOrUnder(string child, string parent)
    {
        var c = Normalize(child);
        var p = Normalize(parent);
        if (c.Length == 0 || p.Length == 0)
        {
            return false;
        }

        if (string.Equals(c, p, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = p.EndsWith(Path.DirectorySeparatorChar) ? p : p + Path.DirectorySeparatorChar;
        return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>取路径的最后一段作为名字；驱动器根返回 "C_"。用于默认目标子目录名。</summary>
    public static string SafeFolderName(string path)
    {
        var p = Normalize(path);
        if (p.Length == 0)
        {
            return string.Empty;
        }

        var name = Path.GetFileName(p);
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        return p.Replace(":", string.Empty).Replace("\\", string.Empty);
    }

    /// <summary>取相对路径（用于 /XF、/XD 与展示）。parent 必须是 child 的祖先。</summary>
    public static string RelativeTo(string child, string parent)
    {
        var c = Normalize(child);
        var p = Normalize(parent);
        if (!IsSameOrUnder(c, p) || string.Equals(c, p, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var prefix = p.EndsWith(Path.DirectorySeparatorChar) ? p : p + Path.DirectorySeparatorChar;
        return c[prefix.Length..];
    }
}
