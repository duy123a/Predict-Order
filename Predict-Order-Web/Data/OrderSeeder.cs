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
            await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE orders RESTART IDENTITY;", ct);
        }

        var rng = new Random(opt.RandomSeed);
        var totalSpan = opt.To.DayNumber - opt.From.DayNumber;
        var stage1Dates = new List<DateOnly>(opt.Count);

        for (var i = 0; i < opt.Count; i++)
        {
            var baseOffset = (int)Math.Round(totalSpan * (double)i / Math.Max(1, opt.Count - 1));
            var jitter = rng.Next(-2, 3);
            var offset = Math.Clamp(baseOffset + jitter, 0, totalSpan);
            stage1Dates.Add(opt.From.AddDays(offset));
        }

        stage1Dates.Sort();

        var orders = new List<Order>(opt.Count);
        var completed = 0;
        var delayed = 0;
        var inProgress = 0;

        foreach (var stage1 in stage1Dates)
        {
            var stage1To2 = rng.NextDouble() < 0.25 ? rng.Next(7, 14) : rng.Next(2, 7);
            var stage2 = stage1.AddDays(stage1To2);
            var stage2ToExpected = rng.Next(4, 11);
            var expected = stage2.AddDays(stage2ToExpected);

            var delayProb = 0.15;
            if (stage1To2 >= 7) delayProb += 0.35;
            if (stage2ToExpected <= 5) delayProb += 0.20;
            if (stage1.Month is 11 or 12 or 1) delayProb += 0.15;

            int delta;
            if (rng.NextDouble() < delayProb)
            {
                delta = stage1To2 >= 9 ? rng.Next(3, 11) : rng.Next(1, 8);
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

            orders.Add(new Order
            {
                Stage1HandoverDate = stage1,
                Stage2HandoverDate = stage2,
                ExpectedCompletionDate = expected,
                ActualCompletionDate = actual,
                Status = status
            });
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
