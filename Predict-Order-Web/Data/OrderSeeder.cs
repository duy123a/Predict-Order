using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Predict_Order_Web.Entities;

namespace Predict_Order_Web.Data;

public sealed record SeedOptions(DateOnly From, DateOnly To, int Count, int RandomSeed, bool Append);

public sealed record SeedResult(int Total, int Completed, int Delayed, int InProgress, DateOnly From, DateOnly To);

public static class OrderSeeder
{
    private const string Usage =
        "Usage: seed [--from YYYY-MM-DD] [--to YYYY-MM-DD] [--count N] [--seed N] [--append]";

    public static SeedOptions ParseArgs(string[] args)
    {
        var to = DateOnly.FromDateTime(DateTime.Today);
        var from = to.AddDays(-180);
        var count = 100;
        var randomSeed = 42;
        var append = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--from":
                    from = ParseDate(NextValue(args, ref i, arg), arg);
                    break;
                case "--to":
                    to = ParseDate(NextValue(args, ref i, arg), arg);
                    break;
                case "--count":
                    count = ParseInt(NextValue(args, ref i, arg), arg);
                    break;
                case "--seed":
                    randomSeed = ParseInt(NextValue(args, ref i, arg), arg);
                    break;
                case "--append":
                    append = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{arg}'. {Usage}");
            }
        }

        if (from > to)
        {
            throw new ArgumentException($"'--from' ({from:yyyy-MM-dd}) must be <= '--to' ({to:yyyy-MM-dd}). {Usage}");
        }

        if (count <= 0)
        {
            throw new ArgumentException($"'--count' must be > 0. {Usage}");
        }

        return new SeedOptions(from, to, count, randomSeed, append);
    }

    public static async Task<SeedResult> SeedAsync(AppDbContext db, SeedOptions opt, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);

        if (!opt.Append)
        {
            await db.Database.ExecuteSqlRawAsync(
                "TRUNCATE TABLE order_delay_histories, order_training_snapshots, orders RESTART IDENTITY CASCADE;",
                ct);
        }

        var rng = new Random(opt.RandomSeed);
        var totalSpan = opt.To.DayNumber - opt.From.DayNumber;
        var orderStartDates = new List<DateOnly>(opt.Count);

        for (var i = 0; i < opt.Count; i++)
        {
            var baseOffset = (int)Math.Round(totalSpan * (double)i / Math.Max(1, opt.Count - 1));
            var jitter = rng.Next(-2, 3);
            var offset = Math.Clamp(baseOffset + jitter, 0, totalSpan);
            orderStartDates.Add(opt.From.AddDays(offset));
        }

        orderStartDates.Sort();

        var orders = new List<Order>(opt.Count);
        var completed = 0;
        var delayed = 0;
        var inProgress = 0;

        foreach (var orderStart in orderStartDates)
        {
            var startToStage1 = rng.NextDouble() < 0.25 ? rng.Next(5, 11) : rng.Next(1, 5);
            var stage1 = orderStart.AddDays(startToStage1);
            var stage1To2 = rng.NextDouble() < 0.25 ? rng.Next(7, 14) : rng.Next(2, 7);
            var stage2 = stage1.AddDays(stage1To2);
            var stage2ToExpected = rng.Next(4, 11);
            var expected = stage2.AddDays(stage2ToExpected);

            var delayProb = 0.12;
            if (startToStage1 >= 5) delayProb += 0.25;
            if (stage1To2 >= 7) delayProb += 0.30;
            if (stage2ToExpected <= 5) delayProb += 0.20;
            if (orderStart.Month is 11 or 12 or 1) delayProb += 0.15;

            int delta;
            if (rng.NextDouble() < delayProb)
            {
                delta = (startToStage1 >= 7 || stage1To2 >= 9) ? rng.Next(3, 11) : rng.Next(1, 8);
            }
            else
            {
                delta = rng.Next(-2, 1);
            }

            var actualCandidate = expected.AddDays(delta);
            if (actualCandidate < stage2) actualCandidate = stage2;

            OrderStatus status;
            DateOnly? actual;

            if (actualCandidate > opt.To)
            {
                status = OrderStatus.InProgress;
                actual = null;
                inProgress++;
            }
            else
            {
                status = OrderStatus.Completed;
                actual = actualCandidate;
                completed++;
                if (actualCandidate > expected) delayed++;
            }

            var order = new Order
            {
                OrderStartDate = orderStart,
                Stage1HandoverDate = stage1,
                Stage2HandoverDate = stage2,
                ExpectedCompletionDate = expected,
                ActualCompletionDate = actual,
                Status = status
            };

            if (status == OrderStatus.Completed && actual.HasValue && actual.Value > expected)
            {
                var delayDays = actual.Value.DayNumber - expected.DayNumber;
                var candidates = new List<string>();
                if (startToStage1 >= 5)
                {
                    candidates.Add("Raw material supplier delay");
                    if (startToStage1 >= 8) candidates.Add("Incoming material quality rework");
                }
                if (stage1To2 >= 7)
                {
                    candidates.Add("CNC processing bottleneck");
                    if (stage1To2 >= 10) candidates.Add("Production line capacity shortage");
                }
                if (stage2ToExpected <= 5)
                {
                    candidates.Add("Compressed delivery schedule");
                }
                if (orderStart.Month is 11 or 12 or 1)
                {
                    candidates.Add(rng.NextDouble() < 0.5
                        ? "Peak season freight congestion"
                        : "Holiday staffing shortage");
                }
                if (candidates.Count == 0)
                {
                    candidates.Add(rng.NextDouble() < 0.5
                        ? "Unscheduled equipment maintenance"
                        : "Subcontractor handoff delay");
                }

                var takeCount = Math.Min(candidates.Count, rng.NextDouble() < 0.35 ? 2 : 1);
                foreach (var reason in candidates.Take(takeCount))
                {
                    order.DelayHistories.Add(new OrderDelayHistory
                    {
                        Reason = reason,
                        DelayDays = delayDays,
                        CreatedAt = actual.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                    });
                }
            }
            else if (status == OrderStatus.InProgress && (startToStage1 >= 5 || stage1To2 >= 7) && rng.NextDouble() < 0.5)
            {
                order.DelayHistories.Add(new OrderDelayHistory
                {
                    Reason = "Supplier flagged raw material shortage risk",
                    DelayDays = null,
                    CreatedAt = stage1.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                });
            }

            orders.Add(order);
        }

        db.Orders.AddRange(orders);
        await db.SaveChangesAsync(ct);

        return new SeedResult(orders.Count, completed, delayed, inProgress, opt.From, opt.To);
    }

    private static string NextValue(string[] args, ref int index, string flag)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value for '{flag}'. {Usage}");
        }

        return args[++index];
    }

    private static DateOnly ParseDate(string value, string flag)
    {
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new ArgumentException($"Invalid date '{value}' for '{flag}' (expected YYYY-MM-DD). {Usage}");
        }

        return date;
    }

    private static int ParseInt(string value, string flag)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
        {
            throw new ArgumentException($"Invalid integer '{value}' for '{flag}'. {Usage}");
        }

        return num;
    }
}
