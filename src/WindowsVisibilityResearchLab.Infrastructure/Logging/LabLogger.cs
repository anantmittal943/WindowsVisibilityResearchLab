using System.Text.Json;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Logging;

public sealed class LabLogger : ILabLogger
{
    private readonly LabPaths _paths;
    private readonly List<StructuredLogEntry> _entries = [];
    private readonly object _sync = new();
    private readonly int _maxEntries;
    private readonly string _sessionLogFile;

    public LabLogger(LabPaths paths, int maxEntries = 2000)
    {
        _paths = paths;
        _maxEntries = Math.Max(100, maxEntries);
        _paths.EnsureDirectoriesExist();
        _sessionLogFile = Path.Combine(
            _paths.LogsDirectory,
            $"lab-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.jsonl");
    }

    public event EventHandler<StructuredLogEntry>? LogAdded;

    public string CurrentLogFilePath => _sessionLogFile;

    public void Log(
        LogLevelEntry level,
        string module,
        string eventName,
        string message,
        string? experimentId = null,
        Exception? exception = null)
    {
        var entry = new StructuredLogEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Level = level,
            ExperimentId = experimentId,
            Module = module,
            EventName = eventName,
            Message = message,
            ExceptionDetails = exception?.ToString()
        };

        lock (_sync)
        {
            _entries.Add(entry);
            if (_entries.Count > _maxEntries)
            {
                _entries.RemoveAt(0);
            }

            try
            {
                var line = JsonSerializer.Serialize(entry);
                File.AppendAllText(_sessionLogFile, line + Environment.NewLine);
            }
            catch
            {
                // Avoid throwing from logging sink on disk permission/contention errors.
            }
        }

        LogAdded?.Invoke(this, entry);
    }

    public IReadOnlyList<StructuredLogEntry> GetEntries()
    {
        lock (_sync)
        {
            return _entries.ToList();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }
}
