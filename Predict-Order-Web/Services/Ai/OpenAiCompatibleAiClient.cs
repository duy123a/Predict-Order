using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Predict_Order_Web.Services.Ai;

public sealed class OpenAiCompatibleAiClient(HttpClient httpClient, IOptions<AiOptions> options) : IAiCompletionClient
{
    private const string DefaultEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
    private readonly AiOptions _options = options.Value;

    public string ProviderName => "OpenAI-Compatible";

    public async Task<AiCompletionResponse> CompleteAsync(AiCompletionRequest request, CancellationToken ct = default)
    {
        var endpoint = string.IsNullOrWhiteSpace(_options.BaseUrl) ? DefaultEndpoint : _options.BaseUrl;
        var model = string.IsNullOrWhiteSpace(_options.Model) ? "gemini-2.5-flash" : _options.Model;

        if (string.IsNullOrWhiteSpace(_options.ApiKey)
            && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            && !uri.IsLoopback)
        {
            throw new InvalidOperationException("Ai:ApiKey is required in appsettings.json.");
        }

        httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(5, _options.TimeoutSeconds));

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["max_tokens"] = _options.MaxTokens,
            ["temperature"] = _options.Temperature,
            ["messages"] = new[]
            {
                new { role = "system", content = request.SystemPrompt },
                new { role = "user", content = request.UserPrompt }
            }
        };

        if (request.RequireJson && _options.SendResponseFormat)
        {
            payload["response_format"] = new { type = "json_object" };
        }

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        using var res = await httpClient.SendAsync(httpReq, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"AI API error {(int)res.StatusCode}: {body}");
        }

        using var doc = JsonDocument.Parse(body);
        var text = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        return new AiCompletionResponse(text, ProviderName, model);
    }
}
