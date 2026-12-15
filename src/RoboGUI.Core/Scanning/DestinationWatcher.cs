namespace RoboGUI.Core.Scanning;

/// <summary>
/// 监视目标目录下被创建/修改的文件：用于显示"当前正在写入的文件"，
/// 以及在取消时为"未完成文件"提供候选清单。失败时静默降级（返回 null）。
/// </summary>
public sealed class DestinationWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly HashSet<string> _touched = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    private DestinationWatcher(string root)
    {
        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };

        _watcher.Created += OnFileEvent;
        _watcher.Changed += OnFileEvent;
        _watcher.Error += (_, _) => Overflowed = true;
        _watcher.EnableRaisingEvents = true;
    }

    public event Action<string>? FileActivity;

    public bool Overflowed { get; private set; }

    public IReadOnlyList<string> TouchedPaths
    {
        get
        {
            lock (_gate)
            {
                return _touched.ToArray();
            }
        }
    }

    /// <summary>尝试创建监视器；目标目录会被确保存在（robocopy 本来也会创建它）。</summary>
    public static DestinationWatcher? TryCreate(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            return new DestinationWatcher(root);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        try
        {
            if (e.FullPath.EndsWith(Path.DirectorySeparatorChar) || e.FullPath.EndsWith(Path.AltDirectorySeparatorChar))
            {
                return;
            }

            lock (_gate)
            {
                _touched.Add(e.FullPath);
            }
        }
        catch (Exception)
        {
            // 事件处理中的异常不能抛到 FSW 线程
            return;
        }

        try
        {
            FileActivity?.Invoke(e.FullPath);
        }
        catch (Exception)
        {
            // 回调异常不影响监视
        }
    }

    public void Dispose()
    {
        try
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }
        catch (Exception)
        {
            // 忽略释放异常
        }
    }
}
