using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PosApi.Services;

public record CopilotAskRequestDto(string Question);

public interface ICopilotClient
{
    Task<object?> AskAsync(string question, CancellationToken ct = default);
}

public class CopilotClient : ICopilotClient
{
    public const string HttpClientName = "AiCopilotClient";
    private readonly IHttpClientFactory _factory;
    private readonly IConfiguration _config;
    private readonly ILogger<CopilotClient> _logger;

    public CopilotClient(IHttpClientFactory factory, IConfiguration config, ILogger<CopilotClient> logger)
    {
        _factory = factory;
        _config = config;
        _logger = logger;
    }

    public async Task<object?> AskAsync(string question, CancellationToken ct = default)
    {
        var baseUrl = _config["AiService:BaseUrl"];
        var token = _config["AiService:InternalToken"];
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("AiService configuration missing");

        try
        {
            var payload = new { question };
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/v1/ai/copilot/ask")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var client = _factory.CreateClient(HttpClientName);
            client.Timeout = TimeSpan.FromSeconds(15);

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("ai-service copilot ask returned {Status}", (int)resp.StatusCode);
                return null;
            }
            return await resp.Content.ReadFromJsonAsync<object>(cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to call ai-service copilot ask");
            throw;
        }
    }
}
