using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Predict_Order_Web.Entities;

public enum OrderStatus
{
    [Display(Name = "In Progress")]
    InProgress = 0,

    [Display(Name = "Completed")]
    Completed = 1
}

[Table("orders")]
[Index(nameof(OrderStartDate))]
[Index(nameof(Status))]
public class Order
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("order_start_date")]
    public DateOnly OrderStartDate { get; set; }

    [Column("stage1_handover_date")]
    public DateOnly Stage1HandoverDate { get; set; }

    [Column("stage2_handover_date")]
    public DateOnly Stage2HandoverDate { get; set; }

    [Column("expected_completion_date")]
    public DateOnly ExpectedCompletionDate { get; set; }

    [Column("actual_completion_date")]
    public DateOnly? ActualCompletionDate { get; set; }

    [Column("status")]
    public OrderStatus Status { get; set; } = OrderStatus.InProgress;

    public List<OrderDelayHistory> DelayHistories { get; set; } = [];
}
