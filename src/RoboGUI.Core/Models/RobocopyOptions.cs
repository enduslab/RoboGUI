using CommunityToolkit.Mvvm.ComponentModel;
using RoboGUI.Core.Models;

namespace RoboGUI.Core.Models;

/// <summary>生成 robocopy 参数所用的全部选项。</summary>
public sealed partial class RobocopyOptions : ObservableObject
{
    /// <summary>拷贝方式：复制（/E）或镜像（/MIR，会删除目标多余内容）。</summary>
    [ObservableProperty]
    private CopyMode _mode = CopyMode.Copy;

    /// <summary>目标结构：目标\源名\... 或 目标\...。</summary>
    [ObservableProperty]
    private DestinationMode _destination = DestinationMode.IncludeSourceName;

    /// <summary>/MT 线程数（1-128）。</summary>
    [ObservableProperty]
    private int _threads = 16;

    /// <summary>/R 重试次数。robocopy 默认 1000000，必须显式收紧。</summary>
    [ObservableProperty]
    private int _retries = 2;

    /// <summary>/W 重试等待秒数。robocopy 默认 30。</summary>
    [ObservableProperty]
    private int _waitSeconds = 2;

    /// <summary>/XJ 跳过联接点。</summary>
    [ObservableProperty]
    private bool _skipJunctions = true;

    /// <summary>/V 详细输出（报告里"跳过"统计依赖它）。</summary>
    [ObservableProperty]
    private bool _verbose = true;

    /// <summary>/FP /BYTES /TS 输出完整路径、字节数、时间戳。</summary>
    [ObservableProperty]
    private bool _outputDetail = true;

    /// <summary>/DCOPY:DAT 保留目录时间戳。</summary>
    [ObservableProperty]
    private bool _preserveDirectoryTimestamps = true;

    /// <summary>/L 仅列出（预演）。</summary>
    [ObservableProperty]
    private bool _dryRun;

    /// <summary>小文件聚合通道（M5 实现，当前仅占位）。</summary>
    [ObservableProperty]
    private bool _usePacking;

    public RobocopyOptions Clone() => new()
    {
        Mode = Mode,
        Destination = Destination,
        Threads = Threads,
        Retries = Retries,
        WaitSeconds = WaitSeconds,
        SkipJunctions = SkipJunctions,
        Verbose = Verbose,
        OutputDetail = OutputDetail,
        PreserveDirectoryTimestamps = PreserveDirectoryTimestamps,
        DryRun = DryRun,
        UsePacking = UsePacking,
    };
}
