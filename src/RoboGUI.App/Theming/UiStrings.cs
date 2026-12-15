using System.Windows;
using RoboGUI.Core.Localization;

namespace RoboGUI.App.Theming;

/// <summary>把当前语言的文案写入 Application.Resources（键名 Str.*），供 XAML 的 DynamicResource 引用。</summary>
public static class UiStrings
{
    public static void Apply()
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        foreach (var key in Loc.Keys)
        {
            resources["Str." + key] = Loc.Get(key);
        }
    }
}
