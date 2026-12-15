using System.Windows;
using System.Windows.Media;
using RoboGUI.Core.Settings;

namespace RoboGUI.App.Theming;

/// <summary>状态胶囊的语义类别，决定底色与圆点颜色（XAML 通过 DataTrigger 取值）。</summary>
public enum StatusKind
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3,
}

/// <summary>浅色/深色配色表；通过替换 Application.Resources 中的画刷，DynamicResource 引用会自动更新。</summary>
public static class ThemeManager
{
    private static readonly Dictionary<string, (string Light, string Dark)> Colors = new()
    {
        ["WindowBg"] = ("#F2F4F7", "#12161C"),
        ["CardBg"] = ("#FFFFFF", "#1B212A"),
        ["CardBorder"] = ("#E3E6EB", "#2B333F"),
        ["PanelBg"] = ("#FAFBFC", "#181E26"),
        ["TextPrimary"] = ("#1B2430", "#E6EAF1"),
        ["TextMuted"] = ("#6B7280", "#95A1B1"),
        ["Accent"] = ("#2F6FED", "#5B9BFF"),
        ["AccentHover"] = ("#1F5BD0", "#4A87EA"),
        ["ButtonBg"] = ("#F4F5F7", "#242C36"),
        ["ButtonBorder"] = ("#D5DAE1", "#3A4450"),
        ["ButtonHover"] = ("#E7EAF0", "#2F3945"),
        ["InputBg"] = ("#FFFFFF", "#141A21"),
        ["InputBorder"] = ("#D5DAE1", "#3A4450"),
        ["ProgressTrack"] = ("#E6EAF1", "#2A323D"),
        ["CodeBg"] = ("#FBFCFD", "#141A21"),
        ["WarnBg"] = ("#FEF3C7", "#3B2F17"),
        ["WarnText"] = ("#92400E", "#F2C46B"),
        ["DangerText"] = ("#B42318", "#FF7B72"),
        ["AmberText"] = ("#B45309", "#F0B35E"),
        ["SuccessText"] = ("#15803D", "#56D364"),
        ["NeutralText"] = ("#4B5563", "#A7B1BE"),
        ["SelectionBg"] = ("#DCE8FF", "#2B3E5C"),
        ["SelectionText"] = ("#1B2430", "#FFFFFF"),
        ["HeaderBg"] = ("#EEF1F6", "#222A35"),
        ["AccentSoft"] = ("#EAF1FF", "#1E2A3D"),
        ["SuccessBg"] = ("#E8F6EC", "#16301F"),
        ["DangerBg"] = ("#FDECEA", "#3A1D1B"),
        ["Divider"] = ("#EDF0F4", "#252C36"),
        ["Shadow"] = ("#1A101828", "#59000000"),
    };

    public static void Apply(AppTheme theme)
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        foreach (var (key, colors) in Colors)
        {
            var value = theme == AppTheme.Dark ? colors.Dark : colors.Light;
            resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
    }
}
