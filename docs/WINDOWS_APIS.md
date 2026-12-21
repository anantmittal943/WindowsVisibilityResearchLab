# Windows APIs Reference

All native calls reside in `WindowsVisibilityResearchLab.Windows/Native/Win32Methods.cs`.

## 1. Window Styles & Positioning (`user32.dll`)
- **`GetWindowLongPtr` / `SetWindowLongPtr`** (`GWL_STYLE`, `GWL_EXSTYLE`): Reads and updates extended window styles (`WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, `WS_EX_NOACTIVATE`, `WS_EX_LAYERED`). Followed by `SetWindowPos(..., SWP_FRAMECHANGED)` so the window manager applies frame/style changes.
- **`SetWindowPos`**: Controls Z-order (`HWND_TOPMOST`, `HWND_NOTOPMOST`) without activating (`SWP_NOACTIVATE`).
- **Limitations**: Only applies to windows owned by the calling process in normal desktop sessions.

## 2. Screen Capture & Display Affinity (`user32.dll`, `gdi32.dll`)
- **`SetWindowDisplayAffinity` / `GetWindowDisplayAffinity`**:
  - `WDA_NONE` (`0x00000000`): Normal capture visibility.
  - `WDA_MONITOR` (`0x00000001`): Compositor captures render the window as a black rectangle.
  - `WDA_EXCLUDEFROMCAPTURE` (`0x00000011`, Windows 10 2004+): Compositor captures omit the window surface.
  - **Documented Limitations**: Requires DWM composition, top-level window owned by the calling process, and is **not** a security/DRM boundary against cameras, capture cards, or driver-level capture.
- **`BitBlt` (`SRCCOPY | CAPTUREBLT`) & `PrintWindow` (`PW_RENDERFULLCONTENT`)**: Used to capture desktop regions or window surfaces into a 32-bpp top-down DIB (`CreateDIBSection`) and encode to PNG.
- **Note on `Windows.Graphics.Capture`**: Explicitly reported as not implemented in this pure Win32 GDI build.

## 3. Global Hotkeys (`user32.dll`)
- **`RegisterHotKey` / `UnregisterHotKey` (`WM_HOTKEY`)**: OS-managed global shortcut registration. Fails cleanly with Win32 error `1409` (`ERROR_HOTKEY_ALREADY_REGISTERED`) if another app owns the shortcut.
- **`RegisterRawInputDevices` / `GetRawInputData` (`WM_INPUT`)**: Reads keyboard HID packets (`RIM_TYPEKEYBOARD`) via `RIDEV_INPUTSINK`, tracks key-down/key-release state (`RI_KEY_BREAK`), and matches only explicitly configured research gestures. Cleaned up via `RIDEV_REMOVE`.

## 4. Monitors & DPI (`user32.dll`, `shcore.dll`)
- **`EnumDisplayMonitors` / `GetMonitorInfo` / `GetDpiForMonitor`**: Enumerates physical monitors, bounds, primary flag, and per-monitor DPI (`MDT_EFFECTIVE_DPI`) paired with `PerMonitorV2` in `app.manifest`.

## 5. Read-Only Process Inspection (`kernel32.dll`, `ntdll.dll`)
- **`OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` / `QueryFullProcessImageName` / `NtQueryInformationProcess(ProcessBasicInformation)`**: Read-only inspection of executable paths and Parent PIDs. Never modifies process DACLs or PEB data.
