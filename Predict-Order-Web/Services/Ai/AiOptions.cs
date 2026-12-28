namespace Predict_Order_Web.Services.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public string? ApiKey { get; set; }
    public string Model { get; set; } = "claude-sonnet-4-20250514";
    public string? BaseUrl { get; set; }
    public int MaxTokens { get; set; } = 1024;
    public double Temperature { get; set; } = 0.2;
    public int TimeoutSeconds { get; set; } = 60;
    public bool SendResponseFormat { get; set; } = true;
}
