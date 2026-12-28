using Predict_Order_Web.Entities;

namespace Predict_Order_Web.Models;

public sealed record TrainingStatusViewModel(
    string Algorithm,
    DateTime TrainedAt,
    int TotalSamples,
    int DelayedSamples,
    double OverallDelayRate,
    double Accuracy,
    double Auc,
    double F1Score);

public class OrderIndexViewModel
{
    public OrderViewModel NewOrder { get; set; } = CreateDefaultOrder();
    public List<OrderViewModel> Orders { get; set; } = [];
    public OrderStatus? FilterStatus { get; set; }

    public int TotalCount { get; set; }
    public int InProgressCount { get; set; }
    public int CompletedCount { get; set; }
    public int DelayedCount { get; set; }

    public TrainingStatusViewModel? LatestTraining { get; set; }
    public string ActiveAiProvider { get; set; } = "OpenAI-Compatible";
    public bool IsAiConfigured { get; set; }

    public static OrderViewModel CreateDefaultOrder()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return new OrderViewModel
        {
            OrderStartDate = today.AddDays(-12),
            Stage1HandoverDate = today.AddDays(-8),
            Stage2HandoverDate = today.AddDays(-4),
            ExpectedCompletionDate = today.AddDays(3),
            Status = OrderStatus.InProgress
        };
    }
}
