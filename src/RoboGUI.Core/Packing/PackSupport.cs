using System.Runtime.InteropServices;

namespace RoboGUI.Core.Packing;

public enum PackSupport
{
    Packable = 0,
    HasAlternateDataStream,
    Encrypted,
    Sparse,
    ReparsePoint,
    Unreadable,
}

/// <summary>判断文件能否走"打包传输"通道（只处理普通文件：数据 + 时间 + 属性）。</summary>
public static class PackSupportChecker
{
    public static PackSupport Check(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Encrypted) != 0)
            {
                return PackSupport.Encrypted;
            }

            if ((attributes & FileAttributes.SparseFile) != 0)
            {
                return PackSupport.Sparse;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return PackSupport.ReparsePoint;
            }

            if (HasExtraDataStreams(path))
            {
                return PackSupport.HasAlternateDataStream;
            }

            return PackSupport.Packable;
        }
        catch (Exception)
        {
            return PackSupport.Unreadable;
        }
    }

    public static string Describe(PackSupport support) => support switch
    {
        PackSupport.Packable => "普通文件",
        PackSupport.HasAlternateDataStream => "带有备用数据流 (ADS)",
        PackSupport.Encrypted => "EFS 加密文件",
        PackSupport.Sparse => "稀疏文件",
        PackSupport.ReparsePoint => "符号链接/重解析点",
        _ => "无法读取",
    };

    /// <summary>枚举文件的所有数据流；除默认流 "::$DATA" 之外还有其它流即视为带 ADS。</summary>
    private static bool HasExtraDataStreams(string path)
    {
        const int StreamInfoStandard = 0;
        const int BufferSize = 8 + (260 + 36) * 2; // LARGE_INTEGER StreamSize + WCHAR cStreamName[MAX_PATH + 36]

        var buffer = Marshal.AllocHGlobal(BufferSize);
        try
        {
            var handle = FindFirstStreamW(path, StreamInfoStandard, buffer, 0);
            if (handle == new IntPtr(-1))
            {
                return false;
            }

            try
            {
                do
                {
                    var name = Marshal.PtrToStringUni(IntPtr.Add(buffer, 8)) ?? string.Empty;
                    if (!string.Equals(name, "::$DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                while (FindNextStreamW(handle, buffer));
            }
            finally
            {
                FindClose(handle);
            }

            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstStreamW(string lpFileName, int infoLevel, IntPtr lpFindStreamData, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(IntPtr hFindStream, IntPtr lpFindStreamData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr hFindFile);
}
