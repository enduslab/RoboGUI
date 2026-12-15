using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RoboGUI.App.Theming;
using RoboGUI.Core;
using RoboGUI.Core.Jobs;
using RoboGUI.Core.Localization;
using RoboGUI.Core.Models;
using RoboGUI.Core.Planning;
using RoboGUI.Core.Progress;
using RoboGUI.Core.Reporting;
using RoboGUI.Core.Robocopy;
using RoboGUI.Core.Scanning;
using RoboGUI.Core.Settings;

namespace RoboGUI.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly DirectoryScanner _scanner = new();
    private readonly CopyJobExecutor _executor = new();
    private readonly Progress<CopyProgressSnapshot> _progressHandler;
    private readonly StringBuilder _logBuffer = new();
    private readonly DispatcherTimer _logTimer;
    private readonly DispatcherTimer _selectionTimer;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _runCts;
    private bool _rebuildingRows;
    private bool _pauseRequested;
    private Task? _activeRunTask;
    private CopyPlan? _lastPlan;
    private RobocopyOptions? _lastOptions;

    public MainViewModel()
    {
        Options.PropertyChanged += (_, _) => OnOptionsChanged();
        _progressHandler = new Progress<CopyProgressSnapshot>(ApplyProgress);
        ApplySettings(SettingsStore.Load());
        RefreshArchives();
        RefreshPausedJobs();

        _logTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _logTimer.Tick += (_, _) =>
        {
            _logTimer.Stop();
            FlushLog();
        };

        _selectionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _selectionTimer.Tick += (_, _) =>
        {
            _selectionTimer.Stop();
            UpdateSelectionSummary();
            RebuildPlan();
        };
    }

    public RobocopyOptions Options { get; } = new();

    public ObservableCollection<DirNode> Roots { get; } = [];

    public ObservableCollection<DirNode> VisibleRows { get; } = [];

    public ObservableCollection<FileItem> VisibleFiles { get; } = [];

    public ObservableCollection<ValidationIssue> Issues { get; } = [];

    public int[] ThreadChoices { get; } = [1, 2, 4, 8, 16, 32, 64];

    public int[] RetryChoices { get; } = [0, 1, 2, 3, 5, 10];

    public int[] WaitChoices { get; } = [1, 2, 5, 10, 30];

    public string[] LanguageOptions { get; } = ["中文", "English"];

    [ObservableProperty]
    private bool _isDarkMode;

    [ObservableProperty]
    private int _languageIndex;

    partial void OnIsDarkModeChanged(bool value)
    {
        ThemeManager.Apply(value ? AppTheme.Dark : AppTheme.Light);
    }

    partial void OnLanguageIndexChanged(int value)
    {
        var language = value == 1 ? UiLanguage.En : UiLanguage.Zh;
        if (Loc.Current == language)
        {
            return;
        }

        Loc.SetLanguage(language);
        UiStrings.Apply();
        RefreshLocalizedTexts();
    }

    private void RefreshLocalizedTexts()
    {
        if (!IsBusy)
        {
            SetStatus(Loc.Get("Status.Initial"));
        }

        RebuildPlan();
        UpdateSelectionSummary();
        RefreshPausedJobs();
        RefreshArchives();
    }

    [ObservableProperty]
    private string _sourcePath = string.Empty;

    [ObservableProperty]
    private string _destPath = string.Empty;

    [ObservableProperty]
    private string _status = Loc.Get("Status.Initial");

    [ObservableProperty]
    private StatusKind _statusKind = StatusKind.Info;

    /// <summary>统一设置状态文案与语义类别（状态胶囊的底色由 StatusKind 决定）。</summary>
    private void SetStatus(string text, StatusKind kind = StatusKind.Info)
    {
        Status = text;
        StatusKind = kind;
    }

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isNotBusy = true;

    [ObservableProperty]
    private bool _isMirrorMode;

    [ObservableProperty]
    private bool _isMirrorConfirmed;

    [ObservableProperty]
    private DirNode? _currentDir;

    [ObservableProperty]
    private string _commandText = Loc.Get("Command.None");

    [ObservableProperty]
    private string _logText = string.Empty;

    [ObservableProperty]
    private string _selectionSummary = Loc.Get("Status.SelectionEmpty");

    [ObservableProperty]
    private string _planSummary = Loc.Get("Plan.None");

    [ObservableProperty]
    private string _filePanelTitle = Loc.Get("FilePanel.None");

    [ObservableProperty]
    private string _filePanelInfo = string.Empty;

    [ObservableProperty]
    private string _fileFilter = string.Empty;

    [ObservableProperty]
    private int _fileLimit = 200;

    [ObservableProperty]
    private bool _showProgress;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _progressTitle = string.Empty;

    [ObservableProperty]
    private string _progressPercentText = "0%";

    [ObservableProperty]
    private string _progressBytesText = string.Empty;

    [ObservableProperty]
    private string _speedText = string.Empty;

    [ObservableProperty]
    private string _etaText = string.Empty;

    [ObservableProperty]
    private string _currentFileText = string.Empty;

    [ObservableProperty]
    private string _progressCountsText = string.Empty;

    /// <summary>当前速度（字节/秒），供进度区的沙粒流动画使用（速度为 0 时颗粒静止）。</summary>
    [ObservableProperty]
    private double _speedBytesPerSecond;

    /// <summary>进度标题右侧的"作业单元 n / N"胶囊文案；为空时隐藏。</summary>
    [ObservableProperty]
    private string _progressUnitText = string.Empty;

    public bool HasProgressUnit => !string.IsNullOrEmpty(ProgressUnitText);

    partial void OnProgressUnitTextChanged(string value) => OnPropertyChanged(nameof(HasProgressUnit));

    public int CopyModeIndex
    {
        get => (int)Options.Mode;
        set
        {
            if (value is < 0 or > 1 || Options.Mode == (CopyMode)value)
            {
                return;
            }

            Options.Mode = (CopyMode)value;
            IsMirrorMode = Options.Mode == CopyMode.Mirror;
            OnPropertyChanged();
        }
    }

    public int DestinationModeIndex
    {
        get => (int)Options.Destination;
        set
        {
            if (value is < 0 or > 1 || Options.Destination == (DestinationMode)value)
            {
                return;
            }

            Options.Destination = (DestinationMode)value;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private async Task BrowseSourceAsync()
    {
        var dialog = new OpenFolderDialog { Title = Loc.Get("Path.Source"), Multiselect = false };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        SourcePath = dialog.FolderName;
        await LoadSourceAsync();
    }

    [RelayCommand]
    private void BrowseDest()
    {
        var dialog = new OpenFolderDialog { Title = Loc.Get("Path.Dest"), Multiselect = false };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        DestPath = dialog.FolderName;
        RebuildPlan();
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        if (!string.IsNullOrWhiteSpace(SourcePath))
        {
            await LoadSourceAsync();
        }
    }

    [RelayCommand]
    private void ToggleExpand(DirNode? node)
    {
        if (node is null)
        {
            return;
        }

        node.IsExpanded = !node.IsExpanded;
        RebuildRows();
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var root in Roots)
        {
            root.SetSelection(SelectionState.Checked);
        }

        RebuildRows();
        UpdateSelectionSummary();
        RebuildPlan();
    }

    [RelayCommand]
    private void UnselectAll()
    {
        foreach (var root in Roots)
        {
            root.SetSelection(SelectionState.Unchecked);
        }

        RebuildRows();
        UpdateSelectionSummary();
        RebuildPlan();
    }

    [RelayCommand]
    private async Task ShowMoreFilesAsync()
    {
        if (CurrentDir is null)
        {
            return;
        }

        FileLimit += 200;
        await LoadFilesAsync(CurrentDir);
    }

    [RelayCommand]
    private async Task ShowAllFilesAsync()
    {
        if (CurrentDir is null)
        {
            return;
        }

        FileLimit = int.MaxValue;
        await LoadFilesAsync(CurrentDir);
    }

    [RelayCommand]
    private void SelectAllFiles()
    {
        foreach (var file in VisibleFiles)
        {
            file.IsSelected = true;
        }
    }

    [RelayCommand]
    private void UnselectAllFiles()
    {
        foreach (var file in VisibleFiles)
        {
            file.IsSelected = false;
        }
    }

    [RelayCommand]
    private void CopyCommandLine()
    {
        try
        {
            Clipboard.SetText(CommandText);
            SetStatus(Loc.Get("Status.CommandCopied"), StatusKind.Success);
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("Status.CommandCopyFailed", ex.Message), StatusKind.Error);
        }
    }

    public event Action<CopyReport>? ReportCompleted;

    [ObservableProperty]
    private CopyReport? _lastReport;

    [ObservableProperty]
    private string _lastReportFolder = string.Empty;

    [ObservableProperty]
    private bool _hasLastReport;

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var plan = CopyPlanner.Build(Roots, DestPath, Options);
        ApplyPlan(plan);

        if (plan.HasErrors)
        {
            SetStatus(Loc.Get("Status.PreflightFailed"), StatusKind.Error);
            return;
        }

        if (plan.RequiresConfirmation && !IsMirrorConfirmed)
        {
            SetStatus(Loc.Get("Status.MirrorConfirmRequired"), StatusKind.Warning);
            return;
        }

        if (plan.Units.Count == 0)
        {
            SetStatus(Loc.Get("Status.NothingToCopy"), StatusKind.Warning);
            return;
        }

        await RunPlanAsync(plan, Options);
    }

    /// <summary>用上次的计划与选项构造"只重试失败项"的新计划（由报告窗口触发）。</summary>
    [RelayCommand]
    private async Task RetryFailedAsync(CopyReport? report)
    {
        if (IsBusy || report is null || _lastPlan is null || _lastOptions is null)
        {
            return;
        }

        var retryPlan = RetryPlanner.Build(_lastPlan, report.Items);
        if (retryPlan is null || retryPlan.Units.Count == 0)
        {
            SetStatus(Loc.Get("Status.NoFailedRetry"), StatusKind.Warning);
            return;
        }

        var options = _lastOptions.Clone();
        options.Mode = CopyMode.Copy;
        options.DryRun = false;
        options.UsePacking = false;
        await RunPlanAsync(retryPlan, options);
    }

    public ObservableCollection<RunArchive> RecentRuns { get; } = [];

    /// <summary>底部操作栏左侧的"上次运行"提示（取归档列表里最近的一次）。</summary>
    [ObservableProperty]
    private string _lastRunText = string.Empty;

    [ObservableProperty]
    private bool _hasLastRun;

    public event Action<CopyReport>? ArchiveReportRequested;

    [ObservableProperty]
    private RunArchive? _selectedArchive;

    /// <summary>预演（/L）：只列出将复制/跳过的内容，不写入任何文件，也不要求镜像确认。</summary>
    [RelayCommand]
    private async Task PreviewAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var plan = CopyPlanner.Build(Roots, DestPath, Options);
        ApplyPlan(plan);

        if (plan.HasErrors)
        {
            SetStatus(Loc.Get("Status.PreflightFailed"), StatusKind.Error);
            return;
        }

        if (plan.Units.Count == 0)
        {
            SetStatus(Loc.Get("Status.NothingToPreview"), StatusKind.Warning);
            return;
        }

        var options = Options.Clone();
        options.DryRun = true;
        options.UsePacking = false;
        await RunPlanAsync(plan, options);
    }

    [RelayCommand]
    private void RefreshArchives()
    {
        RecentRuns.Clear();
        foreach (var archive in ReportStore.List())
        {
            RecentRuns.Add(archive);
        }

        var latest = RecentRuns.FirstOrDefault();
        HasLastRun = latest is not null;
        LastRunText = latest is null ? string.Empty : Loc.Format("Run.LastRun", latest.StartedText, latest.ResultText);
    }

    [RelayCommand]
    private void OpenSelectedArchive()
    {
        if (SelectedArchive is null)
        {
            return;
        }

        var report = ReportStore.LoadReport(SelectedArchive.Folder);
        if (report is null)
        {
            SetStatus(Loc.Get("Status.ArchiveLoadFailed"), StatusKind.Error);
            RefreshArchives();
            return;
        }

        ArchiveReportRequested?.Invoke(report);
    }

    private void ApplySettings(AppSettings settings)
    {
        SourcePath = settings.SourcePath ?? string.Empty;
        DestPath = settings.DestPath ?? string.Empty;

        Options.Mode = settings.Mode;
        Options.Destination = settings.Destination;
        Options.Threads = ThreadChoices.Contains(settings.Threads) ? settings.Threads : 16;
        Options.Retries = RetryChoices.Contains(settings.Retries) ? settings.Retries : 2;
        Options.WaitSeconds = WaitChoices.Contains(settings.WaitSeconds) ? settings.WaitSeconds : 2;
        Options.SkipJunctions = settings.SkipJunctions;
        Options.Verbose = settings.Verbose;
        Options.OutputDetail = settings.OutputDetail;
        Options.PreserveDirectoryTimestamps = settings.PreserveDirectoryTimestamps;
        Options.UsePacking = settings.UsePacking;
        IsMirrorMode = Options.Mode == CopyMode.Mirror;
        IsDarkMode = settings.Theme == AppTheme.Dark;
        LanguageIndex = settings.Language == UiLanguage.En ? 1 : 0;
    }

    public void SaveSettings()
    {
        SettingsStore.Save(new AppSettings
        {
            SourcePath = SourcePath,
            DestPath = DestPath,
            Mode = Options.Mode,
            Destination = Options.Destination,
            Threads = Options.Threads,
            Retries = Options.Retries,
            WaitSeconds = Options.WaitSeconds,
            SkipJunctions = Options.SkipJunctions,
            Verbose = Options.Verbose,
            OutputDetail = Options.OutputDetail,
            PreserveDirectoryTimestamps = Options.PreserveDirectoryTimestamps,
            UsePacking = Options.UsePacking,
            Theme = IsDarkMode ? AppTheme.Dark : AppTheme.Light,
            Language = LanguageIndex == 1 ? UiLanguage.En : UiLanguage.Zh,
        });
    }

    public ObservableCollection<PausedJob> PausedJobs { get; } = [];

    [ObservableProperty]
    private bool _hasPausedJobs;

    /// <summary>是否有一个正在执行的拷贝（预演也算在内）。</summary>
    public bool IsCopyRunning => _runCts is not null && _activeRunTask is { IsCompleted: false };

    /// <summary>
    /// 窗口关闭时调用：如果正在拷贝，则请求暂停并等待断点保存完成（最多等待 timeout）。
    /// 预演 `/L` 不保存断点（按取消处理）。返回是否确实在处理一个运行中的拷贝任务。
    /// </summary>
    public async Task<bool> PauseAndWaitAsync(TimeSpan timeout)
    {
        var task = _activeRunTask;
        if (task is null || task.IsCompleted || _runCts is null)
        {
            return false;
        }

        if (_lastOptions?.DryRun == true)
        {
            _pauseRequested = false;
            SetStatus(Loc.Get("Status.StoppingPreview"), StatusKind.Warning);
        }
        else
        {
            _pauseRequested = true;
            SetStatus(Loc.Get("Status.PausingClose"), StatusKind.Warning);
        }

        _runCts.Cancel();

        try
        {
            await Task.WhenAny(task, Task.Delay(timeout)).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 取消除任务本身的异常由 RunPlanAsync 内部处理
        }

        return true;
    }

    /// <summary>暂停：终止当前正在执行的拷贝（含清理未完成文件），并保存断点。</summary>
    [RelayCommand]
    private void Pause()
    {
        if (!IsBusy || _runCts is null)
        {
            return;
        }

        _pauseRequested = true;
        SetStatus(Loc.Get("Status.Pausing"), StatusKind.Warning);
        _runCts.Cancel();
    }

    [RelayCommand]
    private async Task ResumePausedAsync(PausedJob? job)
    {
        if (IsBusy || job is null)
        {
            return;
        }

        var units = job.Units.Select(u => u.ToCopyUnit()).ToList();
        PausedJobStore.Delete(job.Id);
        RefreshPausedJobs();

        if (units.Count == 0)
        {
            SetStatus(Loc.Get("Status.ResumeNothing"), StatusKind.Warning);
            return;
        }

        var options = job.Options;
        options.DryRun = false;
        var plan = new CopyPlan(units, [], options.Mode);
        await RunPlanAsync(plan, options);
    }

    [RelayCommand]
    private void DiscardPaused(PausedJob? job)
    {
        if (job is null)
        {
            return;
        }

        PausedJobStore.Delete(job.Id);
        RefreshPausedJobs();
        SetStatus(Loc.Get("Status.Discarded"));
    }

    private void RefreshPausedJobs()
    {
        PausedJobs.Clear();
        foreach (var job in PausedJobStore.List())
        {
            PausedJobs.Add(job);
        }

        HasPausedJobs = PausedJobs.Count > 0;
    }

    private PausedJob BuildPausedJob(CopyPlan plan, RobocopyOptions options, CopyJobResult result, DateTime startedAtUtc)
    {
        var remainingStart = result.Outcomes.Count;
        if (result.Outcomes.Count > 0 && result.Outcomes[^1].Cancelled)
        {
            remainingStart = result.Outcomes.Count - 1;
        }

        remainingStart = Math.Clamp(remainingStart, 0, Math.Max(0, plan.Units.Count - 1));
        var remaining = plan.Units.Skip(remainingStart).Select(PausedUnit.From).ToList();
        var snapshot = options.Clone();
        snapshot.DryRun = false;

        return new PausedJob
        {
            StartedAtUtc = startedAtUtc,
            PausedAtUtc = DateTime.UtcNow,
            DestPath = DestPath,
            CompletedFiles = result.CopiedFiles,
            CompletedBytes = result.CopiedBytes,
            RemainingFiles = remaining.Sum(u => (long)u.FileCount),
            RemainingBytes = remaining.Sum(u => u.Bytes),
            Units = remaining,
            Options = snapshot,
        };
    }

    private Task RunPlanAsync(CopyPlan plan, RobocopyOptions options)
    {
        var task = RunPlanCoreAsync(plan, options);
        _activeRunTask = task;
        return task;
    }

    private async Task RunPlanCoreAsync(CopyPlan plan, RobocopyOptions options)
    {
        _lastPlan = plan;
        _lastOptions = options.Clone();
        _pauseRequested = false;

        var startedAtUtc = DateTime.UtcNow;
        var logLines = new List<string>();
        _runCts = new CancellationTokenSource();
        IsBusy = true;
        IsNotBusy = false;
        ShowProgress = true;
        ResetProgress(plan);
        AppendLog(string.Empty);
        AppendLog($"==== {DateTime.Now:HH:mm:ss} {(options.DryRun ? "DRY RUN /L" : "START")} ====");

        CopyReport? report = null;

        void Log(string line)
        {
            logLines.Add(line);
            AppendLog(line);
        }

        try
        {
            var result = await _executor.ExecuteAsync(plan, options, _progressHandler, Log, _runCts.Token);

            foreach (var outcome in result.Outcomes)
            {
                var suffix = outcome.CleanedPartialFiles > 0 ? $"，已清理 {outcome.CleanedPartialFiles} 个未完成文件" : string.Empty;
                Log($"[{outcome.Unit.Name}] {outcome.Summary}{suffix}");
            }

            Log("== " + result.SummaryText);
            CurrentFileText = string.Empty;
            ProgressUnitText = string.Empty;
            SpeedText = Loc.Get("Progress.SpeedNone");
            SpeedBytesPerSecond = 0;
            ProgressCountsText = Loc.Format("Progress.Counts", result.CopiedFiles, result.SkippedFiles, result.FailedFiles);

            if (result.Cancelled && _pauseRequested)
            {
                var pausedSuffix = result.CleanedPartialFiles > 0 ? $"，已清理 {result.CleanedPartialFiles} 个未完成文件" : string.Empty;
                Log($"[暂停] 已停止当前拷贝{pausedSuffix}");
                SetStatus(Loc.Get("Status.Paused") + pausedSuffix, StatusKind.Warning);
                ProgressTitle = Loc.Get("Status.Paused");

                if (!options.DryRun)
                {
                    var pausedJob = BuildPausedJob(plan, options, result, startedAtUtc);
                    PausedJobStore.Save(pausedJob);
                    RefreshPausedJobs();

                    if (pausedJob.Units.Count > 0)
                    {
                        SetStatus(Loc.Format("Status.PausedSaved", pausedJob.Units.Count, pausedJob.RemainingFiles, SizeFormatter.Format(pausedJob.RemainingBytes)), StatusKind.Warning);
                    }

                    Log("[暂停] " + Status);
                    ProgressTitle = Loc.Get("Progress.TitlePaused");
                }

                return;
            }

            if (result.Cancelled)
            {
                SetStatus(
                    result.CleanedPartialFiles > 0
                        ? Loc.Format("Status.CancelledWithCleanup", result.CleanedPartialFiles)
                        : Loc.Get("Status.Cancelled"),
                    StatusKind.Warning);
                ProgressTitle = Status;
            }
            else
            {
                ProgressPercent = 100;
                ProgressPercentText = "100%";
                EtaText = Loc.Get("Progress.EtaZero");
                ProgressTitle = options.DryRun
                    ? (result.Success ? Loc.Get("Progress.TitlePreviewDone") : Loc.Get("Progress.TitlePreviewFail"))
                    : (result.Success ? Loc.Get("Progress.TitleCopyDone") : Loc.Get("Progress.TitleCopyFail"));
                SetStatus(
                    options.DryRun ? Loc.Get("Status.PreviewDone") : result.SummaryText,
                    result.Success ? StatusKind.Success : StatusKind.Error);
            }

            report = ReportBuilder.Build(plan, options, result, startedAtUtc, DateTime.UtcNow);

            try
            {
                var commands = logLines.Where(l => l.StartsWith("> ", StringComparison.Ordinal)).ToList();
                LastReportFolder = ReportStore.Save(report, logLines, commands);
                Log("报告已归档: " + LastReportFolder);
                RefreshArchives();
            }
            catch (Exception ex)
            {
                Log("报告归档失败: " + ex.Message);
            }
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("Status.CopyFailed", ex.Message), StatusKind.Error);
            AppendLog("异常: " + ex);
        }
        finally
        {
            _runCts?.Dispose();
            _runCts = null;
            IsBusy = false;
            IsNotBusy = true;
        }

        if (report is not null)
        {
            LastReport = report;
            HasLastReport = true;
            ReportCompleted?.Invoke(report);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _pauseRequested = false;
        _runCts?.Cancel();
        _scanCts?.Cancel();
    }

    partial void OnCurrentDirChanged(DirNode? value)
    {
        if (_rebuildingRows && value is null)
        {
            return;
        }

        _ = LoadFilesAsync(value);
    }

    partial void OnFileFilterChanged(string value)
    {
        RefreshVisibleFiles();
    }

    partial void OnSourcePathChanged(string value)
    {
        RebuildPlan();
    }

    partial void OnDestPathChanged(string value)
    {
        RebuildPlan();
    }

    partial void OnIsMirrorModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMirrorBannerVisible));
    }

    public bool IsMirrorBannerVisible => IsMirrorMode;

    private async Task LoadSourceAsync()
    {
        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var token = _scanCts.Token;

        IsBusy = true;
        IsNotBusy = false;
        SetStatus(Loc.Get("Status.Scanning"));

        try
        {
            Roots.Clear();
            VisibleRows.Clear();
            CurrentDir = null;
            VisibleFiles.Clear();

            var progress = new Progress<int>(count => SetStatus(Loc.Format("Status.ScanProgress", count)));
            var root = await _scanner.ScanAsync(SourcePath, new ScanOptions(), progress, token);

            Roots.Add(root);
            root.SelectionChanged += (_, _) => RestartSelectionTimer();

            RebuildRows();
            UpdateSelectionSummary();
            RebuildPlan();
            SetStatus(Loc.Format("Status.ScanDone", CountDirectories(root)), StatusKind.Success);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Loc.Get("Status.ScanCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("Status.ScanFailed", ex.Message), StatusKind.Error);
        }
        finally
        {
            IsBusy = false;
            IsNotBusy = true;
        }
    }

    private void RestartSelectionTimer()
    {
        _selectionTimer.Stop();
        _selectionTimer.Start();
    }

    private void RebuildRows()
    {
        var keep = CurrentDir;
        _rebuildingRows = true;
        VisibleRows.Clear();

        foreach (var root in Roots)
        {
            AddVisible(root);
        }

        _rebuildingRows = false;

        if (keep is not null)
        {
            CurrentDir = keep;
        }

        void AddVisible(DirNode node)
        {
            VisibleRows.Add(node);
            if (!node.IsExpanded)
            {
                return;
            }

            foreach (var child in node.Children)
            {
                AddVisible(child);
            }
        }
    }

    private async Task LoadFilesAsync(DirNode? dir)
    {
        if (dir is null)
        {
            VisibleFiles.Clear();
            FilePanelTitle = Loc.Get("FilePanel.None");
            FilePanelInfo = string.Empty;
            return;
        }

        FilePanelTitle = dir.FullPath;
        var total = await _scanner.LoadFilesAsync(dir, Math.Max(0, FileLimit), CancellationToken.None);
        RefreshVisibleFiles();

        FilePanelInfo = total > dir.Files.Count
            ? Loc.Format("FilePanel.InfoTruncated", total, SizeFormatter.Format(dir.DirectBytes), dir.Files.Count)
            : Loc.Format("FilePanel.InfoAll", total, SizeFormatter.Format(dir.DirectBytes));
    }

    private void RefreshVisibleFiles()
    {
        VisibleFiles.Clear();
        if (CurrentDir is null)
        {
            return;
        }

        var filter = FileFilter.Trim();
        var shown = 0;

        foreach (var file in CurrentDir.Files)
        {
            if (shown >= FileLimit)
            {
                break;
            }

            if (filter.Length > 0 && !file.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            VisibleFiles.Add(file);
            shown++;
        }
    }

    private void UpdateSelectionSummary()
    {
        int files = 0;
        long bytes = 0;
        var roots = 0;

        foreach (var root in Roots)
        {
            if (root.State == SelectionState.Unchecked)
            {
                continue;
            }

            roots++;
            Accumulate(root);
        }

        SelectionSummary = roots == 0
            ? Loc.Get("Status.SelectionEmpty")
            : Loc.Format("Status.SelectionSummary", files, SizeFormatter.Format(bytes));

        void Accumulate(DirNode node)
        {
            if (node.State == SelectionState.Unchecked)
            {
                return;
            }

            files += Math.Max(0, node.DirectFileCount - node.ExcludedCount);
            bytes += node.SelectedDirectBytes;

            foreach (var child in node.Children)
            {
                Accumulate(child);
            }
        }
    }

    private void RebuildPlan()
    {
        var plan = CopyPlanner.Build(Roots, DestPath, Options);
        ApplyPlan(plan);
    }

    private void ApplyPlan(CopyPlan plan)
    {
        Issues.Clear();
        foreach (var issue in plan.Issues)
        {
            Issues.Add(issue);
        }

        var commands = new List<string>();
        foreach (var unit in plan.Units)
        {
            var command = RobocopyArgumentBuilder.Build(Options, unit);
            commands.Add(command.CommandLineText);

            foreach (var issue in command.Issues.Where(i => i.Severity != IssueSeverity.Info))
            {
                Issues.Add(issue);
            }
        }

        CommandText = commands.Count == 0
            ? Loc.Get("Command.None")
            : string.Join(Environment.NewLine + Environment.NewLine, commands);

        PlanSummary = plan.Units.Count == 0
            ? Loc.Get("Plan.None")
            : Loc.Format("Plan.Summary", plan.FileCount, SizeFormatter.Format(plan.Bytes), plan.Units.Count);
    }

    private void OnOptionsChanged()
    {
        IsMirrorMode = Options.Mode == CopyMode.Mirror;
        OnPropertyChanged(nameof(CopyModeIndex));
        OnPropertyChanged(nameof(DestinationModeIndex));
        RebuildPlan();
    }

    private void ResetProgress(CopyPlan plan)
    {
        ProgressPercent = 0;
        ProgressPercentText = "0%";
        ProgressTitle = Loc.Get("Progress.Preparing");
        ProgressUnitText = string.Empty;
        ProgressBytesText = Loc.Format("Progress.InitialBytes", SizeFormatter.Format(plan.Bytes), plan.FileCount);
        SpeedText = Loc.Get("Progress.SpeedNone");
        SpeedBytesPerSecond = 0;
        EtaText = Loc.Get("Progress.EtaNone");
        CurrentFileText = string.Empty;
        ProgressCountsText = string.Empty;
    }

    private void ApplyProgress(CopyProgressSnapshot snapshot)
    {
        if (!IsBusy)
        {
            return;
        }

        ProgressPercent = snapshot.Percent;
        ProgressPercentText = $"{snapshot.Percent:0.0}%";
        ProgressTitle = Options.DryRun
            ? Loc.Format("Progress.UnitTitlePreview", snapshot.UnitName)
            : Loc.Format("Progress.UnitTitleCopy", snapshot.UnitName);
        ProgressUnitText = Loc.Format("Progress.UnitChip", snapshot.UnitIndex, snapshot.UnitCount);
        ProgressBytesText = Loc.Format(
            "Progress.Bytes",
            SizeFormatter.Format(snapshot.DoneBytes),
            SizeFormatter.Format(snapshot.TotalBytes),
            snapshot.CopiedFiles + snapshot.SkippedFiles,
            snapshot.TotalFiles);
        SpeedText = snapshot.BytesPerSecond > 1
            ? Loc.Format("Progress.SpeedValue", SizeFormatter.Format((long)snapshot.BytesPerSecond))
            : Loc.Get("Progress.SpeedNone");
        SpeedBytesPerSecond = snapshot.BytesPerSecond > 0 ? snapshot.BytesPerSecond : 0;
        EtaText = snapshot.Remaining is { } remaining
            ? Loc.Format("Progress.EtaValue", FormatDuration(remaining))
            : snapshot.Percent >= 100 ? Loc.Get("Progress.EtaZero") : Loc.Get("Progress.EtaNone");
        CurrentFileText = string.IsNullOrEmpty(snapshot.CurrentFile) ? string.Empty : Loc.Format("Progress.CurrentFile", snapshot.CurrentFile);
        ProgressCountsText = Loc.Format("Progress.Counts", snapshot.CopiedFiles, snapshot.SkippedFiles, snapshot.FailedFiles);
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalSeconds < 60)
        {
            return Loc.Format("Duration.Seconds", value.TotalSeconds);
        }

        if (value.TotalMinutes < 60)
        {
            return Loc.Format("Duration.MinSec", (int)value.TotalMinutes, value.Seconds);
        }

        return Loc.Format("Duration.HourMin", (int)value.TotalHours, value.Minutes);
    }

    private void AppendLog(string line)
    {
        lock (_logBuffer)
        {
            _logBuffer.AppendLine(line);
            if (_logBuffer.Length > 400_000)
            {
                _logBuffer.Remove(0, _logBuffer.Length - 300_000);
            }
        }

        if (!_logTimer.IsEnabled)
        {
            _logTimer.Start();
        }
    }

    private void FlushLog()
    {
        lock (_logBuffer)
        {
            LogText = _logBuffer.ToString();
        }
    }

    private static int CountDirectories(DirNode root)
    {
        var count = 0;
        var stack = new Stack<DirNode>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            count++;
            foreach (var child in node.Children)
            {
                stack.Push(child);
            }
        }

        return count;
    }
}
