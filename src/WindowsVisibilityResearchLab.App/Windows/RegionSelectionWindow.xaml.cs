using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowsVisibilityResearchLab.App.Windows;

public partial class RegionSelectionWindow : Window
{
    private Point _startPoint;
    private bool _isDragging;

    public RegionSelectionWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        };
    }

    public int SelectedLeftPx { get; private set; }
    public int SelectedTopPx { get; private set; }
    public int SelectedWidthPx { get; private set; }
    public int SelectedHeightPx { get; private set; }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startPoint = e.GetPosition(RootCanvas);
        _isDragging = true;
        RootCanvas.CaptureMouse();

        Canvas.SetLeft(SelectionRect, _startPoint.X);
        Canvas.SetTop(SelectionRect, _startPoint.Y);
        SelectionRect.Width = 0;
        SelectionRect.Height = 0;
        SelectionRect.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        var current = e.GetPosition(RootCanvas);
        double x = Math.Min(_startPoint.X, current.X);
        double y = Math.Min(_startPoint.Y, current.Y);
        double w = Math.Abs(current.X - _startPoint.X);
        double h = Math.Abs(current.Y - _startPoint.Y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = w;
        SelectionRect.Height = h;

        var topLeftScreen = RootCanvas.PointToScreen(new Point(x, y));
        var bottomRightScreen = RootCanvas.PointToScreen(new Point(x + w, y + h));
        int pxW = Math.Max(0, (int)Math.Round(bottomRightScreen.X - topLeftScreen.X));
        int pxH = Math.Max(0, (int)Math.Round(bottomRightScreen.Y - topLeftScreen.Y));

        SizeText.Text = $"{pxW} x {pxH} px";
        Canvas.SetLeft(SizeBadge, x);
        Canvas.SetTop(SizeBadge, Math.Max(4, y - 24));
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        RootCanvas.ReleaseMouseCapture();

        var current = e.GetPosition(RootCanvas);
        double x = Math.Min(_startPoint.X, current.X);
        double y = Math.Min(_startPoint.Y, current.Y);
        double w = Math.Abs(current.X - _startPoint.X);
        double h = Math.Abs(current.Y - _startPoint.Y);

        var topLeftScreen = RootCanvas.PointToScreen(new Point(x, y));
        var bottomRightScreen = RootCanvas.PointToScreen(new Point(x + w, y + h));

        SelectedLeftPx = (int)Math.Round(topLeftScreen.X);
        SelectedTopPx = (int)Math.Round(topLeftScreen.Y);
        SelectedWidthPx = (int)Math.Round(bottomRightScreen.X - topLeftScreen.X);
        SelectedHeightPx = (int)Math.Round(bottomRightScreen.Y - topLeftScreen.Y);

        DialogResult = SelectedWidthPx >= 8 && SelectedHeightPx >= 8;
        Close();
    }

    private void Canvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
