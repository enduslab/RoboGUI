using System.Windows;
using RoboGUI.App.Theming;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Settings;

namespace RoboGUI.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var settings = SettingsStore.Load();
        Loc.SetLanguage(settings.Language);
        UiStrings.Apply();
        ThemeManager.Apply(settings.Theme);
        base.OnStartup(e);
    }
}
