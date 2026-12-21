using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class ProcessInspectorService : IProcessInspectorService
{
    public IReadOnlyList<ProcessMetadataDto> ListProcesses(int maxCount = 200)
    {
        var list = new List<ProcessMetadataDto>();
        foreach (var proc in Process.GetProcesses().OrderBy(p => p.ProcessName).Take(maxCount))
        {
            using (proc)
            {
                list.Add(BuildLightweightDto(proc));
            }
        }
        return list;
    }

    public ProcessMetadataDto? InspectProcessById(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            var exePath = TryGetExecutablePath(proc);
            var parentPid = TryGetParentPid(proc.Id);
            string? parentName = null;
            if (parentPid is > 0)
            {
                try
                {
                    using var parent = Process.GetProcessById(parentPid.Value);
                    parentName = parent.ProcessName;
                }
                catch
                {
                    parentName = "Exited or inaccessible";
                }
            }

            DateTimeOffset? startTime = null;
            try
            {
                startTime = new DateTimeOffset(proc.StartTime.ToUniversalTime(), TimeSpan.Zero);
            }
            catch
            {
                // Access denied for protected/system processes without elevation.
            }

            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var fileMeta = InspectFile(exePath);
                if (fileMeta is not null)
                {
                    return new ProcessMetadataDto
                    {
                        Pid = proc.Id,
                        ProcessName = proc.ProcessName,
                        ExecutablePath = exePath,
                        ParentPid = parentPid,
                        ParentProcessName = parentName,
                        StartTime = startTime,
                        FileSizeBytes = fileMeta.FileSizeBytes,
                        FileVersion = fileMeta.FileVersion,
                        ProductName = fileMeta.ProductName,
                        CompanyName = fileMeta.CompanyName,
                        Publisher = fileMeta.Publisher,
                        AuthenticodeStatus = fileMeta.AuthenticodeStatus,
                        Sha256Hash = fileMeta.Sha256Hash,
                        Architecture = fileMeta.Architecture,
                        InspectionNotes = fileMeta.InspectionNotes
                    };
                }
            }

            return new ProcessMetadataDto
            {
                Pid = proc.Id,
                ProcessName = proc.ProcessName,
                ExecutablePath = string.IsNullOrWhiteSpace(exePath) ? "<Access Denied or Unavailable>" : exePath,
                ParentPid = parentPid,
                ParentProcessName = parentName,
                StartTime = startTime,
                Architecture = "Unknown",
                AuthenticodeStatus = "Unavailable (executable path inaccessible)",
                InspectionNotes = ["Full executable metadata requires read access to the backing binary."]
            };
        }
        catch
        {
            return null;
        }
    }

    public ProcessMetadataDto? InspectFile(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            return null;
        }

        var notes = new List<string>();
        var fi = new FileInfo(executablePath);
        FileVersionInfo? fvi = null;
        try
        {
            fvi = FileVersionInfo.GetVersionInfo(executablePath);
        }
        catch (Exception ex)
        {
            notes.Add($"FileVersionInfo error: {ex.Message}");
        }

        string? sha256 = null;
        try
        {
            using var stream = File.OpenRead(executablePath);
            var hash = SHA256.HashData(stream);
            sha256 = Convert.ToHexString(hash).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            notes.Add($"SHA-256 read error: {ex.Message}");
        }

        var (authStatus, publisher) = InspectAuthenticode(executablePath);
        var arch = ReadPeArchitecture(executablePath);

        return new ProcessMetadataDto
        {
            Pid = 0,
            ProcessName = Path.GetFileNameWithoutExtension(executablePath),
            ExecutablePath = executablePath,
            FileSizeBytes = fi.Length,
            FileVersion = fvi?.FileVersion,
            ProductName = fvi?.ProductName,
            CompanyName = fvi?.CompanyName,
            Publisher = publisher,
            AuthenticodeStatus = authStatus,
            Sha256Hash = sha256,
            Architecture = arch,
            InspectionNotes = notes
        };
    }

    private static ProcessMetadataDto BuildLightweightDto(Process proc)
    {
        var path = TryGetExecutablePath(proc);
        return new ProcessMetadataDto
        {
            Pid = proc.Id,
            ProcessName = proc.ProcessName,
            ExecutablePath = string.IsNullOrWhiteSpace(path) ? "<Restricted>" : path
        };
    }

    private static string TryGetExecutablePath(Process proc)
    {
        try
        {
            return proc.MainModule?.FileName ?? string.Empty;
        }
        catch
        {
            var handle = Win32Methods.OpenProcess(Win32Methods.PROCESS_QUERY_LIMITED_INFORMATION, false, proc.Id);
            if (handle == nint.Zero)
            {
                return string.Empty;
            }

            try
            {
                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                return Win32Methods.QueryFullProcessImageName(handle, 0, sb, ref size)
                    ? sb.ToString()
                    : string.Empty;
            }
            finally
            {
                Win32Methods.CloseHandle(handle);
            }
        }
    }

    private static int? TryGetParentPid(int pid)
    {
        var handle = Win32Methods.OpenProcess(Win32Methods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == nint.Zero)
        {
            return null;
        }

        try
        {
            var pbi = new Win32Methods.PROCESS_BASIC_INFORMATION();
            int status = Win32Methods.NtQueryInformationProcess(
                handle,
                0,
                ref pbi,
                Marshal.SizeOf<Win32Methods.PROCESS_BASIC_INFORMATION>(),
                out _);

            return status == 0 ? pbi.InheritedFromUniqueProcessId.ToInt32() : null;
        }
        finally
        {
            Win32Methods.CloseHandle(handle);
        }
    }

    private static (string Status, string? Publisher) InspectAuthenticode(string filePath)
    {
        try
        {
            var cert = X509CertificateLoader.LoadCertificateFromFile(filePath);
            using var cert2 = new X509Certificate2(cert);
            bool validChain = cert2.Verify();
            var subject = cert2.GetNameInfo(X509NameType.SimpleName, false);
            return (validChain ? "Signed (Valid Chain)" : "Signed (Chain Unverified/Catalog-Signed)", subject);
        }
        catch (CryptographicException)
        {
            return ("Unsigned or Catalog-Signed (No Embedded Authenticode)", null);
        }
        catch (Exception ex)
        {
            return ($"Signature Check Error: {ex.Message}", null);
        }
    }

    private static string ReadPeArchitecture(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            using var br = new BinaryReader(fs);
            if (fs.Length < 0x40 || br.ReadUInt16() != 0x5A4D)
            {
                return "Not a valid PE";
            }

            fs.Seek(0x3C, SeekOrigin.Begin);
            int peOffset = br.ReadInt32();
            if (peOffset < 0 || peOffset + 6 >= fs.Length)
            {
                return "Invalid PE header";
            }

            fs.Seek(peOffset, SeekOrigin.Begin);
            if (br.ReadUInt32() != 0x00004550)
            {
                return "Invalid PE signature";
            }

            ushort machine = br.ReadUInt16();
            return machine switch
            {
                0x8664 => "x64 (AMD64)",
                0x014C => "x86 (I386)",
                0xAA64 => "ARM64",
                _ => $"Machine 0x{machine:X4}"
            };
        }
        catch
        {
            return "Unknown";
        }
    }
}
