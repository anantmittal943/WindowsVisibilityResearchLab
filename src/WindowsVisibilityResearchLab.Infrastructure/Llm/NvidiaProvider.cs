using WindowsVisibilityResearchLab.Core.Interfaces;

namespace WindowsVisibilityResearchLab.Infrastructure.Llm;

public sealed class NvidiaProvider : OpenAiCompatibleProviderBase
{
    public NvidiaProvider(HttpClient httpClient, ILabLogger logger)
        : base(httpClient, logger)
    {
    }

    public override string ProviderId => "NVIDIA";
    public override string DisplayName => "NVIDIA NIM";
    public override string DefaultBaseUrl => "https://integrate.api.nvidia.com/v1";

    protected override bool RequiresApiKey(string baseUrl)
    {
        // Local/self-hosted NIM endpoints (localhost / 127.0.0.1) may not require an API key.
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback)
        {
            return false;
        }
        return true;
    }
}
