using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Llm;

public sealed class OpenRouterProvider : OpenAiCompatibleProviderBase
{
    public OpenRouterProvider(HttpClient httpClient, ILabLogger logger)
        : base(httpClient, logger)
    {
    }

    public override string ProviderId => "OpenRouter";
    public override string DisplayName => "OpenRouter";
    public override string DefaultBaseUrl => "https://openrouter.ai/api/v1";

    protected override void AddCustomHeaders(HttpRequestMessage httpRequest, LlmRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.HttpReferer))
        {
            httpRequest.Headers.TryAddWithoutValidation("HTTP-Referer", request.HttpReferer);
        }

        if (!string.IsNullOrWhiteSpace(request.AppTitle))
        {
            httpRequest.Headers.TryAddWithoutValidation("X-OpenRouter-Title", request.AppTitle);
        }
    }
}
