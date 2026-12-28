using System.ComponentModel.DataAnnotations;
using Predict_Order_Web.Entities;

namespace Predict_Order_Web.Models;

public class OrderViewModel : IValidatableObject
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Order start date is required.")]
    [Display(Name = "Order Start Date")]
    public DateOnly OrderStartDate { get; set; }

    [Required(ErrorMessage = "Stage 1 handover date is required.")]
    [Display(Name = "Stage 1 Handover (Materials)")]
    public DateOnly Stage1HandoverDate { get; set; }

    [Required(ErrorMessage = "Stage 2 handover date is required.")]
    [Display(Name = "Stage 2 Handover (Processing)")]
    public DateOnly Stage2HandoverDate { get; set; }

    [Required(ErrorMessage = "Expected completion date is required.")]
    [Display(Name = "Expected Completion Date")]
    public DateOnly ExpectedCompletionDate { get; set; }

    [Display(Name = "Actual Completion Date")]
    public DateOnly? ActualCompletionDate { get; set; }

    [Required]
    [Display(Name = "Status")]
    public OrderStatus Status { get; set; } = OrderStatus.InProgress;

    public int? DelayDays => ActualCompletionDate.HasValue
        ? ActualCompletionDate.Value.DayNumber - ExpectedCompletionDate.DayNumber
        : null;

    public bool IsDelayed => DelayDays > 0;

    public List<DelayHistoryItemViewModel> DelayHistories { get; set; } = [];

    public static OrderViewModel FromEntity(Order e) => new()
    {
        Id = e.Id,
        OrderStartDate = e.OrderStartDate,
        Stage1HandoverDate = e.Stage1HandoverDate,
        Stage2HandoverDate = e.Stage2HandoverDate,
        ExpectedCompletionDate = e.ExpectedCompletionDate,
        ActualCompletionDate = e.ActualCompletionDate,
        Status = e.Status,
        DelayHistories = e.DelayHistories
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new DelayHistoryItemViewModel(h.Id, h.Reason, h.DelayDays, h.CreatedAt))
            .ToList()
    };

    public Order ToEntity() => new()
    {
        OrderStartDate = OrderStartDate,
        Stage1HandoverDate = Stage1HandoverDate,
        Stage2HandoverDate = Stage2HandoverDate,
        ExpectedCompletionDate = ExpectedCompletionDate,
        ActualCompletionDate = ActualCompletionDate,
        Status = Status
    };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Stage1HandoverDate < OrderStartDate)
        {
            yield return new ValidationResult(
                "Stage 1 handover date must be >= Order start date.",
                [nameof(Stage1HandoverDate)]);
        }

        if (Stage2HandoverDate < Stage1HandoverDate)
        {
            yield return new ValidationResult(
                "Stage 2 handover date must be >= Stage 1 handover date.",
                [nameof(Stage2HandoverDate)]);
        }

        if (ExpectedCompletionDate < Stage2HandoverDate)
        {
            yield return new ValidationResult(
                "Expected completion date must be >= Stage 2 handover date.",
                [nameof(ExpectedCompletionDate)]);
        }

        if (Status == OrderStatus.Completed)
        {
            if (!ActualCompletionDate.HasValue)
            {
                yield return new ValidationResult(
                    "Actual completion date is required when status is Completed.",
                    [nameof(ActualCompletionDate)]);
            }
            else if (ActualCompletionDate.Value < Stage2HandoverDate)
            {
                yield return new ValidationResult(
                    "Actual completion date must be >= Stage 2 handover date.",
                    [nameof(ActualCompletionDate)]);
            }
        }
        else if (ActualCompletionDate.HasValue)
        {
            yield return new ValidationResult(
                "Actual completion date must be empty when status is In Progress.",
                [nameof(ActualCompletionDate)]);
        }
    }
}

public sealed record DelayHistoryItemViewModel(int Id, string Reason, int? DelayDays, DateTime CreatedAt);
