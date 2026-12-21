using WindowsVisibilityResearchLab.Core.Interfaces;

namespace WindowsVisibilityResearchLab.Infrastructure.Llm;

public sealed class GroqProvider : OpenAiCompatibleProviderBase
{
    public GroqProvider(HttpClient httpClient, ILabLogger logger)
        : base(httpClient, logger)
    {
    }

    public override string ProviderId => "Groq";
    public override string DisplayName => "Groq";
    public override string DefaultBaseUrl => "https://api.groq.com/openai/v1";
}
