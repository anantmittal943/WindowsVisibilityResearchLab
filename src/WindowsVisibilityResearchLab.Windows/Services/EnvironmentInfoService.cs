using System.Runtime.InteropServices;
using Microsoft.Win32;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class EnvironmentInfoService : IEnvironmentInfoService
{
    public EnvironmentSnapshot GetSnapshot(string applicationVersion)
    {
        var monitors = GetMonitors();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();

        var buildNumber = Environment.OSVersion.Version.Build.ToString();
        var productName = "Windows";
        var displayVersion = string.Empty;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                productName = key.GetValue("ProductName")?.ToString() ?? productName;
                displayVersion = key.GetValue("DisplayVersion")?.ToString() ?? string.Empty;
                var currentBuild = key.GetValue("CurrentBuild")?.ToString();
                var ubr = key.GetValue("UBR")?.ToString();
                if (!string.IsNullOrWhiteSpace(currentBuild))
                {
                    buildNumber = string.IsNullOrWhiteSpace(ubr) ? currentBuild : $"{currentBuild}.{ubr}";
                }
            }
        }
        catch
        {
            // Fall back to Environment.OSVersion when registry access is restricted.
        }

        return new EnvironmentSnapshot
        {
            ApplicationVersion = applicationVersion,
            WindowsVersion = string.IsNullOrWhiteSpace(displayVersion) ? productName : $"{productName} ({displayVersion})",
            WindowsBuild = buildNumber,
            DotNetRuntime = RuntimeInformation.FrameworkDescription,
            DpiScale = primary?.ScaleFactor ?? 1.0,
            PrimaryResolution = primary is not null ? $"{primary.Width} x {primary.Height}" : "Unknown",
            MonitorCount = monitors.Count,
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString()
        };
    }

    public IReadOnlyList<MonitorInfoDto> GetMonitors()
    {
        var result = new List<MonitorInfoDto>();
        int index = 0;

        Win32Methods.EnumDisplayMonitors(nint.Zero, nint.Zero,
            (nint hMonitor, nint _, ref Win32Methods.RECT _, nint _) =>
            {
                var info = new Win32Methods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<Win32Methods.MONITORINFOEX>()
                };

                if (Win32Methods.GetMonitorInfo(hMonitor, ref info))
                {
                    uint dpiX = 96;
                    uint dpiY = 96;
                    try
                    {
                        _ = Win32Methods.GetDpiForMonitor(hMonitor, 0, out dpiX, out dpiY);
                    }
                    catch
                    {
                        dpiX = 96;
                        dpiY = 96;
                    }

                    result.Add(new MonitorInfoDto
                    {
                        Index = index++,
                        DeviceName = info.szDevice,
                        IsPrimary = (info.dwFlags & 1) != 0,
                        Left = info.rcMonitor.Left,
                        Top = info.rcMonitor.Top,
                        Width = info.rcMonitor.Right - info.rcMonitor.Left,
                        Height = info.rcMonitor.Bottom - info.rcMonitor.Top,
                        DpiX = dpiX == 0 ? 96 : dpiX,
                        DpiY = dpiY == 0 ? 96 : dpiY
                    });
                }

                return true;
            },
            nint.Zero);

        return result;
    }
}
