namespace RoboGUI.Core.Models;

/// <summary>源目录到目标目录的映射方式。</summary>
public enum DestinationMode
{
    /// <summary>目标\源文件夹名\...（默认）</summary>
    IncludeSourceName = 0,

    /// <summary>目标\...（把源文件夹里的内容直接铺到目标下）</summary>
    FlattenContents = 1,
}
