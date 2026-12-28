using Microsoft.EntityFrameworkCore;
using Predict_Order_Web.Entities;

namespace Predict_Order_Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderDelayHistory> OrderDelayHistories => Set<OrderDelayHistory>();
    public DbSet<OrderTrainingSnapshot> OrderTrainingSnapshots => Set<OrderTrainingSnapshot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
    }
}
