using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class ScreenCaptureService : IScreenCaptureService
{
    public bool IsMethodSupported(CaptureMethod method, out string reason)
    {
        switch (method)
        {
            case CaptureMethod.DesktopBitBlt:
            case CaptureMethod.PrintWindow:
            case CaptureMethod.ApplicationScreenshot:
                reason = "Supported via Win32 GDI32/User32 API.";
                return true;
            case CaptureMethod.WindowsGraphicsCapture:
                bool wgcSupported = false;
                try
                {
                    wgcSupported = global::Windows.Graphics.Capture.GraphicsCaptureSession.IsSupported();
                }
                catch
                {
                    wgcSupported = false;
                }
                reason = wgcSupported
                    ? "Not implemented for synchronous capture in this build (OS supports Windows.Graphics.Capture)."
                    : "Not implemented in this Win32 GDI build (Windows.Graphics.Capture unavailable in current context).";
                return false;
            default:
                reason = "Unknown capture method.";
                return false;
        }
    }

    public CaptureTestResult CaptureRegionOrWindow(
        CaptureMethod method,
        nint targetHwnd,
        int left,
        int top,
        int width,
        int height,
        DisplayAffinityMode appliedAffinity)
    {
        if (!IsMethodSupported(method, out var reason))
        {
            return new CaptureTestResult
            {
                Method = method,
                AppliedAffinity = appliedAffinity,
                AffinitySucceeded = true,
                CaptureSucceeded = false,
                IsSupported = false,
                ExpectedVisibility = DescribeExpected(method, appliedAffinity),
                ObservedVisibility = "Not Supported",
                Notes = reason
            };
        }

        if (width <= 0 || height <= 0)
        {
            if (targetHwnd != nint.Zero && Win32Methods.GetWindowRect(targetHwnd, out var rect))
            {
                left = rect.Left;
                top = rect.Top;
                width = Math.Max(1, rect.Right - rect.Left);
                height = Math.Max(1, rect.Bottom - rect.Top);
            }
            else
            {
                width = 400;
                height = 300;
            }
        }

        nint hdcSrc = nint.Zero;
        nint hdcMem = nint.Zero;
        nint hBitmap = nint.Zero;
        nint hOld = nint.Zero;

        try
        {
            hdcSrc = Win32Methods.GetDC(nint.Zero);
            if (hdcSrc == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                return FailedResult(method, appliedAffinity, err, "GetDC(NULL) failed.");
            }

            hdcMem = Win32Methods.CreateCompatibleDC(hdcSrc);
            if (hdcMem == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                return FailedResult(method, appliedAffinity, err, "CreateCompatibleDC failed.");
            }

            var bmi = new Win32Methods.BITMAPINFO
            {
                bmiHeader = new Win32Methods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Win32Methods.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // Top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            hBitmap = Win32Methods.CreateDIBSection(hdcMem, ref bmi, 0, out var ppvBits, nint.Zero, 0);
            if (hBitmap == nint.Zero || ppvBits == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                return FailedResult(method, appliedAffinity, err, "CreateDIBSection failed.");
            }

            hOld = Win32Methods.SelectObject(hdcMem, hBitmap);
            bool captured;
            int captureError = 0;

            if (method == CaptureMethod.PrintWindow && targetHwnd != nint.Zero)
            {
                captured = Win32Methods.PrintWindow(targetHwnd, hdcMem, Win32Methods.PW_RENDERFULLCONTENT);
                if (!captured)
                {
                    captureError = Marshal.GetLastWin32Error();
                }
            }
            else
            {
                captured = Win32Methods.BitBlt(
                    hdcMem,
                    0, 0, width, height,
                    hdcSrc,
                    left, top,
                    Win32Methods.SRCCOPY | Win32Methods.CAPTUREBLT);
                if (!captured)
                {
                    captureError = Marshal.GetLastWin32Error();
                }
            }

            if (!captured)
            {
                return FailedResult(method, appliedAffinity, captureError, $"{method} returned FALSE.");
            }

            int stride = width * 4;
            int byteCount = stride * height;
            byte[] pixels = new byte[byteCount];
            Marshal.Copy(ppvBits, pixels, 0, byteCount);

            // Ensure alpha channel is opaque for GDI DIBs
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }

            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            encoder.Save(ms);

            var observed = AnalyzeObservedVisibility(pixels, appliedAffinity);

            return new CaptureTestResult
            {
                Method = method,
                AppliedAffinity = appliedAffinity,
                AffinitySucceeded = true,
                CaptureSucceeded = true,
                IsSupported = true,
                ExpectedVisibility = DescribeExpected(method, appliedAffinity),
                ObservedVisibility = observed,
                ImagePng = ms.ToArray(),
                ImageWidth = width,
                ImageHeight = height,
                Notes = "Capture completed. Note: SetWindowDisplayAffinity is not a security boundary against physical or kernel/driver capture."
            };
        }
        finally
        {
            if (hOld != nint.Zero && hdcMem != nint.Zero)
            {
                Win32Methods.SelectObject(hdcMem, hOld);
            }
            if (hBitmap != nint.Zero)
            {
                Win32Methods.DeleteObject(hBitmap);
            }
            if (hdcMem != nint.Zero)
            {
                Win32Methods.DeleteDC(hdcMem);
            }
            if (hdcSrc != nint.Zero)
            {
                Win32Methods.ReleaseDC(nint.Zero, hdcSrc);
            }
        }
    }

    public CaptureTestResult CaptureActiveWindow(nint excludeHwnd)
    {
        var hwnd = FindTargetWindow(excludeHwnd, browsersOnly: false, out var title);
        if (hwnd == nint.Zero)
        {
            return FailedResult(CaptureMethod.PrintWindow, DisplayAffinityMode.None, 0,
                "No active non-overlay target window found. Focus the target window and retry, or use Selected Region capture.");
        }

        if (!Win32Methods.GetWindowRect(hwnd, out var rect))
        {
            return FailedResult(CaptureMethod.PrintWindow, DisplayAffinityMode.None, Marshal.GetLastWin32Error(),
                "GetWindowRect failed for target window.");
        }

        int width = Math.Max(1, rect.Right - rect.Left);
        int height = Math.Max(1, rect.Bottom - rect.Top);

        var result = CaptureRegionOrWindow(
            CaptureMethod.PrintWindow,
            hwnd,
            rect.Left, rect.Top, width, height,
            DisplayAffinityMode.None);

        if (!result.CaptureSucceeded)
        {
            result = CaptureRegionOrWindow(
                CaptureMethod.DesktopBitBlt,
                hwnd,
                rect.Left, rect.Top, width, height,
                DisplayAffinityMode.None);
        }

        return new CaptureTestResult
        {
            Method = result.Method,
            AppliedAffinity = result.AppliedAffinity,
            AffinitySucceeded = result.AffinitySucceeded,
            CaptureSucceeded = result.CaptureSucceeded,
            CaptureWin32Error = result.CaptureWin32Error,
            IsSupported = result.IsSupported,
            ExpectedVisibility = $"Active Window ({title})",
            ObservedVisibility = result.CaptureSucceeded ? $"Captured Active Window: {title} ({width}x{height})" : result.ObservedVisibility,
            Notes = result.Notes,
            ImagePng = result.ImagePng,
            ImageWidth = result.ImageWidth,
            ImageHeight = result.ImageHeight
        };
    }

    public CaptureTestResult CaptureActiveBrowserContent(nint excludeHwnd)
    {
        var hwnd = FindTargetWindow(excludeHwnd, browsersOnly: true, out var title);
        if (hwnd == nint.Zero || !Win32Methods.GetWindowRect(hwnd, out var rect))
        {
            return FailedResult(CaptureMethod.DesktopBitBlt, DisplayAffinityMode.None, 0,
                "No active browser window found. Use Selected Region capture instead.");
        }

        uint dpi = Win32Methods.GetDpiForWindow(hwnd);
        double scale = dpi == 0 ? 1.0 : dpi / 96.0;
        int topChromeOffset = (int)Math.Round(84 * scale);
        int borderPad = (int)Math.Round(8 * scale);

        int left = rect.Left + borderPad;
        int top = rect.Top + topChromeOffset;
        int width = Math.Max(100, (rect.Right - rect.Left) - (borderPad * 2));
        int height = Math.Max(100, (rect.Bottom - rect.Top) - topChromeOffset - borderPad);

        var result = CaptureRegionOrWindow(
            CaptureMethod.DesktopBitBlt,
            hwnd,
            left, top, width, height,
            DisplayAffinityMode.None);

        return new CaptureTestResult
        {
            Method = result.Method,
            AppliedAffinity = result.AppliedAffinity,
            AffinitySucceeded = result.AffinitySucceeded,
            CaptureSucceeded = result.CaptureSucceeded,
            CaptureWin32Error = result.CaptureWin32Error,
            IsSupported = result.IsSupported,
            ExpectedVisibility = $"Browser Content ({title})",
            ObservedVisibility = result.CaptureSucceeded ? $"Captured Browser Viewport: {title} ({width}x{height})" : result.ObservedVisibility,
            Notes = result.Notes,
            ImagePng = result.ImagePng,
            ImageWidth = result.ImageWidth,
            ImageHeight = result.ImageHeight
        };
    }

    private static nint FindTargetWindow(nint excludeHwnd, bool browsersOnly, out string windowTitle)
    {
        windowTitle = string.Empty;
        nint current = Win32Methods.GetTopWindow(nint.Zero);
        int guard = 0;

        while (current != nint.Zero && guard++ < 200)
        {
            if (current != excludeHwnd && Win32Methods.IsWindowVisible(current) && !Win32Methods.IsIconic(current))
            {
                var sb = new System.Text.StringBuilder(256);
                if (Win32Methods.GetWindowText(current, sb, sb.Capacity) > 0)
                {
                    var title = sb.ToString();
                    if (!title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!browsersOnly || IsBrowserWindow(current))
                        {
                            windowTitle = title;
                            return current;
                        }
                    }
                }
            }
            current = Win32Methods.GetWindow(current, Win32Methods.GW_HWNDNEXT);
        }

        return nint.Zero;
    }

    private static bool IsBrowserWindow(nint hwnd)
    {
        try
        {
            _ = Win32Methods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return false;
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName.Equals("chrome", StringComparison.OrdinalIgnoreCase)
                || p.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase)
                || p.ProcessName.Equals("brave", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string DescribeExpected(CaptureMethod method, DisplayAffinityMode affinity)
    {
        if (method == CaptureMethod.WindowsGraphicsCapture)
        {
            return "Not implemented in this build.";
        }

        return affinity switch
        {
            DisplayAffinityMode.None => "Window content should be visible in capture.",
            DisplayAffinityMode.Monitor => "Window should appear as a black rectangle in compositor captures (WDA_MONITOR).",
            DisplayAffinityMode.ExcludeFromCapture => "Window should be omitted from compositor captures on Windows 10 2004+ (WDA_EXCLUDEFROMCAPTURE).",
            _ => "Unknown"
        };
    }

    private static string AnalyzeObservedVisibility(byte[] bgraPixels, DisplayAffinityMode affinity)
    {
        long blackPixels = 0;
        long totalSampled = 0;
        for (int i = 0; i < bgraPixels.Length; i += 16)
        {
            totalSampled++;
            if (bgraPixels[i] < 8 && bgraPixels[i + 1] < 8 && bgraPixels[i + 2] < 8)
            {
                blackPixels++;
            }
        }

        double blackRatio = totalSampled > 0 ? (double)blackPixels / totalSampled : 0;
        if (blackRatio > 0.95 && affinity == DisplayAffinityMode.Monitor)
        {
            return $"Captured predominantly black region ({blackRatio:P1} black) — consistent with WDA_MONITOR.";
        }

        return $"Captured {bgraPixels.Length / 4:N0} pixels ({blackRatio:P1} near-black). Compare visually in preview.";
    }

    private static CaptureTestResult FailedResult(
        CaptureMethod method,
        DisplayAffinityMode affinity,
        int win32Error,
        string note)
    {
        return new CaptureTestResult
        {
            Method = method,
            AppliedAffinity = affinity,
            AffinitySucceeded = true,
            CaptureSucceeded = false,
            CaptureWin32Error = win32Error,
            IsSupported = true,
            ExpectedVisibility = DescribeExpected(method, affinity),
            ObservedVisibility = "Capture Failed",
            Notes = note
        };
    }
}
