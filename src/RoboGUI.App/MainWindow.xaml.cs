using System.Windows;
using RoboGUI.App.ViewModels;
using RoboGUI.App.Views;
using RoboGUI.Core.Reporting;

namespace RoboGUI.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.ReportCompleted += report => ShowReport(report);
        _viewModel.ArchiveReportRequested += report => ShowReport(report, allowRetry: false);
    }

    private void ShowReport(CopyReport report, bool allowRetry = true)
    {
        var window = new ReportWindow(new ReportViewModel(report, allowRetry)) { Owner = this };
        window.ShowDialog();

        if (window.RetryRequested)
        {
            _viewModel.RetryFailedCommand.Execute(report);
        }
    }

    private void OnShowReportClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.LastReport is not null)
        {
            ShowReport(_viewModel.LastReport);
        }
    }

    private bool _allowClose;
    private bool _pauseOnCloseStarted;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _viewModel.SaveSettings();

        if (!_allowClose && _viewModel.IsCopyRunning)
        {
            // 正在拷贝：先暂停并等待断点保存完成，再真正关闭。
            // 这里不能同步阻塞 UI 线程（await 的续体需要 UI 线程），所以取消本次关闭并异步重试。
            e.Cancel = true;
            if (!_pauseOnCloseStarted)
            {
                _pauseOnCloseStarted = true;
                _ = PauseThenCloseAsync();
            }

            return;
        }

        _viewModel.CancelCommand.Execute(null);
        base.OnClosing(e);
    }

    private async Task PauseThenCloseAsync()
    {
        await _viewModel.PauseAndWaitAsync(TimeSpan.FromSeconds(30));
        _allowClose = true;
        Close();
    }
}
