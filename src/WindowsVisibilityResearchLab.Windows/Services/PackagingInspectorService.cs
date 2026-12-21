using System.Diagnostics;
using System.IO;
using System.Text;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class PackagingInspectorService : IPackagingInspectorService
{
    public async Task<IReadOnlyList<PackagingProfileResult>> RunPackagingComparisonAsync(
        string workingDirectory,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(workingDirectory);
        var sampleDir = Path.Combine(workingDirectory, "SampleProbeApp");
        Directory.CreateDirectory(sampleDir);

        var csprojPath = Path.Combine(sampleDir, "SampleProbeApp.csproj");
        var programPath = Path.Combine(sampleDir, "Program.cs");

        await File.WriteAllTextAsync(csprojPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net9.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """, cancellationToken).ConfigureAwait(false);

        await File.WriteAllTextAsync(programPath, """
            Console.WriteLine($"Runtime={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
            """, cancellationToken).ConfigureAwait(false);

        var profiles = new (string Name, string Args, bool RequiresRuntime)[]
        {
            ("Framework-Dependent (FDD)", "publish -c Release -r win-x64 --self-contained false", true),
            ("Self-Contained (SCD)", "publish -c Release -r win-x64 --self-contained true", false),
            ("Self-Contained Single-File", "publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true", false)
        };

        var results = new List<PackagingProfileResult>();

        foreach (var (name, baseArgs, requiresRuntime) in profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var outDir = Path.Combine(workingDirectory, "out", name.Replace(" ", "_").Replace("(", "").Replace(")", ""));
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
            Directory.CreateDirectory(outDir);

            var fullArgs = $"{baseArgs} -o \"{outDir}\"";
            var (exitCode, stdErr) = await RunDotnetAsync(sampleDir, fullArgs, cancellationToken).ConfigureAwait(false);

            if (exitCode != 0)
            {
                results.Add(new PackagingProfileResult
                {
                    ModeName = name,
                    PublishArguments = fullArgs,
                    OutputPath = outDir,
                    RequiresInstalledRuntime = requiresRuntime,
                    RuntimeVersion = Environment.Version.ToString(),
                    Notes = $"Publish failed (exit {exitCode}): {stdErr}"
                });
                continue;
            }

            var files = Directory.GetFiles(outDir, "*", SearchOption.AllDirectories)
                .Select(f => new FileInfo(f))
                .ToList();

            var exePath = Path.Combine(outDir, "SampleProbeApp.exe");
            long exeSize = File.Exists(exePath) ? new FileInfo(exePath).Length : 0;
            long totalSize = files.Sum(f => f.Length);

            var markers = File.Exists(exePath)
                ? await InspectBinaryMarkersAsync(exePath, cancellationToken).ConfigureAwait(false)
                : [];

            var (startupDuration, runtimeLine, tempFiles) = File.Exists(exePath)
                ? await MeasureStartupAndTempExtractionAsync(exePath, cancellationToken).ConfigureAwait(false)
                : (null, string.Empty, new List<string>());

            results.Add(new PackagingProfileResult
            {
                ModeName = name,
                PublishArguments = fullArgs,
                OutputPath = outDir,
                TotalOutputBytes = totalSize,
                MainExecutableBytes = exeSize,
                FileCount = files.Count,
                RequiresInstalledRuntime = requiresRuntime,
                RuntimeVersion = string.IsNullOrWhiteSpace(runtimeLine) ? Environment.Version.ToString() : runtimeLine,
                StartupDuration = startupDuration,
                ObservedTempFiles = tempFiles,
                EmbeddedIndicators = markers,
                Notes = "Published and measured successfully."
            });
        }

        return results;
    }

    private static async Task<(int ExitCode, string StdErr)> RunDotnetAsync(
        string workingDir,
        string arguments,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = arguments,
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet CLI.");
        var stdErrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        _ = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (proc.ExitCode, await stdErrTask.ConfigureAwait(false));
    }

    private static async Task<(TimeSpan? Duration, string OutputLine, List<string> TempFiles)> MeasureStartupAndTempExtractionAsync(
        string exePath,
        CancellationToken cancellationToken)
    {
        var netTempRoot = Path.Combine(Path.GetTempPath(), ".net", "SampleProbeApp");
        var sw = Stopwatch.StartNew();

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return (null, string.Empty, []);
        }

        var output = await proc.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        sw.Stop();

        var tempFiles = new List<string>();
        if (Directory.Exists(netTempRoot))
        {
            tempFiles.AddRange(Directory.GetFiles(netTempRoot, "*", SearchOption.AllDirectories).Take(20));
        }

        return (sw.Elapsed, output.Trim(), tempFiles);
    }

    private static async Task<List<string>> InspectBinaryMarkersAsync(string exePath, CancellationToken cancellationToken)
    {
        var markersToCheck = new[]
        {
            "singlefilehost.exe",
            "DotNetRuntimeInfo",
            "CLRDEBUGINFO",
            "MINIDUMP_EMBEDDED_AUXILIARY_PROVIDER",
            "apphost"
        };

        var bytes = await File.ReadAllBytesAsync(exePath, cancellationToken).ConfigureAwait(false);
        var ascii = Encoding.ASCII.GetString(bytes);
        var found = new List<string>();

        foreach (var marker in markersToCheck)
        {
            if (ascii.Contains(marker, StringComparison.Ordinal))
            {
                found.Add(marker);
            }
        }

        return found;
    }
}
