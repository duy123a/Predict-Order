using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Predict_Order_Web.Data;
using Predict_Order_Web.Entities;
using Predict_Order_Web.Models;

namespace Predict_Order_Web.Controllers;

public class OrdersController(AppDbContext db) : Controller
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
        var order = await db.Orders.FindAsync(id);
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

    private async Task<OrderIndexViewModel> BuildViewModelAsync(OrderViewModel newOrder, OrderStatus? filterStatus)
    {
        var totalCount = await db.Orders.CountAsync();
        var inProgressCount = await db.Orders.CountAsync(o => o.Status == OrderStatus.InProgress);
        var completedCount = await db.Orders.CountAsync(o => o.Status == OrderStatus.Completed);
        var delayedCount = await db.Orders.CountAsync(o =>
            o.ActualCompletionDate != null && o.ActualCompletionDate > o.ExpectedCompletionDate);

        var query = db.Orders.AsNoTracking();
        if (filterStatus.HasValue)
        {
            query = query.Where(o => o.Status == filterStatus.Value);
        }

        var entities = await query
            .OrderByDescending(o => o.Id)
            .ToListAsync();

        return new OrderIndexViewModel
        {
            NewOrder = newOrder,
            Orders = entities.Select(OrderViewModel.FromEntity).ToList(),
            FilterStatus = filterStatus,
            TotalCount = totalCount,
            InProgressCount = inProgressCount,
            CompletedCount = completedCount,
            DelayedCount = delayedCount
        };
    }
}
