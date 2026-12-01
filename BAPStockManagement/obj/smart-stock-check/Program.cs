using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using BAPStockManagement.Controllers;
using BAPStockManagement.Models;
using BAPStockManagement.Services;
using BAPStockManagement.ViewModels.Home;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

if (args is ["--read-azure"])
{
    Console.Write("Azure SQL password: ");
    var password = new System.Text.StringBuilder();
    while (Console.ReadKey(intercept: true) is { } key && key.Key != ConsoleKey.Enter)
    {
        if (!char.IsControl(key.KeyChar)) password.Append(key.KeyChar);
    }
    Console.WriteLine();
    var settings = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
    {
        DataSource = "tcp:bapsm-sql-jp.database.windows.net,1433",
        InitialCatalog = "BAPStockDB",
        UserID = "bapsmadmin",
        Password = password.ToString(),
        Encrypt = true,
        TrustServerCertificate = false,
        ApplicationIntent = Microsoft.Data.SqlClient.ApplicationIntent.ReadOnly,
        ConnectTimeout = 15
    };
    password.Clear();
    var host = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ContentRootPath = Directory.GetCurrentDirectory(),
        EnvironmentName = "Testing"
    });
    host.Logging.SetMinimumLevel(LogLevel.Warning);
    host.Services.AddDbContext<BAPStockContext>(options => options.UseSqlServer(settings.ConnectionString, sql => sql.CommandTimeout(20)));
    host.Services.AddScoped<SaleBillService>();
    host.Services.AddScoped<SmartStockDashboardService>();
    host.Services.AddSingleton<SmartStockForecastRunner>();
    host.Services.AddMemoryCache();
    await using var diagnostic = host.Build();
    using var scope = diagnostic.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<BAPStockContext>();
    var products = await db.Products.AsNoTracking().Include(p => p.ProductVariants).ThenInclude(v => v.StockBalance)
        .Where(p => p.IsActive && p.Category.IsActive).ToListAsync();
    var service = scope.ServiceProvider.GetRequiredService<SmartStockDashboardService>();
    foreach (var selection in new[] { new DateOnly(2026, 9, 23), new DateOnly(2026, 10, 15), new DateOnly(2026, 11, 6), new DateOnly(2026, 11, 26) })
    {
        var model = await service.GetDashboardDataAsync(products, new DateOnly(2026, 11, 26), default, selection);
        Console.WriteLine($"selected={selection:yyyy-MM-dd}; week={model.ForecastWeek:yyyy-MM-dd}; forecasts={model.Segments.Count(x => x.Forecast.HasValue)}; total={model.ForecastSales:F1}; analyzed={model.Analyses.Count}; status={model.ForecastStatus ?? "ok"}");
        if ((selection.Day != 26 && model.Segments.Count(x => x.Forecast.HasValue) != 9) ||
            (selection.Day == 26 && model.ForecastSales.HasValue))
        {
            throw new InvalidOperationException("Unexpected Azure-backed forecasting result.");
        }
    }
    if (db.ChangeTracker.HasChanges()) throw new InvalidOperationException("Unexpected state change");
    return;
}

foreach (var (stock, demand, safety, deficit, demandGap, reserve, total) in new[]
{
    (-6, 1, 5, 6, 1, 5, 12), (8, 10, 5, 0, 2, 5, 7), (12, 10, 5, 0, 0, 3, 3),
    (15, 10, 5, 0, 0, 0, 0), (-6, 0, 0, 6, 0, 0, 6)
})
{
    var (risk, purchase) = SmartStockDemoCalculator.Analyze(new(1, "QA", "bicycle_16", stock, demand, safety));
    if (purchase.OpeningStockShortfall != deficit || purchase.UncoveredForecastDemand != demandGap ||
        purchase.SafetyStockTopUp != reserve || purchase.SuggestedQuantity != total ||
        risk.RiskReason != purchase.RecommendationReason)
    {
        throw new InvalidOperationException($"Incorrect order breakdown for stock={stock}, demand={demand}, safety={safety}");
    }
}
Console.WriteLine("Order breakdown passed for negative stock, unmet demand, reserve-only and no-order cases.");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ContentRootPath = Directory.GetCurrentDirectory(),
    EnvironmentName = "Testing"
});
builder.WebHost.UseTestServer();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(HomeController).Assembly);
builder.Services.AddDbContext<BAPStockContext>(options => options.UseInMemoryDatabase("smart-stock-fixture"));
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo("obj/smart-stock-check/keys"));
builder.Services.AddIdentity<IdentityUser, IdentityRole>().AddEntityFrameworkStores<BAPStockContext>();
builder.Services.AddScoped<SaleBillService>();
builder.Services.AddScoped<SmartStockDashboardService>();
builder.Services.AddSingleton<SmartStockForecastRunner>();
builder.Services.AddMemoryCache();
await using var app = builder.Build();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapControllers();
await app.StartAsync();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BAPStockContext>();
    var type = new TransactionType { TransactionTypeId = 1, TypeName = "Sale", Direction = -1, IsActive = true };
    var categories = new[] { "กลุ่มจักรยาน", "กลุ่มรถหัดเดิน", "สระน้ำ", "ยางนอก" }.Select((name, i) =>
        new Category { CategoryId = i + 1, CategoryName = name, IsActive = true, VariantLabel = "สี" }).ToArray();
    db.Add(type);
    var receive = new TransactionType { TransactionTypeId = 2, TypeName = "Receive", Direction = 1, IsActive = true };
    db.Add(receive);
    for (var index = 1; index <= 10; index++)
    {
        var size = new[] { 12, 16, 18, 20, 24, 26, 20, 0, 0, 0 }[index - 1];
        var category = categories[index <= 7 ? 0 : index - 7];
        var product = new Product
        {
            ProductId = index, Sku = $"QA-{index:00}", ProductName = size > 0 ? $"จักรยาน {size}\u0022 รุ่น QA-{index:00}" : $"{category.CategoryName} รุ่น QA-{index:00}",
            Unit = index == 10 ? "เส้น" : "ชิ้น", IsActive = true, Category = category
        };
        var variant = new ProductVariant { VariantId = index, VariantName = "แดง", IsActive = true, Product = product };
        variant.StockBalance = new StockBalance { Variant = variant, QtyPieces = index % 2 == 0 ? 300 : 2, QtyCases = 1 };
        db.Add(variant);
        long CreateSale(DateOnly day, int quantity)
        {
            var document = new StockDocument { TransactionType = type, TxnDate = day };
            var transaction = new StockTransaction
            {
                Document = document, Variant = variant, TransactionType = type, TxnDate = day,
                QtyPieces = index == 10 ? 0 : quantity, QtyCases = index == 10 ? quantity : 0
            };
            db.Add(transaction);
            return transaction.TransactionId;
        }
        var firstWeek = new DateOnly(2026, 9, 21);
        var lastWeek = new DateOnly(2026, 11, 16);
        for (var week = firstWeek; week <= lastWeek; week = week.AddDays(7))
        {
            CreateSale(week, 11 + index * 2);
        }
        if (index == 1)
        {
            var opening = new StockDocument { TransactionType = receive, TxnDate = new DateOnly(2026, 9, 20) };
            db.Add(new StockTransaction
            {
                Document = opening, Variant = variant, TransactionType = receive,
                TxnDate = opening.TxnDate, QtyPieces = 211
            });
            CreateSale(lastWeek, 100);
            CreateSale(lastWeek, 101);
            CreateSale(new DateOnly(2026, 11, 24), 97);
        }
    }
    await db.SaveChangesAsync();
    var active = await db.Products.Include(x => x.ProductVariants).ThenInclude(x => x.StockBalance).ToListAsync();
    var service = scope.ServiceProvider.GetRequiredService<SmartStockDashboardService>();
    var dashboard = await service.GetDashboardDataAsync(active, new DateOnly(2026, 11, 26), default);
    var bike = dashboard.Segments.Single(x => x.Segment == "bicycle_12");
    var assignments = dashboard.Analyses.Where(x => x.SegmentLabel == "จักรยาน 20 นิ้ว").ToArray();
    if (bike.LastWeekActual != 113 || dashboard.WeeklySales.Any(x => x.WeekStart == new DateOnly(2026, 11, 23) && x.Actual.HasValue) ||
        dashboard.Segments.Count(x => x.Forecast.HasValue) != 9 || dashboard.Analyses.Count != 10 ||
        assignments.Length != 2 || assignments.Sum(x => x.Risk.ForecastDemand) != Math.Round(dashboard.Segments.Single(x => x.Segment == "bicycle_20").Forecast!.Value) ||
        Math.Abs(assignments.Sum(x => x.SalesShare) - 1) > 0.000001m ||
        dashboard.Analyses.Single(x => x.Sku == "QA-10").Risk.CurrentStock != 1 ||
        !dashboard.Analyses.Any(x => x.Purchase.SuggestedQuantity > 0) ||
        dashboard.Analyses.Any(x => x.Risk.RiskReason != x.Purchase.RecommendationReason))
    {
        throw new InvalidOperationException($"Unexpected database-backed result: actual={bike.LastWeekActual}; analyzed={dashboard.Analyses.Count}; {dashboard.ForecastStatus}");
    }
    var stale = await service.GetDashboardDataAsync(active, new DateOnly(2026, 12, 10), default);
    if (stale.ForecastSales.HasValue || stale.ActualSales == null || stale.Analyses.Any() || stale.ForecastStatus == null)
    {
        throw new InvalidOperationException("Stale ledger returned a live forecast or hid the available actuals.");
    }
    var today = new DateOnly(2026, 11, 26);
    var historical = await service.GetDashboardDataAsync(active, today, default, new DateOnly(2026, 11, 6));
    var sameWeek = await service.GetDashboardDataAsync(active, today, default, new DateOnly(2026, 11, 8));
    var future = await service.GetDashboardDataAsync(active, today, default, new DateOnly(2026, 12, 2));
    var beforeModel = await service.GetDashboardDataAsync(active, today, default, new DateOnly(2026, 9, 20));
    if (historical.ForecastWeek != new DateOnly(2026, 11, 2) || historical.Period.WeekEnd != new DateOnly(2026, 11, 8) ||
        historical.StockAsOf != new DateOnly(2026, 11, 1) ||
        historical.Analyses.Single(x => x.Sku == "QA-01").Risk.CurrentStock != 133 ||
        historical.Segments.Single(x => x.Segment == "bicycle_12").LastWeekActual != 13 ||
        historical.WeeklySales.Any(x => x.Actual.HasValue && x.WeekStart >= historical.ForecastWeek) ||
        historical.ForecastSales != sameWeek.ForecastSales || historical.ForecastSales == null ||
        future.ForecastSales != null || beforeModel.ForecastSales != null ||
        stale.SuggestedForecastDate != new DateOnly(2026, 11, 30))
    {
        throw new InvalidOperationException("Selected-week cutoff, ledger stock, week equivalence, stale suggestion or model bounds failed.");
    }
    var before = await db.StockTransactions.CountAsync();
    Console.WriteLine("Date tests passed: Monday–Sunday, identical forecasts within a week, historical stock and no future data.");
    Console.WriteLine($"DB fixture passed: 9 forecasts, {dashboard.Analyses.Count} SKUs, {before} unchanged sale rows.");
}

using var client = app.GetTestClient();
var response = await client.GetAsync("/smart-stock-fixture");
var html = await response.Content.ReadAsStringAsync();
if (!response.IsSuccessStatusCode || !html.Contains("data-smart-stock-list") || html.Contains("Demo Data"))
{
    throw new InvalidOperationException("The Razor partial failed to render: " + response.StatusCode + " " + html.Length);
}
await File.WriteAllTextAsync("obj/smart-stock-check/fixture.html", html);
var historicalResponse = await client.GetAsync("/smart-stock-fixture?forecastDate=2026-11-06");
var historicalHtml = await historicalResponse.Content.ReadAsStringAsync();
if (!historicalResponse.IsSuccessStatusCode || !historicalHtml.Contains("value=\"2026-11-06\"") ||
    !historicalHtml.Contains("02/11") || !historicalHtml.Contains("01/11/2026"))
{
    throw new InvalidOperationException("Historical date selection failed to render.");
}
await File.WriteAllTextAsync("obj/smart-stock-check/historical.html", historicalHtml);
Console.WriteLine("Rendered both current and selected historical dashboard views.");

public sealed class SmartStockFixtureController(BAPStockContext db, SmartStockDashboardService service) : Controller
{
    [HttpGet("/smart-stock-fixture")]
    public async Task<IActionResult> Index([FromQuery] DateOnly? forecastDate)
    {
        var products = await db.Products.Include(x => x.ProductVariants).ThenInclude(x => x.StockBalance).ToListAsync();
        var model = await service.GetDashboardDataAsync(products, new DateOnly(2026, 11, 26), HttpContext.RequestAborted, forecastDate);
        return PartialView("~/Views/Home/_SmartStockAiDashboard.cshtml", model);
    }
}





