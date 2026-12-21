using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Reports;

public sealed class ReportService : IReportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly LabPaths _paths;

    public ReportService(LabPaths paths)
    {
        _paths = paths;
        _paths.EnsureDirectoriesExist();
    }

    public string ReportsDirectory => _paths.ReportsDirectory;

    public async Task ExportResultToJsonAsync(ExperimentResult result, string filePath, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var json = JsonSerializer.Serialize(result, JsonOptions);
        await File.WriteAllTextAsync(filePath, json, cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportResultToMarkdownAsync(ExperimentResult result, string filePath, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var sb = new StringBuilder();
        sb.AppendLine($"# Experiment Report: {result.ExperimentName}");
        sb.AppendLine();
        sb.AppendLine($"- **Experiment ID:** `{result.ExperimentId}`");
        sb.AppendLine($"- **Category:** `{result.Category}`");
        sb.AppendLine($"- **Final Status:** `{result.FinalStatus}`");
        sb.AppendLine($"- **Windows Version:** `{result.WindowsVersion}`");
        sb.AppendLine($"- **Application Version:** `{result.ApplicationVersion}`");
        sb.AppendLine($"- **Started (UTC):** `{result.StartedAtUtc:O}`");
        sb.AppendLine($"- **Completed (UTC):** `{result.CompletedAtUtc:O}`");
        sb.AppendLine($"- **Duration:** `{result.Duration.TotalMilliseconds:F1} ms`");
        sb.AppendLine();
        sb.AppendLine("## Summary");
        sb.AppendLine(result.Summary);
        sb.AppendLine();

        AppendDictionarySection(sb, "Parameters", result.Parameters);
        AppendDictionarySection(sb, "API Return Values", result.ApiReturnValues);
        AppendDictionarySection(sb, "Observed Results", result.ObservedResults);

        if (result.Warnings.Count > 0)
        {
            sb.AppendLine("## Warnings");
            foreach (var warning in result.Warnings)
            {
                sb.AppendLine($"- {warning}");
            }
            sb.AppendLine();
        }

        if (result.Errors.Count > 0)
        {
            sb.AppendLine("## Errors");
            foreach (var err in result.Errors)
            {
                sb.AppendLine($"- `{err}`");
            }
            sb.AppendLine();
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportLogsToJsonAsync(IEnumerable<StructuredLogEntry> entries, string filePath, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var json = JsonSerializer.Serialize(entries.ToList(), JsonOptions);
        await File.WriteAllTextAsync(filePath, json, cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportLogsToMarkdownAsync(IEnumerable<StructuredLogEntry> entries, string filePath, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var sb = new StringBuilder();
        sb.AppendLine("# Windows Visibility Research Lab — Log Export");
        sb.AppendLine();
        sb.AppendLine("| Timestamp (UTC) | Level | Module | Event | Experiment | Message |");
        sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");

        foreach (var e in entries)
        {
            var msg = e.Message.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
            sb.AppendLine($"| {e.TimestampUtc:O} | {e.Level} | {e.Module} | {e.EventName} | {e.ExperimentId ?? "-"} | {msg} |");
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), cancellationToken).ConfigureAwait(false);
    }

    private static void AppendDictionarySection(StringBuilder sb, string title, Dictionary<string, string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        sb.AppendLine($"## {title}");
        sb.AppendLine("| Key | Value |");
        sb.AppendLine("| :--- | :--- |");
        foreach (var kv in items)
        {
            sb.AppendLine($"| `{kv.Key}` | {kv.Value.Replace("|", "\\|")} |");
        }
        sb.AppendLine();
    }
}
