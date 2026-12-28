namespace Predict_Order_Web.Services.Ai;

public sealed record AiCompletionRequest(string SystemPrompt, string UserPrompt, bool RequireJson = true);

public sealed record AiCompletionResponse(string Content, string Provider, string Model);

public interface IAiCompletionClient
{
    string ProviderName { get; }
    Task<AiCompletionResponse> CompleteAsync(AiCompletionRequest request, CancellationToken ct = default);
}
