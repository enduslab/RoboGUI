using System.Windows;
using RoboGUI.App.ViewModels;

namespace RoboGUI.App.Views;

public partial class ReportWindow : Window
{
    public ReportWindow(ReportViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.RetryRequested += () =>
        {
            RetryRequested = true;
            Close();
        };
    }

    public bool RetryRequested { get; private set; }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
