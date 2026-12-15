namespace RoboGUI.Core;

public static class DiskSpace
{
    /// <summary>尝试获取路径所在盘的可用空间（本地盘）；网络路径或获取失败返回 null。</summary>
    public static long? TryGetFreeBytes(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return null;
            }

            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
