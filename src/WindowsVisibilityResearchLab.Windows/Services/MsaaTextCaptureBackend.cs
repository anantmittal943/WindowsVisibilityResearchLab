using System.Runtime.InteropServices;
using System.Text;
using Accessibility;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Windows.Services;

public static class MsaaTextCaptureBackend
{
    private const uint OBJID_CLIENT = 0xFFFFFFFC;
    private const int CHILDID_SELF = 0;

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(
        nint hwnd,
        uint dwId,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppvObject);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(
        IAccessible paccContainer,
        int iChildStart,
        int cChildren,
        [Out] object[] rgvarChildren,
        out int pcObtained);

    public static TextCaptureResult Extract(nint hwnd, string windowTitle, string processName)
    {
        var diag = new CaptureDiagnostics
        {
            ActiveWindowTitle = windowTitle,
            ActiveProcessName = processName,
            IsBrowserDetected = processName.Equals("chrome", StringComparison.OrdinalIgnoreCase)
                             || processName.Equals("msedge", StringComparison.OrdinalIgnoreCase)
        };

        if (hwnd == nint.Zero)
        {
            diag.FailureReason = "No active target window handle for MSAA.";
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        try
        {
            var iid = typeof(IAccessible).GUID;
            int hr = AccessibleObjectFromWindow(hwnd, OBJID_CLIENT, ref iid, out var obj);
            if (hr != 0 || obj is not IAccessible root)
            {
                diag.FailureReason = $"AccessibleObjectFromWindow failed (HRESULT 0x{hr:X8}).";
                return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
            }

            var sb = new StringBuilder();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(windowTitle))
            {
                seen.Add(windowTitle.Trim());
            }

            int visited = 0;
            WalkAccessible(root, sb, seen, depth: 0, maxDepth: 7, ref visited);

            var text = sb.ToString().Trim();
            diag.ExtractedCharCount = text.Length;

            if (!TextCaptureService.IsMeaningfulContent(text, windowTitle))
            {
                diag.IsTitleOnlyWarning = true;
                diag.FailureReason = "MSAA returned only browser shell/title text (no webpage DOM exposed via IAccessible).";
                return new TextCaptureResult
                {
                    Success = false,
                    PageTitle = windowTitle,
                    SourceUsed = TextCaptureSource.None,
                    SourceDescription = diag.FailureReason,
                    Diagnostics = diag
                };
            }

            diag.SourceUsed = TextCaptureSource.Msaa;
            return new TextCaptureResult
            {
                Success = true,
                Text = text,
                PageTitle = windowTitle,
                SourceUsed = TextCaptureSource.Msaa,
                SourceDescription = $"MSAA IAccessible ({processName})",
                Diagnostics = diag
            };
        }
        catch (Exception ex)
        {
            diag.FailureReason = $"MSAA error: {ex.Message}";
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }
    }

    private static void WalkAccessible(
        IAccessible acc,
        StringBuilder sb,
        HashSet<string> seen,
        int depth,
        int maxDepth,
        ref int visited)
    {
        if (depth > maxDepth || visited > 300 || sb.Length > 12000)
        {
            return;
        }

        visited++;
        try
        {
            string? name = null;
            string? val = null;
            try { name = acc.get_accName(CHILDID_SELF)?.Trim(); } catch { }
            try { val = acc.get_accValue(CHILDID_SELF)?.Trim(); } catch { }

            if (!string.IsNullOrWhiteSpace(val) && !TextCaptureService.IsIgnoredShellLabel(val) && seen.Add(val))
            {
                sb.AppendLine(val);
            }
            if (!string.IsNullOrWhiteSpace(name) && name.Length > 1 && !TextCaptureService.IsIgnoredShellLabel(name) && seen.Add(name))
            {
                sb.AppendLine(name);
            }

            int childCount = 0;
            try { childCount = acc.accChildCount; } catch { }
            if (childCount <= 0)
            {
                return;
            }

            int toFetch = Math.Min(childCount, 40);
            var children = new object[toFetch];
            if (AccessibleChildren(acc, 0, toFetch, children, out int obtained) != 0)
            {
                return;
            }

            for (int i = 0; i < obtained && visited <= 300; i++)
            {
                if (children[i] is IAccessible childAcc)
                {
                    WalkAccessible(childAcc, sb, seen, depth + 1, maxDepth, ref visited);
                }
                else if (children[i] is int childId)
                {
                    try
                    {
                        var childName = acc.get_accName(childId)?.Trim();
                        if (!string.IsNullOrWhiteSpace(childName) && childName.Length > 1 &&
                            !TextCaptureService.IsIgnoredShellLabel(childName) && seen.Add(childName))
                        {
                            sb.AppendLine(childName);
                        }
                    }
                    catch { }
                }
            }
        }
        catch
        {
            // Ignore transient COM errors from inaccessible controls.
        }
    }
}
