using RoboGUI.Core.Localization;

namespace RoboGUI.Core.Robocopy;

/// <summary>robocopy 退出码解释：0-7 均为成功（按位组合），≥8 表示至少一个文件失败。</summary>
public static class ExitCodeInterpreter
{
    public static bool IsSuccess(int exitCode) => exitCode is >= 0 and < 8;

    public static string Describe(int exitCode) => exitCode switch
    {
        0 => Loc.Get("Exit.0"),
        1 => Loc.Get("Exit.1"),
        2 => Loc.Get("Exit.2"),
        3 => Loc.Get("Exit.3"),
        4 => Loc.Get("Exit.4"),
        5 => Loc.Get("Exit.5"),
        6 => Loc.Get("Exit.6"),
        7 => Loc.Get("Exit.7"),
        8 => Loc.Get("Exit.8"),
        16 => Loc.Get("Exit.16"),
        _ => exitCode > 8 ? Loc.Get("Exit.FailMany") : Loc.Get("Exit.Unknown"),
    };
}
