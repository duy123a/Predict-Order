using System.Text.Json;
using Predict_Order_Web.Entities;
using Predict_Order_Web.Models;
using Predict_Order_Web.Services.Ai;

namespace Predict_Order_Web.Services;

public static class OrderDelayPromptBuilder
{
    private const string SystemPrompt =
        """
        You are an expert Order Delay Prediction Analyst.
        You are given a quantitative probability prediction and per-feature impacts from a trained ML.NET FastTree model, along with the target order's pre-logged delay risks, top historical delay reasons, and the closest completed historical orders (standardized z-score distance).
        Anchor your final "delayProbability" close to "mlPrediction.delayProbability". Adjust it meaningfully ONLY if "targetOrder.preLoggedReasons" introduces active risk signals unseen by the schedule-only ML model.
        Return ONLY a valid raw JSON object (no markdown fences, no commentary) matching this exact schema:
        {
          "risk": "LOW" | "MEDIUM" | "HIGH",
          "delayProbability": <integer 0-100>,
          "reasons": ["concise evidence-backed reason", ...],
          "recommendations": ["concise actionable mitigation", ...]
        }
        Risk band rules:
        - LOW: delayProbability 0-34
        - MEDIUM: delayProbability 35-69
        - HIGH: delayProbability 70-100
        Ground every reason and recommendation strictly in the supplied ML feature impacts, pre-logged risks, and historical order outcomes.
        """;

    public static AiCompletionRequest Build(
        Order target,
        MlPredictionSummary mlPrediction,
        List<OrderTrainingService.ReasonStat> topHistoricalReasons,
        List<SimilarOrderMatch> similarOrders)
    {
        var startToStage1 = target.Stage1HandoverDate.DayNumber - target.OrderStartDate.DayNumber;
        var stage1To2 = target.Stage2HandoverDate.DayNumber - target.Stage1HandoverDate.DayNumber;
        var stage2ToExp = target.ExpectedCompletionDate.DayNumber - target.Stage2HandoverDate.DayNumber;

        var userPayload = new
        {
            targetOrder = new
            {
                id = target.Id,
                orderStartDate = target.OrderStartDate.ToString("yyyy-MM-dd"),
                stage1HandoverDate = target.Stage1HandoverDate.ToString("yyyy-MM-dd"),
                stage2HandoverDate = target.Stage2HandoverDate.ToString("yyyy-MM-dd"),
                expectedCompletionDate = target.ExpectedCompletionDate.ToString("yyyy-MM-dd"),
                actualCompletionDate = target.ActualCompletionDate?.ToString("yyyy-MM-dd"),
                status = target.Status.ToString(),
                startToStage1Days = startToStage1,
                stage1ToStage2Days = stage1To2,
                stage2ToExpectedDays = stage2ToExp,
                totalPlannedDays = startToStage1 + stage1To2 + stage2ToExp,
                orderStartMonth = target.OrderStartDate.Month,
                orderStartDayOfWeek = target.OrderStartDate.DayOfWeek.ToString(),
                preLoggedReasons = target.DelayHistories
                    .OrderByDescending(h => h.CreatedAt)
                    .Select(h => h.Reason)
                    .ToList()
            },
            mlPrediction,
            topHistoricalDelayReasons = topHistoricalReasons,
            similarHistoricalOrders = similarOrders.Select(s => new
            {
                orderId = s.OrderId,
                similarityPercent = s.SimilarityPercent,
                startToStage1Days = s.StartToStage1Days,
                stage1ToStage2Days = s.Stage1ToStage2Days,
                stage2ToExpectedDays = s.Stage2ToExpectedDays,
                orderStartMonth = s.OrderStartMonth,
                delayDays = s.DelayDays,
                isDelayed = s.IsDelayed,
                reasons = s.ReasonsText
            }).ToList()
        };

        return new AiCompletionRequest(
            SystemPrompt,
            JsonSerializer.Serialize(userPayload),
            RequireJson: true);
    }
}
