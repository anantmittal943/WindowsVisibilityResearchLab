using WindowsVisibilityResearchLab.Core.Enums;

namespace WindowsVisibilityResearchLab.Core.Models;

public sealed class ExperimentParameters
{
    public Dictionary<string, object?> Values { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public T GetValue<T>(string key, T defaultValue)
    {
        if (Values.TryGetValue(key, out var raw) && raw is T typed)
        {
            return typed;
        }

        return defaultValue;
    }
}

public sealed class ExperimentResult
{
    public string ExperimentId { get; init; } = string.Empty;
    public string ExperimentName { get; init; } = string.Empty;
    public ExperimentCategory Category { get; init; }
    public ExperimentStatus FinalStatus { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset CompletedAtUtc { get; init; }
    public TimeSpan Duration => CompletedAtUtc - StartedAtUtc;
    public string Summary { get; init; } = string.Empty;
    public string WindowsVersion { get; init; } = Environment.OSVersion.VersionString;
    public string ApplicationVersion { get; init; } = "1.0.0";
    public Dictionary<string, string> Parameters { get; init; } = new();
    public Dictionary<string, string> ApiReturnValues { get; init; } = new();
    public Dictionary<string, string> ObservedResults { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public List<string> Errors { get; init; } = new();
    public byte[]? CapturedImagePng { get; init; }
}

public sealed class StructuredLogEntry
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public LogLevelEntry Level { get; init; }
    public string? ExperimentId { get; init; }
    public string Module { get; init; } = string.Empty;
    public string EventName { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? ExceptionDetails { get; init; }
}

public sealed class EnvironmentSnapshot
{
    public string ApplicationVersion { get; init; } = string.Empty;
    public string WindowsVersion { get; init; } = string.Empty;
    public string WindowsBuild { get; init; } = string.Empty;
    public string DotNetRuntime { get; init; } = string.Empty;
    public double DpiScale { get; init; }
    public string PrimaryResolution { get; init; } = string.Empty;
    public int MonitorCount { get; init; }
    public string ProcessArchitecture { get; init; } = string.Empty;
}
