using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public static class HotkeyGestureParser
{
    public static bool TryParse(string gesture, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            error = "Gesture string is empty.";
            return false;
        }

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "No key tokens found.";
            return false;
        }

        string? keyToken = null;
        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= Win32Methods.MOD_CONTROL;
                    break;
                case "ALT":
                    modifiers |= Win32Methods.MOD_ALT;
                    break;
                case "SHIFT":
                    modifiers |= Win32Methods.MOD_SHIFT;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= Win32Methods.MOD_WIN;
                    break;
                default:
                    if (keyToken is not null)
                    {
                        error = $"Multiple primary keys specified ('{keyToken}' and '{part}').";
                        return false;
                    }
                    keyToken = part;
                    break;
            }
        }

        if (keyToken is null)
        {
            error = "No primary key specified.";
            return false;
        }

        if (!Enum.TryParse<Key>(keyToken, ignoreCase: true, out var wpfKey))
        {
            error = $"Unrecognized key '{keyToken}'.";
            return false;
        }

        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(wpfKey);
        if (virtualKey == 0)
        {
            error = $"Could not map '{keyToken}' to a Win32 virtual key.";
            return false;
        }

        return true;
    }
}

public sealed class RegisterHotKeyBackend : IHotkeyBackend
{
    private readonly Dictionary<int, (HotkeyRegistrationStatus Status, nint Hwnd)> _registrations = new();
    private HwndSource? _hookSource;

    public HotkeyBackendType BackendType => HotkeyBackendType.RegisterHotKey;
    public event EventHandler<HotkeyEventDto>? HotkeyTriggered;

    public void AttachWindowHook(nint hwnd)
    {
        if (hwnd == nint.Zero || _hookSource?.Handle == hwnd)
        {
            return;
        }

        DetachWindowHook();
        _hookSource = HwndSource.FromHwnd(hwnd);
        _hookSource?.AddHook(WndProc);
    }

    public void DetachWindowHook()
    {
        if (_hookSource is not null)
        {
            _hookSource.RemoveHook(WndProc);
            _hookSource = null;
        }
    }

    public HotkeyRegistrationStatus Register(int id, string gesture, nint targetHwnd)
    {
        if (!HotkeyGestureParser.TryParse(gesture, out var modifiers, out var vk, out var parseError))
        {
            return new HotkeyRegistrationStatus
            {
                Id = id,
                Gesture = gesture,
                Backend = BackendType,
                IsRegistered = false,
                StatusMessage = parseError
            };
        }

        AttachWindowHook(targetHwnd);

        if (_registrations.ContainsKey(id))
        {
            Unregister(id, targetHwnd);
        }

        var ok = Win32Methods.RegisterHotKey(targetHwnd, id, modifiers | Win32Methods.MOD_NOREPEAT, vk);
        var err = ok ? 0 : Marshal.GetLastWin32Error();

        var status = new HotkeyRegistrationStatus
        {
            Id = id,
            Gesture = gesture,
            Backend = BackendType,
            IsRegistered = ok,
            LastWin32Error = err,
            StatusMessage = ok
                ? "Registered via OS RegisterHotKey."
                : $"Conflict or error ({err}): {new Win32Exception(err).Message}"
        };

        if (ok)
        {
            _registrations[id] = (status, targetHwnd);
        }

        return status;
    }

    public bool Unregister(int id, nint targetHwnd)
    {
        var hwnd = targetHwnd;
        if (_registrations.TryGetValue(id, out var existing))
        {
            hwnd = existing.Hwnd;
            _registrations.Remove(id);
        }

        if (hwnd == nint.Zero)
        {
            return false;
        }

        return Win32Methods.UnregisterHotKey(hwnd, id);
    }

    public void UnregisterAll(nint targetHwnd)
    {
        foreach (var id in _registrations.Keys.ToList())
        {
            Unregister(id, targetHwnd);
        }
        DetachWindowHook();
    }

    public IReadOnlyList<HotkeyRegistrationStatus> GetRegistrations() =>
        _registrations.Values.Select(v => v.Status).ToList();

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Methods.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (_registrations.TryGetValue(id, out var entry))
            {
                var vk = (uint)((lParam.ToInt64() >> 16) & 0xFFFF);
                HotkeyTriggered?.Invoke(this, new HotkeyEventDto
                {
                    Backend = BackendType,
                    Gesture = entry.Status.Gesture,
                    VirtualKey = vk,
                    KeyState = "Pressed (WM_HOTKEY)"
                });
                handled = true;
            }
        }

        return nint.Zero;
    }
}

public sealed class RawInputHotkeyBackend : IHotkeyBackend
{
    private sealed record RegisteredBinding(int Id, string Gesture, uint Modifiers, uint VirtualKey, HotkeyRegistrationStatus Status);

    private readonly Dictionary<int, RegisteredBinding> _bindings = new();
    private readonly HashSet<uint> _pressedVKeys = new();
    private HwndSource? _hookSource;
    private bool _deviceRegistered;
    private nint _registeredHwnd;

    public HotkeyBackendType BackendType => HotkeyBackendType.RawInput;
    public event EventHandler<HotkeyEventDto>? HotkeyTriggered;

    public HotkeyRegistrationStatus Register(int id, string gesture, nint targetHwnd)
    {
        if (!HotkeyGestureParser.TryParse(gesture, out var modifiers, out var vk, out var parseError))
        {
            return new HotkeyRegistrationStatus
            {
                Id = id,
                Gesture = gesture,
                Backend = BackendType,
                IsRegistered = false,
                StatusMessage = parseError
            };
        }

        if (targetHwnd == nint.Zero)
        {
            return new HotkeyRegistrationStatus
            {
                Id = id,
                Gesture = gesture,
                Backend = BackendType,
                IsRegistered = false,
                StatusMessage = "Target window handle is zero."
            };
        }

        if (!_deviceRegistered)
        {
            var rid = new[]
            {
                new Win32Methods.RAWINPUTDEVICE
                {
                    usUsagePage = 0x01, // Generic Desktop Controls
                    usUsage = 0x06,     // Keyboard
                    dwFlags = Win32Methods.RIDEV_INPUTSINK,
                    hwndTarget = targetHwnd
                }
            };

            if (!Win32Methods.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<Win32Methods.RAWINPUTDEVICE>()))
            {
                var err = Marshal.GetLastWin32Error();
                return new HotkeyRegistrationStatus
                {
                    Id = id,
                    Gesture = gesture,
                    Backend = BackendType,
                    IsRegistered = false,
                    LastWin32Error = err,
                    StatusMessage = $"RegisterRawInputDevices failed ({err}): {new Win32Exception(err).Message}"
                };
            }

            _hookSource = HwndSource.FromHwnd(targetHwnd);
            _hookSource?.AddHook(WndProc);
            _deviceRegistered = true;
            _registeredHwnd = targetHwnd;
        }

        var status = new HotkeyRegistrationStatus
        {
            Id = id,
            Gesture = gesture,
            Backend = BackendType,
            IsRegistered = true,
            StatusMessage = "Listening via Raw Input (WM_INPUT) for explicitly configured gesture."
        };

        _bindings[id] = new RegisteredBinding(id, gesture, modifiers, vk, status);
        return status;
    }

    public bool Unregister(int id, nint targetHwnd)
    {
        var removed = _bindings.Remove(id);
        if (_bindings.Count == 0 && _deviceRegistered)
        {
            CleanupDevice();
        }
        return removed;
    }

    public void UnregisterAll(nint targetHwnd)
    {
        _bindings.Clear();
        _pressedVKeys.Clear();
        CleanupDevice();
    }

    public IReadOnlyList<HotkeyRegistrationStatus> GetRegistrations() =>
        _bindings.Values.Select(b => b.Status).ToList();

    private void CleanupDevice()
    {
        if (!_deviceRegistered)
        {
            return;
        }

        var rid = new[]
        {
            new Win32Methods.RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x06,
                dwFlags = Win32Methods.RIDEV_REMOVE,
                hwndTarget = nint.Zero
            }
        };

        _ = Win32Methods.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<Win32Methods.RAWINPUTDEVICE>());
        _hookSource?.RemoveHook(WndProc);
        _hookSource = null;
        _deviceRegistered = false;
        _registeredHwnd = nint.Zero;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != Win32Methods.WM_INPUT || _bindings.Count == 0)
        {
            return nint.Zero;
        }

        uint dwSize = 0;
        uint headerSize = (uint)Marshal.SizeOf<Win32Methods.RAWINPUTHEADER>();
        _ = Win32Methods.GetRawInputData(lParam, Win32Methods.RID_INPUT, nint.Zero, ref dwSize, headerSize);
        if (dwSize == 0)
        {
            return nint.Zero;
        }

        var buffer = Marshal.AllocHGlobal((int)dwSize);
        try
        {
            if (Win32Methods.GetRawInputData(lParam, Win32Methods.RID_INPUT, buffer, ref dwSize, headerSize) == dwSize)
            {
                var raw = Marshal.PtrToStructure<Win32Methods.RAWINPUT>(buffer);
                if (raw.header.dwType == Win32Methods.RIM_TYPEKEYBOARD)
                {
                    uint vk = raw.keyboard.VKey;
                    bool isBreak = (raw.keyboard.Flags & Win32Methods.RI_KEY_BREAK) != 0;

                    if (isBreak)
                    {
                        _pressedVKeys.Remove(vk);
                    }
                    else
                    {
                        bool newlyPressed = _pressedVKeys.Add(vk);
                        if (newlyPressed)
                        {
                            CheckBindings(vk, raw.header.hDevice);
                        }
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return nint.Zero;
    }

    private void CheckBindings(uint triggerVk, nint deviceHandle)
    {
        uint currentModifiers = GetCurrentModifierMask();

        foreach (var binding in _bindings.Values)
        {
            if (binding.VirtualKey == triggerVk && binding.Modifiers == currentModifiers)
            {
                HotkeyTriggered?.Invoke(this, new HotkeyEventDto
                {
                    Backend = BackendType,
                    Gesture = binding.Gesture,
                    VirtualKey = triggerVk,
                    KeyState = "Pressed (WM_INPUT)",
                    DeviceName = $"0x{deviceHandle.ToInt64():X}"
                });
            }
        }
    }

    private uint GetCurrentModifierMask()
    {
        uint mask = 0;
        if (_pressedVKeys.Contains(0x11) || _pressedVKeys.Contains(0xA2) || _pressedVKeys.Contains(0xA3))
            mask |= Win32Methods.MOD_CONTROL;
        if (_pressedVKeys.Contains(0x12) || _pressedVKeys.Contains(0xA4) || _pressedVKeys.Contains(0xA5))
            mask |= Win32Methods.MOD_ALT;
        if (_pressedVKeys.Contains(0x10) || _pressedVKeys.Contains(0xA0) || _pressedVKeys.Contains(0xA1))
            mask |= Win32Methods.MOD_SHIFT;
        if (_pressedVKeys.Contains(0x5B) || _pressedVKeys.Contains(0x5C))
            mask |= Win32Methods.MOD_WIN;
        return mask;
    }
}
