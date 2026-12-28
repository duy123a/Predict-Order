using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Predict_Order_Web.Entities;

[Table("order_training_snapshots")]
public class OrderTrainingSnapshot
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("trained_at")]
    public DateTime TrainedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(64)]
    [Column("algorithm")]
    public string Algorithm { get; set; } = "ML.NET FastTree";

    [Column("total_samples")]
    public int TotalSamples { get; set; }

    [Column("delayed_samples")]
    public int DelayedSamples { get; set; }

    [Column("overall_delay_rate")]
    public double OverallDelayRate { get; set; }

    [Column("accuracy")]
    public double Accuracy { get; set; }

    [Column("auc")]
    public double Auc { get; set; }

    [Column("f1_score")]
    public double F1Score { get; set; }

    [Column("model_zip", TypeName = "bytea")]
    public byte[] ModelZip { get; set; } = [];

    [Column("feature_stats_json", TypeName = "jsonb")]
    public string FeatureStatsJson { get; set; } = "{}";
}
