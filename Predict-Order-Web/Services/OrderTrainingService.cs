using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.ML;
using Microsoft.ML.Data;
using Predict_Order_Web.Data;
using Predict_Order_Web.Entities;
using Predict_Order_Web.Models;

namespace Predict_Order_Web.Services;

public sealed class OrderTrainingService(AppDbContext db)
{
    private const string AlgorithmName = "ML.NET FastTree";

    private static readonly string[] FeatureColumns =
    [
        nameof(OrderMlInput.StartToStage1Days),
        nameof(OrderMlInput.Stage1ToStage2Days),
        nameof(OrderMlInput.Stage2ToExpectedDays),
        nameof(OrderMlInput.TotalPlannedDays),
        nameof(OrderMlInput.OrderStartMonth),
        nameof(OrderMlInput.OrderStartDayOfWeek),
        nameof(OrderMlInput.DeliveryBufferRatio)
    ];

    public sealed class OrderMlInput
    {
        public float StartToStage1Days { get; set; }
        public float Stage1ToStage2Days { get; set; }
        public float Stage2ToExpectedDays { get; set; }
        public float TotalPlannedDays { get; set; }
        public float OrderStartMonth { get; set; }
        public float OrderStartDayOfWeek { get; set; }
        public float DeliveryBufferRatio { get; set; }
        public bool Label { get; set; }
    }

    public sealed class OrderMlPrediction
    {
        [ColumnName("PredictedLabel")]
        public bool PredictedLabel { get; set; }
        public float Probability { get; set; }
        public float Score { get; set; }
    }

    public sealed record ReasonStat(string Reason, int Count, double AvgDelayDays);

    public sealed record FeatureStatsBundle(
        double[] Means,
        double[] StdDevs,
        List<ReasonStat> TopDelayReasons);

    public async Task<OrderTrainingSnapshot> TrainAsync(CancellationToken ct = default)
    {
        var completedOrders = await db.Orders
            .AsNoTracking()
            .Include(o => o.DelayHistories)
            .Where(o => o.Status == OrderStatus.Completed && o.ActualCompletionDate != null)
            .ToListAsync(ct);

        if (completedOrders.Count < 10)
        {
            throw new InvalidOperationException(
                $"Need at least 10 completed orders to train (currently {completedOrders.Count}).");
        }

        var inputs = completedOrders
            .Select(o => ToMlInput(o, o.ActualCompletionDate!.Value > o.ExpectedCompletionDate))
            .ToList();

        var delayedCount = inputs.Count(x => x.Label);
        var onTimeCount = inputs.Count - delayedCount;
        if (delayedCount == 0 || onTimeCount == 0)
        {
            throw new InvalidOperationException(
                "Training requires both delayed and on-time completed orders.");
        }

        var ml = new MLContext(seed: 42);
        var data = ml.Data.LoadFromEnumerable(inputs);

        var pipeline = ml.Transforms.Concatenate("Features", FeatureColumns)
            .Append(ml.BinaryClassification.Trainers.FastTree(
                labelColumnName: nameof(OrderMlInput.Label),
                featureColumnName: "Features",
                numberOfLeaves: 10,
                minimumExampleCountPerLeaf: 5,
                numberOfTrees: 50));

        var folds = Math.Min(5, Math.Min(delayedCount, onTimeCount));
        var cvResults = folds >= 2
            ? ml.BinaryClassification.CrossValidate(data, pipeline, numberOfFolds: folds, labelColumnName: nameof(OrderMlInput.Label))
            : [];

        var accuracy = cvResults.Count > 0
            ? Math.Round(cvResults.Average(r => r.Metrics.Accuracy) * 100.0, 1)
            : 0.0;
        var validAucs = cvResults
            .Select(r => r.Metrics.AreaUnderRocCurve)
            .Where(a => !double.IsNaN(a))
            .ToList();
        var auc = validAucs.Count > 0 ? Math.Round(validAucs.Average(), 3) : 0.0;
        var validF1s = cvResults
            .Select(r => r.Metrics.F1Score)
            .Where(f => !double.IsNaN(f))
            .ToList();
        var f1 = validF1s.Count > 0 ? Math.Round(validF1s.Average(), 3) : 0.0;

        var model = pipeline.Fit(data);
        using var ms = new MemoryStream();
        ml.Model.Save(model, data.Schema, ms);
        var modelZip = ms.ToArray();

        var vectors = inputs.Select(ToFeatureVector).ToList();
        var means = new double[FeatureColumns.Length];
        var stdDevs = new double[FeatureColumns.Length];
        for (var i = 0; i < FeatureColumns.Length; i++)
        {
            var mean = vectors.Average(v => v[i]);
            var variance = vectors.Average(v => Math.Pow(v[i] - mean, 2));
            means[i] = Math.Round(mean, 4);
            stdDevs[i] = Math.Round(Math.Sqrt(variance), 4);
        }

        var topReasons = completedOrders
            .SelectMany(o => o.DelayHistories.Select(h => new
            {
                Reason = h.Reason.Trim(),
                DelayDays = h.DelayDays ?? (o.ActualCompletionDate!.Value.DayNumber - o.ExpectedCompletionDate.DayNumber)
            }))
            .Where(x => x.Reason.Length > 0)
            .GroupBy(x => x.Reason, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ReasonStat(
                g.First().Reason,
                g.Count(),
                Math.Round(g.Average(x => x.DelayDays), 2)))
            .OrderByDescending(x => x.Count)
            .Take(8)
            .ToList();

        var featureStatsJson = JsonSerializer.Serialize(new FeatureStatsBundle(means, stdDevs, topReasons));

        var oldSnapshots = await db.OrderTrainingSnapshots.ToListAsync(ct);
        if (oldSnapshots.Count > 0)
        {
            db.OrderTrainingSnapshots.RemoveRange(oldSnapshots);
        }

        var snapshot = new OrderTrainingSnapshot
        {
            TrainedAt = DateTime.UtcNow,
            Algorithm = AlgorithmName,
            TotalSamples = inputs.Count,
            DelayedSamples = delayedCount,
            OverallDelayRate = Math.Round(100.0 * delayedCount / inputs.Count, 1),
            Accuracy = accuracy,
            Auc = auc,
            F1Score = f1,
            ModelZip = modelZip,
            FeatureStatsJson = featureStatsJson
        };

        db.OrderTrainingSnapshots.Add(snapshot);
        await db.SaveChangesAsync(ct);

        return snapshot;
    }

    public Task<OrderTrainingSnapshot?> GetLatestSnapshotAsync(CancellationToken ct = default) =>
        db.OrderTrainingSnapshots
            .AsNoTracking()
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<(OrderTrainingSnapshot Snapshot, MlPredictionSummary MlPrediction, List<SimilarOrderMatch> Matches, List<ReasonStat> TopReasons)?>
        PredictAndRetrieveAsync(Order target, int topK = 5, CancellationToken ct = default)
    {
        var snapshot = await GetLatestSnapshotAsync(ct);
        if (snapshot is null || snapshot.ModelZip.Length == 0)
        {
            return null;
        }

        var stats = JsonSerializer.Deserialize<FeatureStatsBundle>(snapshot.FeatureStatsJson)
            ?? new FeatureStatsBundle(new double[FeatureColumns.Length], new double[FeatureColumns.Length], []);

        var ml = new MLContext(seed: 42);
        ITransformer model;
        using (var ms = new MemoryStream(snapshot.ModelZip))
        {
            model = ml.Model.Load(ms, out _);
        }

        var engine = ml.Model.CreatePredictionEngine<OrderMlInput, OrderMlPrediction>(model);
        var targetInput = ToMlInput(target);
        var basePred = engine.Predict(targetInput);
        var baseProbPct = basePred.Probability * 100.0;
        var probInt = Math.Clamp((int)Math.Round(baseProbPct), 0, 100);
        var risk = probInt >= 70 ? "HIGH" : probInt >= 35 ? "MEDIUM" : "LOW";

        var targetVec = ToFeatureVector(targetInput);
        var impacts = new List<FeatureImpact>(FeatureColumns.Length);
        for (var i = 0; i < FeatureColumns.Length; i++)
        {
            var perturbedVec = (double[])targetVec.Clone();
            perturbedVec[i] = stats.Means[i];
            var perturbedPred = engine.Predict(FromFeatureVector(perturbedVec));
            var deltaPct = Math.Round(baseProbPct - (perturbedPred.Probability * 100.0), 1);
            impacts.Add(new FeatureImpact(
                FeatureColumns[i],
                Math.Round(targetVec[i], 2),
                Math.Round(stats.Means[i], 2),
                deltaPct));
        }

        var orderedImpacts = impacts
            .OrderByDescending(x => Math.Abs(x.ProbabilityDeltaPct))
            .ToList();

        var mlSummary = new MlPredictionSummary(
            snapshot.Algorithm,
            probInt,
            risk,
            snapshot.Accuracy,
            snapshot.Auc,
            snapshot.F1Score,
            orderedImpacts);

        var completedOrders = await db.Orders
            .AsNoTracking()
            .Include(o => o.DelayHistories)
            .Where(o => o.Status == OrderStatus.Completed && o.ActualCompletionDate != null && o.Id != target.Id)
            .ToListAsync(ct);

        var sqrtDim = Math.Sqrt(FeatureColumns.Length);
        var matches = new List<SimilarOrderMatch>(completedOrders.Count);
        foreach (var o in completedOrders)
        {
            var vec = ToFeatureVector(ToMlInput(o));
            var sumSq = 0.0;
            for (var i = 0; i < FeatureColumns.Length; i++)
            {
                var std = stats.StdDevs[i] > 1e-6 ? stats.StdDevs[i] : 1.0;
                var zDiff = (vec[i] - targetVec[i]) / std;
                sumSq += zDiff * zDiff;
            }

            var dist = Math.Sqrt(sumSq);
            var similarityPct = Math.Round(100.0 / (1.0 + dist / sqrtDim), 1);
            var delayDays = o.ActualCompletionDate!.Value.DayNumber - o.ExpectedCompletionDate.DayNumber;
            var reasons = string.Join("; ", o.DelayHistories
                .Select(h => h.Reason.Trim())
                .Where(r => r.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase));

            matches.Add(new SimilarOrderMatch(
                o.Id,
                similarityPct,
                o.Stage1HandoverDate.DayNumber - o.OrderStartDate.DayNumber,
                o.Stage2HandoverDate.DayNumber - o.Stage1HandoverDate.DayNumber,
                o.ExpectedCompletionDate.DayNumber - o.Stage2HandoverDate.DayNumber,
                o.OrderStartDate.Month,
                delayDays,
                delayDays > 0,
                reasons));
        }

        var topMatches = matches
            .OrderByDescending(m => m.SimilarityPercent)
            .ThenByDescending(m => m.OrderId)
            .Take(topK)
            .ToList();

        return (snapshot, mlSummary, topMatches, stats.TopDelayReasons);
    }

    private static OrderMlInput ToMlInput(Order o, bool label = false)
    {
        var startToS1 = o.Stage1HandoverDate.DayNumber - o.OrderStartDate.DayNumber;
        var s1To2 = o.Stage2HandoverDate.DayNumber - o.Stage1HandoverDate.DayNumber;
        var s2ToExp = o.ExpectedCompletionDate.DayNumber - o.Stage2HandoverDate.DayNumber;
        var total = o.ExpectedCompletionDate.DayNumber - o.OrderStartDate.DayNumber;
        var bufferRatio = total > 0 ? (float)s2ToExp / total : 0f;

        return new OrderMlInput
        {
            StartToStage1Days = startToS1,
            Stage1ToStage2Days = s1To2,
            Stage2ToExpectedDays = s2ToExp,
            TotalPlannedDays = total,
            OrderStartMonth = o.OrderStartDate.Month,
            OrderStartDayOfWeek = (int)o.OrderStartDate.DayOfWeek,
            DeliveryBufferRatio = bufferRatio,
            Label = label
        };
    }

    private static double[] ToFeatureVector(OrderMlInput x) =>
    [
        x.StartToStage1Days,
        x.Stage1ToStage2Days,
        x.Stage2ToExpectedDays,
        x.TotalPlannedDays,
        x.OrderStartMonth,
        x.OrderStartDayOfWeek,
        x.DeliveryBufferRatio
    ];

    private static OrderMlInput FromFeatureVector(double[] v) => new()
    {
        StartToStage1Days = (float)v[0],
        Stage1ToStage2Days = (float)v[1],
        Stage2ToExpectedDays = (float)v[2],
        TotalPlannedDays = (float)v[3],
        OrderStartMonth = (float)v[4],
        OrderStartDayOfWeek = (float)v[5],
        DeliveryBufferRatio = (float)v[6]
    };
}
