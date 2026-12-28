using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Predict_Order_Web.Data;
using Predict_Order_Web.Entities;
using Predict_Order_Web.Models;
using Predict_Order_Web.Services.Ai;

namespace Predict_Order_Web.Services;

public sealed class OrderDelayPredictionService(
    AppDbContext db,
    OrderTrainingService trainingService,
    IAiCompletionClient aiClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<OrderAnalysisResponse> AnalyzeOrderAsync(
        int orderId,
        bool useAi = false,
        CancellationToken ct = default)
    {
        var order = await db.Orders
            .AsNoTracking()
            .Include(o => o.DelayHistories)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException($"Order #{orderId} not found.");

        var mlBundle = await trainingService.PredictAndRetrieveAsync(order, topK: 5, ct)
            ?? throw new InvalidOperationException("ML model is not trained yet. Click 'Train Model' first.");

        var (snapshot, mlPrediction, similarOrders, topReasons) = mlBundle;

        if (!useAi)
        {
            var localPrediction = BuildMlOnlyPrediction(order, mlPrediction, similarOrders);
            return new OrderAnalysisResponse(
                order.Id,
                mlPrediction,
                localPrediction,
                similarOrders,
                "Local (ML-only)",
                mlPrediction.Algorithm,
                snapshot.TrainedAt,
                snapshot.TotalSamples);
        }

        var promptRequest = OrderDelayPromptBuilder.Build(order, mlPrediction, topReasons, similarOrders);
        var aiResponse = await aiClient.CompleteAsync(promptRequest, ct);

        var prediction = ParseAndNormalize(aiResponse.Content);

        return new OrderAnalysisResponse(
            order.Id,
            mlPrediction,
            prediction,
            similarOrders,
            aiResponse.Provider,
            aiResponse.Model,
            snapshot.TrainedAt,
            snapshot.TotalSamples);
    }

    private static DelayPredictionResult BuildMlOnlyPrediction(
        Order order,
        MlPredictionSummary ml,
        List<SimilarOrderMatch> similarOrders)
    {
        var reasons = new List<string>();

        foreach (var h in order.DelayHistories.OrderByDescending(h => h.CreatedAt))
        {
            reasons.Add($"Pre-logged risk: {h.Reason}");
        }

        foreach (var fi in ml.FeatureImpacts.Where(f => f.ProbabilityDeltaPct >= 1.0).Take(3))
        {
            reasons.Add($"{fi.Feature} = {fi.Value} (avg {fi.DatasetMean}) increased delay probability by +{fi.ProbabilityDeltaPct}%.");
        }

        var recurring = similarOrders
            .Where(s => s.IsDelayed && !string.IsNullOrWhiteSpace(s.ReasonsText))
            .SelectMany(s => s.ReasonsText.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .GroupBy(r => r, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(2);

        foreach (var g in recurring)
        {
            reasons.Add($"Recurring issue in similar orders: {g.First()} ({g.Count()}x).");
        }

        if (reasons.Count == 0)
        {
            reasons.Add("Schedule features align with on-time historical orders.");
        }

        var recommendations = ml.Risk switch
        {
            "HIGH" => new List<string>
            {
                "Escalate schedule and supplier handoff immediately with a recovery plan.",
                "Add buffer capacity or expedite processing to protect the expected date."
            },
            "MEDIUM" => new List<string>
            {
                "Monitor Stage 2 handover and processing milestones closely.",
                "Prepare contingency capacity if upstream prep slips further."
            },
            _ => new List<string>
            {
                "Keep standard tracking cadence; no urgent intervention required."
            }
        };

        if (order.DelayHistories.Count > 0)
        {
            recommendations.Add("Review mitigation status for pre-logged delay risks.");
        }

        return new DelayPredictionResult
        {
            Risk = ml.Risk,
            DelayProbability = ml.DelayProbability,
            Reasons = reasons,
            Recommendations = recommendations
        };
    }

    private static DelayPredictionResult ParseAndNormalize(string rawContent)
    {
        var cleaned = rawContent.Trim();
        if (cleaned.StartsWith("```"))
        {
            var firstNewLine = cleaned.IndexOf('\n');
            if (firstNewLine >= 0) cleaned = cleaned[(firstNewLine + 1)..];
            var lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) cleaned = cleaned[..lastFence];
            cleaned = cleaned.Trim();
        }

        var startIdx = cleaned.IndexOf('{');
        var endIdx = cleaned.LastIndexOf('}');
        if (startIdx < 0 || endIdx <= startIdx)
        {
            throw new InvalidOperationException($"AI returned non-JSON output: {rawContent}");
        }

        var jsonSlice = cleaned[startIdx..(endIdx + 1)];
        var parsed = JsonSerializer.Deserialize<DelayPredictionResult>(jsonSlice, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize AI prediction JSON.");

        parsed.DelayProbability = Math.Clamp(parsed.DelayProbability, 0, 100);
        parsed.Risk = parsed.Risk?.Trim().ToUpperInvariant() switch
        {
            "LOW" => "LOW",
            "MEDIUM" => "MEDIUM",
            "HIGH" => "HIGH",
            _ => parsed.DelayProbability >= 70 ? "HIGH" : parsed.DelayProbability >= 35 ? "MEDIUM" : "LOW"
        };
        parsed.Reasons ??= [];
        parsed.Recommendations ??= [];

        return parsed;
    }
}
