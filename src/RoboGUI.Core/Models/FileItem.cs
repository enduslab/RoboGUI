using CommunityToolkit.Mvvm.ComponentModel;

namespace RoboGUI.Core.Models;

/// <summary>文件列表中的一项。默认选中；用户取消勾选后会进入所属目录的排除集。</summary>
public sealed partial class FileItem : ObservableObject
{
    public FileItem(string name, string fullPath, long length, DateTime lastWriteTimeUtc)
    {
        Name = name;
        FullPath = fullPath;
        Length = length;
        LastWriteTimeUtc = lastWriteTimeUtc;
    }

    public string Name { get; }

    public string FullPath { get; }

    public long Length { get; }

    public DateTime LastWriteTimeUtc { get; }

    public string SizeText => SizeFormatter.Format(Length);

    public string ModifiedText => LastWriteTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    [ObservableProperty]
    private bool _isSelected = true;
}
