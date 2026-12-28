using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Predict_Order_Web.Data;
using Predict_Order_Web.Entities;
using Predict_Order_Web.Models;
using Predict_Order_Web.Services;
using Predict_Order_Web.Services.Ai;

namespace Predict_Order_Web.Controllers;

public class OrdersController(
    AppDbContext db,
    OrderTrainingService trainingService,
    OrderDelayPredictionService predictionService,
    IAiCompletionClient aiClient,
    IOptions<AiOptions> aiOptions) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(OrderStatus? status)
    {
        var vm = await BuildViewModelAsync(OrderIndexViewModel.CreateDefaultOrder(), status);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "NewOrder")] OrderViewModel newOrder)
    {
        if (!ModelState.IsValid)
        {
            var vm = await BuildViewModelAsync(newOrder, null);
            return View("Index", vm);
        }

        var entity = newOrder.ToEntity();
        db.Orders.Add(entity);
        await db.SaveChangesAsync();

        TempData["Success"] = $"Order #{entity.Id} created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Complete(int id, DateOnly actualCompletionDate)
    {
        var order = await db.Orders
            .Include(o => o.DelayHistories)
            .FirstOrDefaultAsync(o => o.Id == id);
        if (order is null)
        {
            TempData["Error"] = $"Order #{id} not found.";
            return RedirectToAction(nameof(Index));
        }

        if (actualCompletionDate < order.Stage2HandoverDate)
        {
            TempData["Error"] = $"Order #{id}: actual completion date must be >= Stage 2 handover date ({order.Stage2HandoverDate:yyyy-MM-dd}).";
            return RedirectToAction(nameof(Index));
        }

        order.Status = OrderStatus.Completed;
        order.ActualCompletionDate = actualCompletionDate;

        var delayDays = actualCompletionDate.DayNumber - order.ExpectedCompletionDate.DayNumber;
        foreach (var h in order.DelayHistories.Where(h => h.DelayDays is null))
        {
            h.DelayDays = delayDays;
        }

        await db.SaveChangesAsync();

        TempData["Success"] = $"Order #{id} marked as completed.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var order = await db.Orders.FindAsync(id);
        if (order is not null)
        {
            db.Orders.Remove(order);
            await db.SaveChangesAsync();
            TempData["Success"] = $"Order #{id} deleted.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddReason(int orderId, string reason)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > 500)
        {
            TempData["Error"] = "Reason is required and must be <= 500 characters.";
            return RedirectToAction(nameof(Index));
        }

        var order = await db.Orders.FindAsync(orderId);
        if (order is null)
        {
            TempData["Error"] = $"Order #{orderId} not found.";
            return RedirectToAction(nameof(Index));
        }

        int? delayDays = order.ActualCompletionDate.HasValue
            ? order.ActualCompletionDate.Value.DayNumber - order.ExpectedCompletionDate.DayNumber
            : null;

        db.OrderDelayHistories.Add(new OrderDelayHistory
        {
            OrderId = orderId,
            Reason = trimmed,
            DelayDays = delayDays,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        TempData["Success"] = $"Delay reason added for Order #{orderId}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteReason(int id)
    {
        var history = await db.OrderDelayHistories.FindAsync(id);
        if (history is not null)
        {
            db.OrderDelayHistories.Remove(history);
            await db.SaveChangesAsync();
            TempData["Success"] = $"Delay reason removed from Order #{history.OrderId}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Train()
    {
        try
        {
            var snapshot = await trainingService.TrainAsync();
            TempData["Success"] =
                $"Trained {snapshot.Algorithm} on {snapshot.TotalSamples} orders " +
                $"— Accuracy {snapshot.Accuracy}%, AUC {snapshot.Auc}, F1 {snapshot.F1Score}.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Analyze(int id, bool useAi = false, CancellationToken ct = default)
    {
        try
        {
            var result = await predictionService.AnalyzeOrderAsync(id, useAi, ct);
            return Json(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    private async Task<OrderIndexViewModel> BuildViewModelAsync(OrderViewModel newOrder, OrderStatus? filterStatus)
    {
        var totalCount = await db.Orders.CountAsync();
        var inProgressCount = await db.Orders.CountAsync(o => o.Status == OrderStatus.InProgress);
        var completedCount = await db.Orders.CountAsync(o => o.Status == OrderStatus.Completed);
        var delayedCount = await db.Orders.CountAsync(o =>
            o.ActualCompletionDate != null && o.ActualCompletionDate > o.ExpectedCompletionDate);

        var query = db.Orders
            .AsNoTracking()
            .Include(o => o.DelayHistories)
            .AsQueryable();

        if (filterStatus.HasValue)
        {
            query = query.Where(o => o.Status == filterStatus.Value);
        }

        var entities = await query
            .OrderByDescending(o => o.Id)
            .ToListAsync();

        var latestSnapshot = await trainingService.GetLatestSnapshotAsync();
        var latestTraining = latestSnapshot is null
            ? null
            : new TrainingStatusViewModel(
                latestSnapshot.Algorithm,
                latestSnapshot.TrainedAt,
                latestSnapshot.TotalSamples,
                latestSnapshot.DelayedSamples,
                latestSnapshot.OverallDelayRate,
                latestSnapshot.Accuracy,
                latestSnapshot.Auc,
                latestSnapshot.F1Score);

        var opt = aiOptions.Value;
        var isAiConfigured = !string.IsNullOrWhiteSpace(opt.ApiKey)
            || (Uri.TryCreate(opt.BaseUrl, UriKind.Absolute, out var u) && u.IsLoopback);

        return new OrderIndexViewModel
        {
            NewOrder = newOrder,
            Orders = entities.Select(OrderViewModel.FromEntity).ToList(),
            FilterStatus = filterStatus,
            TotalCount = totalCount,
            InProgressCount = inProgressCount,
            CompletedCount = completedCount,
            DelayedCount = delayedCount,
            LatestTraining = latestTraining,
            ActiveAiProvider = aiClient.ProviderName,
            IsAiConfigured = isAiConfigured
        };
    }
}
