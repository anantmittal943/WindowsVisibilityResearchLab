using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class SecurityObservabilityService : ISecurityObservabilityService
{
    private readonly IProcessInspectorService _processInspector;

    public SecurityObservabilityService(IProcessInspectorService processInspector)
    {
        _processInspector = processInspector;
    }

    public SecurityObservabilityDto CollectSnapshot(string appInstallDirectory)
    {
        var currentPid = Environment.ProcessId;
        var currentMeta = _processInspector.InspectProcessById(currentPid);
        var exePath = Environment.ProcessPath ?? currentMeta?.ExecutablePath ?? string.Empty;

        var defenderState = ReadDefenderExclusionsReadOnly(appInstallDirectory);
        var tasks = QueryApplicationScheduledTasksReadOnly();
        var startupMethod = DetectStartupMethod(tasks);

        var checklist = new List<ObservabilityChecklistItem>
        {
            new()
            {
                Indicator = "Executable Location",
                Status = exePath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)
                    ? "Warning: Located under Windows directory"
                    : $"Normal: {exePath}",
                WhySecurityToolsMonitorThis = "System binaries belong in System32/SysWOW64. Non-Microsoft binaries placed under C:\\Windows trigger MITRE T1036.005 (Masquerading) alerts."
            },
            new()
            {
                Indicator = "Process Identity & Version Metadata",
                Status = $"Name={Path.GetFileName(exePath)}, Company={currentMeta?.CompanyName ?? "N/A"}",
                WhySecurityToolsMonitorThis = "EDR/SIEM rules compare PE version strings against file path and digital signature; spoofing 'Microsoft Corporation' without a valid Microsoft signature is a high-signal anomaly."
            },
            new()
            {
                Indicator = "Authenticode Digital Signature",
                Status = currentMeta?.AuthenticodeStatus ?? "Unknown",
                WhySecurityToolsMonitorThis = "Unsigned binaries executing privileged tasks, hooks, or global capture APIs receive higher heuristic scrutiny."
            },
            new()
            {
                Indicator = "Windows Defender Exclusions",
                Status = defenderState,
                WhySecurityToolsMonitorThis = "Adding Defender exclusions (Add-MpPreference) is heavily monitored (MITRE T1562.001) because it blinds AV scanning on a directory."
            },
            new()
            {
                Indicator = "Scheduled Tasks / Persistence",
                Status = tasks.Count == 0 ? "None registered by this app" : string.Join(", ", tasks),
                WhySecurityToolsMonitorThis = "Logon scheduled tasks with RunLevel Highest are flagged as persistence/privilege mechanisms (MITRE T1053.005)."
            },
            new()
            {
                Indicator = "Screen Capture Exclusion (SetWindowDisplayAffinity)",
                Status = "Controlled sample-window research only",
                WhySecurityToolsMonitorThis = "WDA_EXCLUDEFROMCAPTURE hides a window from compositor capture; security & proctoring monitors treat unexpected affinity flags on background overlays as noteworthy."
            }
        };

        return new SecurityObservabilityDto
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            ExecutablePath = exePath,
            DigitalSignatureStatus = currentMeta?.AuthenticodeStatus ?? "Unknown",
            StartupMethod = startupMethod,
            InstallDirectory = appInstallDirectory,
            ApplicationScheduledTasks = tasks,
            DefenderInspectionStatus = defenderState,
            CurrentPid = currentPid,
            ParentPid = currentMeta?.ParentPid,
            Checklist = checklist
        };
    }

    private static string ReadDefenderExclusionsReadOnly(string appInstallDirectory)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Exclusions\Paths", writable: false);
            if (key is null)
            {
                return "No readable Defender path exclusions key (or Defender not configured).";
            }

            var names = key.GetValueNames();
            var matches = names.Where(n =>
                n.Contains("WindowsVisibilityResearchLab", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(appInstallDirectory) && n.Equals(appInstallDirectory, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            return matches.Count == 0
                ? $"Readable ({names.Length} system entries inspected; 0 matching this app)."
                : $"Found matching exclusion(s): {string.Join(", ", matches)}";
        }
        catch (UnauthorizedAccessException)
        {
            return "Access Denied (reading Defender exclusions requires Administrator privileges; read-only check did not elevate).";
        }
        catch (Exception ex)
        {
            return $"Unavailable ({ex.Message})";
        }
    }

    private static List<string> QueryApplicationScheduledTasksReadOnly()
    {
        var found = new List<string>();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = "/Query /FO LIST",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return found;
            }

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);

            foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("TaskName:", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("WindowsVisibilityResearchLab", StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(line["TaskName:".Length..].Trim());
                }
            }
        }
        catch
        {
            // Non-fatal if schtasks cannot be queried.
        }

        return found;
    }

    private static string DetectStartupMethod(List<string> tasks)
    {
        if (tasks.Count > 0)
        {
            return $"Scheduled Task ({string.Join(", ", tasks)})";
        }

        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: false);
            if (runKey?.GetValue("WindowsVisibilityResearchLab") is string val && !string.IsNullOrWhiteSpace(val))
            {
                return $"HKCU Run Registry ({val})";
            }
        }
        catch
        {
            // Ignore registry read error.
        }

        return "Manual Launch (No automatic startup configured)";
    }
}
