using System.Text.Json;
using System.Text.Json.Serialization;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Models;

namespace RoboGUI.Core.Settings;

public enum AppTheme
{
    Light = 0,
    Dark = 1,
}

/// <summary>界面记忆的最近一次输入与选项。</summary>
public sealed class AppSettings
{
    public string SourcePath { get; set; } = string.Empty;

    public string DestPath { get; set; } = string.Empty;

    public CopyMode Mode { get; set; } = CopyMode.Copy;

    public DestinationMode Destination { get; set; } = DestinationMode.IncludeSourceName;

    public int Threads { get; set; } = 16;

    public int Retries { get; set; } = 2;

    public int WaitSeconds { get; set; } = 2;

    public bool SkipJunctions { get; set; } = true;

    public bool Verbose { get; set; } = true;

    public bool OutputDetail { get; set; } = true;

    public bool PreserveDirectoryTimestamps { get; set; } = true;

    public bool UsePacking { get; set; }

    public AppTheme Theme { get; set; } = AppTheme.Light;

    public UiLanguage Language { get; set; } = UiLanguage.Zh;
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RoboGUI",
        "settings.json");

    public static AppSettings Load(string? path = null)
    {
        try
        {
            var file = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
            if (!File.Exists(file))
            {
                return new AppSettings();
            }

            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), JsonOptions) ?? new AppSettings();
        }
        catch (Exception)
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        try
        {
            var file = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
            var directory = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(file, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (Exception)
        {
            // 设置保存失败不影响使用
        }
    }
}
