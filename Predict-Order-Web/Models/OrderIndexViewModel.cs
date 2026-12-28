using Predict_Order_Web.Entities;

namespace Predict_Order_Web.Models;

public class OrderIndexViewModel
{
    public OrderViewModel NewOrder { get; set; } = CreateDefaultOrder();
    public List<OrderViewModel> Orders { get; set; } = [];
    public OrderStatus? FilterStatus { get; set; }

    public int TotalCount { get; set; }
    public int InProgressCount { get; set; }
    public int CompletedCount { get; set; }
    public int DelayedCount { get; set; }

    public static OrderViewModel CreateDefaultOrder()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return new OrderViewModel
        {
            Stage1HandoverDate = today.AddDays(-8),
            Stage2HandoverDate = today.AddDays(-4),
            ExpectedCompletionDate = today.AddDays(3),
            Status = OrderStatus.InProgress
        };
    }
}
