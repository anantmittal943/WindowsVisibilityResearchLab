namespace WindowsVisibilityResearchLab.Infrastructure;

public sealed class LabPaths
{
    public LabPaths(string? baseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WindowsVisibilityResearchLab")
            : baseDirectory;
    }

    public string BaseDirectory { get; }
    public string SettingsPath => Path.Combine(BaseDirectory, "settings.json");
    public string LogsDirectory => Path.Combine(BaseDirectory, "Logs");
    public string ReportsDirectory => Path.Combine(BaseDirectory, "Reports");
    public string SecretsDirectory => Path.Combine(BaseDirectory, "Secrets");
    public string PackagingWorkspaceDirectory => Path.Combine(BaseDirectory, "PackagingLab");

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(ReportsDirectory);
        Directory.CreateDirectory(SecretsDirectory);
    }
}
