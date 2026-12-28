using System.Text.Json.Serialization;

namespace Predict_Order_Web.Models;

public sealed class DelayPredictionResult
{
    [JsonPropertyName("risk")]
    public string Risk { get; set; } = "LOW";

    [JsonPropertyName("delayProbability")]
    public int DelayProbability { get; set; }

    [JsonPropertyName("reasons")]
    public List<string> Reasons { get; set; } = [];

    [JsonPropertyName("recommendations")]
    public List<string> Recommendations { get; set; } = [];
}

public sealed record FeatureImpact(
    string Feature,
    double Value,
    double DatasetMean,
    double ProbabilityDeltaPct);

public sealed record MlPredictionSummary(
    string Algorithm,
    int DelayProbability,
    string Risk,
    double Accuracy,
    double Auc,
    double F1Score,
    List<FeatureImpact> FeatureImpacts);

public sealed record SimilarOrderMatch(
    int OrderId,
    double SimilarityPercent,
    int StartToStage1Days,
    int Stage1ToStage2Days,
    int Stage2ToExpectedDays,
    int OrderStartMonth,
    int DelayDays,
    bool IsDelayed,
    string ReasonsText);

public sealed record OrderAnalysisResponse(
    int OrderId,
    MlPredictionSummary MlPrediction,
    DelayPredictionResult Prediction,
    List<SimilarOrderMatch> SimilarOrders,
    string Provider,
    string Model,
    DateTime TrainedAt,
    int TotalTrainedSamples);
