using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class ControlledSampleWindow : Window
{
    private readonly TextBlock _statusLabel;

    public ControlledSampleWindow(string title = "Windows Visibility Research Lab — Sample Window")
    {
        Title = title;
        Width = 420;
        Height = 220;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x16, 0x1B, 0x22));
        Foreground = new SolidColorBrush(Color.FromRgb(0xF0, 0xF6, 0xFC));
        ResizeMode = ResizeMode.CanResize;

        var border = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x58, 0xA6, 0xFF)),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = "CONTROLLED SAMPLE WINDOW",
                        FontSize = 14,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x58, 0xA6, 0xFF)),
                        Margin = new Thickness(0, 0, 0, 8)
                    },
                    new TextBlock
                    {
                        Text = "Owned by WindowsVisibilityResearchLab.exe for visibility & capture testing.",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x94, 0x9E)),
                        Margin = new Thickness(0, 0, 0, 12)
                    },
                    (_statusLabel = new TextBlock
                    {
                        Text = "Affinity: WDA_NONE | Standard Window",
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.FromRgb(0xF0, 0xF6, 0xFC))
                    })
                }
            }
        };

        Content = border;
    }

    public nint EnsureHandle() => new WindowInteropHelper(this).EnsureHandle();

    public void UpdateStatusText(string text)
    {
        _statusLabel.Text = text;
    }
}
