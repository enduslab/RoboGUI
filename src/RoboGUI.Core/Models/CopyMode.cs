namespace RoboGUI.Core.Models;

/// <summary>robocopy 的拷贝方式。</summary>
public enum CopyMode
{
    /// <summary>/E：复制所有子目录，不删除目标中多余的内容。</summary>
    Copy = 0,

    /// <summary>/MIR：镜像，等价于 /E + /PURGE，会删除目标中源不存在的内容。</summary>
    Mirror = 1,
}
