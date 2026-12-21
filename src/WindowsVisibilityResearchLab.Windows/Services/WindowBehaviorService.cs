using System.ComponentModel;
using System.Runtime.InteropServices;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class WindowBehaviorService : IWindowBehaviorService
{
    public WindowStyleSnapshot GetSnapshot(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return new WindowStyleSnapshot
            {
                WindowHandle = nint.Zero,
                LastWin32Error = 6,
                ErrorMessage = "Invalid window handle (0)."
            };
        }

        var style = unchecked((uint)Win32Methods.GetWindowLongPtr(hwnd, Win32Methods.GWL_STYLE).ToInt64());
        var exStyle = unchecked((uint)Win32Methods.GetWindowLongPtr(hwnd, Win32Methods.GWL_EXSTYLE).ToInt64());
        var hasAffinity = Win32Methods.GetWindowDisplayAffinity(hwnd, out var affinity);
        var lastError = hasAffinity ? 0 : Marshal.GetLastWin32Error();

        return new WindowStyleSnapshot
        {
            WindowHandle = hwnd,
            StyleFlags = style,
            ExtendedStyleFlags = exStyle,
            IsTopmost = (exStyle & Win32Methods.WS_EX_TOPMOST) != 0,
            IsToolWindow = (exStyle & Win32Methods.WS_EX_TOOLWINDOW) != 0,
            IsNoActivate = (exStyle & Win32Methods.WS_EX_NOACTIVATE) != 0,
            IsLayered = (exStyle & Win32Methods.WS_EX_LAYERED) != 0,
            IsVisible = Win32Methods.IsWindowVisible(hwnd),
            DisplayAffinity = Enum.IsDefined(typeof(DisplayAffinityMode), affinity)
                ? (DisplayAffinityMode)affinity
                : DisplayAffinityMode.None,
            LastWin32Error = lastError,
            ErrorMessage = lastError != 0 ? new Win32Exception(lastError).Message : null
        };
    }

    public WindowStyleSnapshot ApplyExtendedStyle(nint hwnd, uint exStyleFlag, bool enable)
    {
        if (hwnd == nint.Zero)
        {
            return GetSnapshot(hwnd);
        }

        var current = unchecked((uint)Win32Methods.GetWindowLongPtr(hwnd, Win32Methods.GWL_EXSTYLE).ToInt64());
        var updated = enable ? (current | exStyleFlag) : (current & ~exStyleFlag);

        _ = Win32Methods.SetWindowLongPtr(hwnd, Win32Methods.GWL_EXSTYLE, new nint(unchecked((int)updated)));
        var err = Marshal.GetLastWin32Error();

        Win32Methods.SetWindowPos(
            hwnd,
            nint.Zero,
            0, 0, 0, 0,
            Win32Methods.SWP_NOMOVE | Win32Methods.SWP_NOSIZE | Win32Methods.SWP_NOACTIVATE | Win32Methods.SWP_FRAMECHANGED);

        var snapshot = GetSnapshot(hwnd);
        if (err != 0 && snapshot.LastWin32Error == 0)
        {
            return new WindowStyleSnapshot
            {
                WindowHandle = snapshot.WindowHandle,
                StyleFlags = snapshot.StyleFlags,
                ExtendedStyleFlags = snapshot.ExtendedStyleFlags,
                IsTopmost = snapshot.IsTopmost,
                IsToolWindow = snapshot.IsToolWindow,
                IsNoActivate = snapshot.IsNoActivate,
                IsLayered = snapshot.IsLayered,
                IsVisible = snapshot.IsVisible,
                DisplayAffinity = snapshot.DisplayAffinity,
                LastWin32Error = err,
                ErrorMessage = new Win32Exception(err).Message
            };
        }

        return snapshot;
    }

    public WindowStyleSnapshot SetTopmost(nint hwnd, bool topmost)
    {
        if (hwnd == nint.Zero)
        {
            return GetSnapshot(hwnd);
        }

        var insertAfter = topmost ? Win32Methods.HWND_TOPMOST : Win32Methods.HWND_NOTOPMOST;
        var ok = Win32Methods.SetWindowPos(
            hwnd,
            insertAfter,
            0, 0, 0, 0,
            Win32Methods.SWP_NOMOVE | Win32Methods.SWP_NOSIZE | Win32Methods.SWP_NOACTIVATE);

        var err = ok ? 0 : Marshal.GetLastWin32Error();
        var snap = GetSnapshot(hwnd);
        return err == 0
            ? snap
            : new WindowStyleSnapshot
            {
                WindowHandle = snap.WindowHandle,
                StyleFlags = snap.StyleFlags,
                ExtendedStyleFlags = snap.ExtendedStyleFlags,
                IsTopmost = snap.IsTopmost,
                IsToolWindow = snap.IsToolWindow,
                IsNoActivate = snap.IsNoActivate,
                IsLayered = snap.IsLayered,
                IsVisible = snap.IsVisible,
                DisplayAffinity = snap.DisplayAffinity,
                LastWin32Error = err,
                ErrorMessage = new Win32Exception(err).Message
            };
    }

    public WindowStyleSnapshot SetDisplayAffinity(nint hwnd, DisplayAffinityMode affinity)
    {
        if (hwnd == nint.Zero)
        {
            return GetSnapshot(hwnd);
        }

        var ok = Win32Methods.SetWindowDisplayAffinity(hwnd, (uint)affinity);
        var err = ok ? 0 : Marshal.GetLastWin32Error();
        var snap = GetSnapshot(hwnd);

        return err == 0
            ? snap
            : new WindowStyleSnapshot
            {
                WindowHandle = snap.WindowHandle,
                StyleFlags = snap.StyleFlags,
                ExtendedStyleFlags = snap.ExtendedStyleFlags,
                IsTopmost = snap.IsTopmost,
                IsToolWindow = snap.IsToolWindow,
                IsNoActivate = snap.IsNoActivate,
                IsLayered = snap.IsLayered,
                IsVisible = snap.IsVisible,
                DisplayAffinity = snap.DisplayAffinity,
                LastWin32Error = err,
                ErrorMessage = new Win32Exception(err).Message
            };
    }

    public WindowStyleSnapshot ResetToNormal(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return GetSnapshot(hwnd);
        }

        _ = Win32Methods.SetWindowDisplayAffinity(hwnd, (uint)DisplayAffinityMode.None);
        _ = SetTopmost(hwnd, false);

        var current = unchecked((uint)Win32Methods.GetWindowLongPtr(hwnd, Win32Methods.GWL_EXSTYLE).ToInt64());
        var cleared = current & ~(Win32Methods.WS_EX_TOPMOST
                                  | Win32Methods.WS_EX_TOOLWINDOW
                                  | Win32Methods.WS_EX_NOACTIVATE
                                  | Win32Methods.WS_EX_LAYERED
                                  | Win32Methods.WS_EX_TRANSPARENT);

        _ = Win32Methods.SetWindowLongPtr(hwnd, Win32Methods.GWL_EXSTYLE, new nint(unchecked((int)cleared)));
        Win32Methods.SetWindowPos(
            hwnd,
            Win32Methods.HWND_NOTOPMOST,
            0, 0, 0, 0,
            Win32Methods.SWP_NOMOVE | Win32Methods.SWP_NOSIZE | Win32Methods.SWP_NOACTIVATE | Win32Methods.SWP_FRAMECHANGED);

        return GetSnapshot(hwnd);
    }
}
