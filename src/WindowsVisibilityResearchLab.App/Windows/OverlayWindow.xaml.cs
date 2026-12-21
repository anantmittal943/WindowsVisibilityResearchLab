using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WindowsVisibilityResearchLab.App.ViewModels;
using WindowsVisibilityResearchLab.Core.Interfaces;

namespace WindowsVisibilityResearchLab.App.Windows;

public partial class OverlayWindow : Window
{
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private readonly OverlayViewModel _viewModel;
    private readonly ISettingsService _settingsService;
    private readonly IWindowBehaviorService _windowBehaviorService;
    private readonly IEnvironmentInfoService _environmentInfoService;

    private bool _autoScroll = true;
    private double _expandedWidth = 560;
    private double _expandedHeight = 700;

    public OverlayWindow(
        OverlayViewModel viewModel,
        ISettingsService settingsService,
        IWindowBehaviorService windowBehaviorService,
        IEnvironmentInfoService environmentInfoService)
    {
        _viewModel = viewModel;
        _settingsService = settingsService;
        _windowBehaviorService = windowBehaviorService;
        _environmentInfoService = environmentInfoService;

        DataContext = _viewModel;
        InitializeComponent();

        _viewModel.GetOverlayHandle = () => Handle;
        _viewModel.HideOverlayForCapture = () => Dispatcher.Invoke(Hide);
        _viewModel.RestoreOverlayAfterCapture = () => Dispatcher.Invoke(() => { Show(); Activate(); });
        _viewModel.PromptRegionSelection = () =>
        {
            var regionWin = new RegionSelectionWindow();
            bool confirmed = regionWin.ShowDialog() == true;
            return (confirmed, regionWin.SelectedLeftPx, regionWin.SelectedTopPx, regionWin.SelectedWidthPx, regionWin.SelectedHeightPx);
        };
        _viewModel.ScrollToBottomRequested += (_, _) =>
        {
            if (_autoScroll)
            {
                ChatScrollViewer.ScrollToEnd();
            }
        };

        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverlayViewModel.OverlayOpacity))
            {
                Opacity = _viewModel.OverlayOpacity;
                _settingsService.Current.Overlay.Opacity = _viewModel.OverlayOpacity;
            }
            else if (e.PropertyName == nameof(OverlayViewModel.IsTopmost))
            {
                Topmost = _viewModel.IsTopmost;
                _settingsService.Current.Overlay.Topmost = _viewModel.IsTopmost;
                if (IsLoaded) _windowBehaviorService.SetTopmost(Handle, _viewModel.IsTopmost);
            }
            else if (e.PropertyName == nameof(OverlayViewModel.IsPassiveMode))
            {
                _settingsService.Current.Overlay.NonActivating = _viewModel.IsPassiveMode;
                if (IsLoaded)
                {
                    _windowBehaviorService.ApplyExtendedStyle(Handle, WsExNoActivate, _viewModel.IsPassiveMode);
                    if (!_viewModel.IsPassiveMode)
                    {
                        Activate();
                        PromptInputBox.Focus();
                    }
                }
            }
        };

        ApplyPersistedGeometry();

        LocationChanged += (_, _) => PersistGeometry();
        SizeChanged += (_, _) => PersistGeometry();
        PreviewKeyDown += OverlayWindow_PreviewKeyDown;
    }

    public nint Handle => new WindowInteropHelper(this).EnsureHandle();

    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? OpenResearchLabRequested;
    public event EventHandler? ExitApplicationRequested;

    public void ApplyPersistedGeometry()
    {
        var ov = _settingsService.Current.Overlay;
        var monitors = _environmentInfoService.GetMonitors();

        Opacity = Math.Clamp(ov.Opacity, 0.25, 1.0);
        Topmost = ov.Topmost;
        _expandedWidth = Math.Max(380, ov.Width);
        _expandedHeight = Math.Max(420, ov.Height);
        Width = _expandedWidth;
        Height = _expandedHeight;

        if (monitors.Count > 0 && ov.TargetMonitorIndex >= 0 && ov.TargetMonitorIndex < monitors.Count)
        {
            var mon = monitors[ov.TargetMonitorIndex];
            var scale = mon.ScaleFactor <= 0 ? 1.0 : mon.ScaleFactor;
            Left = (mon.Left / scale) + ov.Left;
            Top = (mon.Top / scale) + ov.Top;
        }
        else
        {
            Left = ov.Left;
            Top = ov.Top;
        }

        ResizeMode = ov.ShowResizeHandles ? ResizeMode.CanResizeWithGrip : ResizeMode.NoResize;

        if (IsLoaded)
        {
            _windowBehaviorService.ApplyExtendedStyle(Handle, WsExToolWindow, true);
            _windowBehaviorService.ApplyExtendedStyle(Handle, WsExNoActivate, ov.NonActivating);
        }
        else
        {
            SourceInitialized += (_, _) =>
            {
                _windowBehaviorService.ApplyExtendedStyle(Handle, WsExToolWindow, true);
                _windowBehaviorService.ApplyExtendedStyle(Handle, WsExNoActivate, ov.NonActivating);
            };
        }
    }

    public void RefreshFromSettings()
    {
        _viewModel.LoadFromSettings();
        ApplyPersistedGeometry();
    }

    public void ToggleVisibility()
    {
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            Hide();
        }
        else
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }
    }

    public void ToggleCompactMode()
    {
        _viewModel.IsCompactMode = !_viewModel.IsCompactMode;
        if (_viewModel.IsCollapsed)
        {
            SetCollapsed(false);
        }

        if (_viewModel.IsCompactMode)
        {
            ModelBar.Visibility = Visibility.Collapsed;
            QuickPromptBar.Visibility = Visibility.Collapsed;
            Width = 440;
            Height = 460;
        }
        else
        {
            ModelBar.Visibility = Visibility.Visible;
            QuickPromptBar.Visibility = Visibility.Visible;
            Width = _expandedWidth;
            Height = _expandedHeight;
        }
    }

    private void SetCollapsed(bool collapsed)
    {
        _viewModel.IsCollapsed = collapsed;
        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        ModelBar.Visibility = collapsed ? Visibility.Collapsed : (_viewModel.IsCompactMode ? Visibility.Collapsed : Visibility.Visible);
        DiagnosticsStrip.Visibility = vis;
        ConversationArea.Visibility = vis;
        InputArea.Visibility = vis;
        StatusBar.Visibility = vis;

        if (collapsed)
        {
            _expandedWidth = Width;
            _expandedHeight = Height;
            Height = 46;
            Width = 380;
            CollapseButton.Content = "Expand";
        }
        else
        {
            Width = _expandedWidth;
            Height = _expandedHeight;
            CollapseButton.Content = "Collapse";
        }
    }

    private void PersistGeometry()
    {
        if (!IsLoaded || _viewModel.IsCollapsed || _viewModel.IsCompactMode || WindowState == WindowState.Minimized)
        {
            return;
        }

        var ov = _settingsService.Current.Overlay;
        ov.Left = Left;
        ov.Top = Top;
        ov.Width = Width;
        ov.Height = Height;
        ov.Opacity = Opacity;
        ov.Topmost = Topmost;
        _expandedWidth = Width;
        _expandedHeight = Height;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            _ = _settingsService.SaveAsync();
        }
    }

    private void ChatScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0)
        {
            _autoScroll = ChatScrollViewer.VerticalOffset >= ChatScrollViewer.ScrollableHeight - 12;
        }
    }

    private void OverlayWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && e.Key == Key.N)
        {
            e.Handled = true;
            _viewModel.NewConversationCommand.Execute(null);
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.Q)
        {
            e.Handled = true;
            ConfirmAndExit();
        }
        else if (e.Key == Key.Escape)
        {
            if (_viewModel.IsGenerating)
            {
                e.Handled = true;
                _viewModel.StopCommand.Execute(null);
            }
            else if (!_viewModel.IsCollapsed)
            {
                e.Handled = true;
                SetCollapsed(true);
            }
        }
    }

    private void PromptInputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ((Keyboard.Modifiers & ModifierKeys.Control) != 0 || (Keyboard.Modifiers & ModifierKeys.Shift) == 0))
        {
            e.Handled = true;
            if (_viewModel.SendCommand.CanExecute(null))
            {
                _viewModel.SendCommand.Execute(null);
            }
        }
    }

    private void Compact_Click(object sender, RoutedEventArgs e) => ToggleCompactMode();
    private void Collapse_Click(object sender, RoutedEventArgs e) => SetCollapsed(!_viewModel.IsCollapsed);
    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    private void ResearchLab_Click(object sender, RoutedEventArgs e) => OpenResearchLabRequested?.Invoke(this, EventArgs.Empty);
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        PersistGeometry();
        await _settingsService.SaveAsync();

        var choice = MessageBox.Show(
            this,
            "Choose Yes to exit the application, No to hide the overlay in the background, or Cancel to stay open.",
            "Close AI Overlay",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (choice == MessageBoxResult.Yes)
        {
            ExitApplicationRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (choice == MessageBoxResult.No)
        {
            Hide();
        }
    }

    private void ConfirmAndExit()
    {
        var choice = MessageBox.Show(
            this,
            "Exit Windows Visibility Research Lab?",
            "Confirm Exit",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (choice == MessageBoxResult.Yes)
        {
            ExitApplicationRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } && !string.IsNullOrEmpty(text))
        {
            Clipboard.SetText(text);
        }
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code } && !string.IsNullOrEmpty(code))
        {
            Clipboard.SetText(code);
        }
    }
}
