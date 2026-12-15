using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoboGUI.Core.Jobs;

/// <summary>暂停断点的落盘存储：%LOCALAPPDATA%\RoboGUI\paused\&lt;id&gt;.json。</summary>
public static class PausedJobStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RoboGUI",
        "paused");

    public static string Save(PausedJob job, string? root = null)
    {
        var directory = string.IsNullOrWhiteSpace(root) ? DefaultRoot : root;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, job.Id + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(job, JsonOptions));
        return path;
    }

    public static void Delete(string id, string? root = null)
    {
        try
        {
            var directory = string.IsNullOrWhiteSpace(root) ? DefaultRoot : root;
            var path = Path.Combine(directory, id + ".json");
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 删除失败不影响使用
        }
    }

    /// <summary>列出所有暂停断点，按暂停时间倒序。</summary>
    public static IReadOnlyList<PausedJob> List(string? root = null)
    {
        var directory = string.IsNullOrWhiteSpace(root) ? DefaultRoot : root;
        var result = new List<PausedJob>();

        try
        {
            if (!Directory.Exists(directory))
            {
                return result;
            }

            foreach (var file in Directory.GetFiles(directory, "*.json"))
            {
                try
                {
                    var job = JsonSerializer.Deserialize<PausedJob>(File.ReadAllText(file), JsonOptions);
                    if (job is not null)
                    {
                        result.Add(job);
                    }
                }
                catch (Exception)
                {
                    // 跳过损坏的断点文件
                }
            }
        }
        catch (Exception)
        {
            // 读取失败返回已读取的部分
        }

        return result.OrderByDescending(j => j.PausedAtUtc).ToList();
    }
}
