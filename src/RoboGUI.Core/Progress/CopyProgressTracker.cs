using RoboGUI.Core.Robocopy;

namespace RoboGUI.Core.Progress;

public sealed record CopyProgressSnapshot(
    long TotalBytes,
    long TotalFiles,
    long CopiedBytes,
    long SkippedBytes,
    long InFlightBytes,
    long CopiedFiles,
    long SkippedFiles,
    long FailedFiles,
    string? CurrentFile,
    double BytesPerSecond,
    TimeSpan Elapsed,
    TimeSpan? Remaining,
    double Percent,
    int UnitIndex,
    int UnitCount,
    string UnitName)
{
    /// <summary>已处理的字节（已复制 + 已跳过 + 在途估算），用于百分比。</summary>
    public long DoneBytes => Math.Min(TotalBytes, CopiedBytes + SkippedBytes + InFlightBytes);
}

/// <summary>
/// 汇总解析结果与进程 I/O 写入量，产出进度、速度、剩余时间。
/// 线程安全：runner 的输出回调与 I/O 轮询、界面取快照可能来自不同线程。
/// </summary>
public sealed class CopyProgressTracker
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(4);

    private readonly object _gate = new();
    private readonly Queue<(DateTime Time, long Bytes)> _samples = new();

    private long _totalBytes;
    private long _totalFiles;
    private int _unitCount;

    private long _copiedBytes;
    private long _copiedFiles;
    private long _skippedBytes;
    private long _skippedFiles;
    private long _failedFiles;

    private long _unitCopiedBytes;
    private long _unitCopiedFiles;
    private long _unitTotalBytes;
    private long _unitWriteBytes;

    private string? _currentFile;
    private DateTime _jobStart;
    private int _unitIndex;
    private string _unitName = string.Empty;
    private double _smoothedRate;

    public long CopiedBytes
    {
        get { lock (_gate) { return _copiedBytes; } }
    }

    public long CopiedFiles
    {
        get { lock (_gate) { return _copiedFiles; } }
    }

    public long SkippedFiles
    {
        get { lock (_gate) { return _skippedFiles; } }
    }

    public long FailedFiles
    {
        get { lock (_gate) { return _failedFiles; } }
    }

    public long UnitCopiedBytes
    {
        get { lock (_gate) { return _unitCopiedBytes; } }
    }

    public long UnitCopiedFiles
    {
        get { lock (_gate) { return _unitCopiedFiles; } }
    }

    public void BeginJob(long totalBytes, long totalFiles, int unitCount, DateTime now)
    {
        lock (_gate)
        {
            _totalBytes = Math.Max(0, totalBytes);
            _totalFiles = Math.Max(0, totalFiles);
            _unitCount = unitCount;
            _jobStart = now;
            _smoothedRate = 0;
            _samples.Clear();
        }
    }

    public void BeginUnit(int index, string name, long unitBytes, DateTime now)
    {
        lock (_gate)
        {
            _unitIndex = index + 1;
            _unitName = name;
            _unitTotalBytes = Math.Max(0, unitBytes);
            _unitCopiedBytes = 0;
            _unitCopiedFiles = 0;
            _unitWriteBytes = 0;
            _currentFile = null;
            _samples.Clear();
            _samples.Enqueue((now, TransferBytesLocked));
        }
    }

    public void SetCurrentFile(string? file)
    {
        lock (_gate)
        {
            _currentFile = file;
        }
    }

    /// <summary>robocopy 进程累计写入字节数（本单元内从 0 开始）。</summary>
    public void OnProcessWrite(long cumulativeBytes, DateTime now)
    {
        lock (_gate)
        {
            if (cumulativeBytes > _unitWriteBytes)
            {
                _unitWriteBytes = cumulativeBytes;
                AddSampleLocked(now);
            }
        }
    }

    public void OnFileEvent(RobocopyFileLine? line, DateTime now)
    {
        if (line is null || line.IsDirectory)
        {
            return;
        }

        lock (_gate)
        {
            if (RobocopyLogParser.IsCopiedKind(line.Kind))
            {
                _copiedBytes += line.Bytes;
                _copiedFiles++;
                _unitCopiedBytes += line.Bytes;
                _unitCopiedFiles++;
            }
            else if (RobocopyLogParser.IsSkippedKind(line.Kind))
            {
                _skippedBytes += line.Bytes;
                _skippedFiles++;
            }
            else if (line.Kind is CopyItemKind.Failed or CopyItemKind.Mismatch)
            {
                _failedFiles++;
                return;
            }
            else
            {
                return;
            }

            AddSampleLocked(now);
        }
    }

    public CopyProgressSnapshot Snapshot(DateTime now)
    {
        lock (_gate)
        {
            var inFlight = Math.Clamp(_unitWriteBytes - _unitCopiedBytes, 0, Math.Max(0, _unitTotalBytes - _unitCopiedBytes));
            var done = Math.Min(_totalBytes, _copiedBytes + _skippedBytes + inFlight);

            PruneSamplesLocked(now);
            var rate = ComputeRateLocked(now, TransferBytesLocked);

            var elapsed = now - _jobStart;
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }

            TimeSpan? remaining = null;
            if (rate > 1 && done < _totalBytes)
            {
                remaining = TimeSpan.FromSeconds((_totalBytes - done) / rate);
            }

            double percent;
            if (_totalBytes > 0)
            {
                percent = Math.Clamp(done * 100.0 / _totalBytes, 0, 100);
            }
            else if (_totalFiles > 0)
            {
                percent = Math.Clamp((_copiedFiles + _skippedFiles) * 100.0 / _totalFiles, 0, 100);
            }
            else
            {
                percent = 100;
            }

            return new CopyProgressSnapshot(
                _totalBytes,
                _totalFiles,
                _copiedBytes,
                _skippedBytes,
                inFlight,
                _copiedFiles,
                _skippedFiles,
                _failedFiles,
                _currentFile,
                rate,
                elapsed,
                remaining,
                percent,
                _unitIndex,
                _unitCount,
                _unitName);
        }
    }

    private void AddSampleLocked(DateTime now)
    {
        _samples.Enqueue((now, TransferBytesLocked));
    }

    /// <summary>
    /// 速度计算用的"已传输字节"：已解析的复制字节 + 进程已写入但尚未解析成文件行的字节。
    /// 采样与速度计算必须用同一个口径（且单调不降），否则窗口基线会大于当前值，速度被算成 0。
    /// </summary>
    private long TransferBytesLocked => _copiedBytes + Math.Max(0, _unitWriteBytes - _unitCopiedBytes);

    private void PruneSamplesLocked(DateTime now)
    {
        while (_samples.Count > 1 && now - _samples.Peek().Time > Window)
        {
            _samples.Dequeue();
        }
    }

    private double ComputeRateLocked(DateTime now, long transferBytes)
    {
        if (_samples.Count < 2)
        {
            return _smoothedRate;
        }

        var baseline = _samples.Peek();
        var seconds = (now - baseline.Time).TotalSeconds;
        if (seconds <= 0.05)
        {
            return _smoothedRate;
        }

        var delta = transferBytes - baseline.Bytes;
        if (delta <= 0)
        {
            // 窗口内没有新数据（目标枚举、单元切换、短暂停顿）：保持上一次的速度，
            // 不让它衰减成 0——否则界面上的当前速度与剩余时间会一直显示"—"。
            return _smoothedRate;
        }

        var raw = delta / seconds;
        _smoothedRate = _smoothedRate <= 0 ? raw : (_smoothedRate * 0.6) + (raw * 0.4);
        return _smoothedRate;
    }
}
