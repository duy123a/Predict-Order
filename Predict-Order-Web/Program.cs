using Microsoft.EntityFrameworkCore;
using Predict_Order_Web.Data;
using Predict_Order_Web.Services;
using Predict_Order_Web.Services.Ai;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
builder.Services.AddHttpClient<IAiCompletionClient, OpenAiCompatibleAiClient>();
builder.Services.AddScoped<OrderTrainingService>();
builder.Services.AddScoped<OrderDelayPredictionService>();

var app = builder.Build();

if (args.Length > 0 && args[0].Equals("seed", StringComparison.OrdinalIgnoreCase))
{
    var options = OrderSeeder.ParseArgs(args[1..]);
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var result = await OrderSeeder.SeedAsync(db, options);
    Console.WriteLine(
        $"Seeded {result.Total} orders ({result.From:yyyy-MM-dd} -> {result.To:yyyy-MM-dd}): " +
        $"Completed={result.Completed} (Delayed={result.Delayed}), InProgress={result.InProgress}");
    return;
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Orders}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
