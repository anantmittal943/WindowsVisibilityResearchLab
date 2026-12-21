using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WindowsVisibilityResearchLab.App.ViewModels;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _viewModel.SetMainWindowHandle(hwnd);
        };

        Closing += (_, e) =>
        {
            if (Application.Current is App app && !app.IsExiting)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    private void ProcessListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProcessListBox.SelectedItem is ProcessMetadataDto selected)
        {
            _viewModel.InspectSelectedProcessCommand.Execute(selected);
        }
    }

    private async void SaveSecret_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.SaveSecretAsync(SecretPasswordBox.Password);
        SecretPasswordBox.Clear();
    }

    private async void LoadSecret_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadSecretStatusAsync();
    }

    private async void DeleteSecret_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.DeleteSecretAsync();
        SecretPasswordBox.Clear();
    }
}
