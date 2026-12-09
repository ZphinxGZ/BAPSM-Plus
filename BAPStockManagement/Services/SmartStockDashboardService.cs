using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BAPStockManagement.Constants;
using BAPStockManagement.Models;
using BAPStockManagement.ViewModels.Home;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BAPStockManagement.Services;

public sealed partial class SmartStockDashboardService(
    BAPStockContext context,
    SaleBillService saleBillService,
    SmartStockForecastRunner runner,
    IWebHostEnvironment environment,
    IMemoryCache cache,
    IConfiguration configuration,
    ILogger<SmartStockDashboardService> logger)
{
    private const int BulkThreshold = 100;
    private const int DisplayWeeks = 12;
    private const int HistoryWeeks = 208;
    private static readonly IReadOnlyDictionary<string, string> SegmentLabels = new Dictionary<string, string>
    {
        ["bicycle_12"] = "จักรยาน 12 นิ้ว",
        ["bicycle_16"] = "จักรยาน 16 นิ้ว",
        ["bicycle_18"] = "จักรยาน 18 นิ้ว",
        ["bicycle_20"] = "จักรยาน 20 นิ้ว",
        ["bicycle_24"] = "จักรยาน 24 นิ้ว",
        ["bicycle_other"] = "จักรยานขนาดอื่น",
        ["ride_on"] = "รถเด็กนั่ง",
        ["pool"] = "สระน้ำ",
        ["tyre"] = "ยาง"
    };

    public async Task<SmartStockDashboardViewModel> GetDashboardDataAsync(
        IReadOnlyCollection<Product> activeProducts, DateOnly today, CancellationToken cancellationToken,
        DateOnly? selectedDate = null)
    {
        var currentWeek = StartOfWeek(today);
        var forecastWeek = StartOfWeek(selectedDate ?? today);
        var registry = ReadAsset<ForecastRegistry>("model_registry.json");
        DateOnly? earliestWeek = registry?.HorizonWeeks == 1 && registry.DataThrough is DateOnly trainedThrough
            ? StartOfWeek(trainedThrough).AddDays(7) : null;
        var period = new SmartStockForecastPeriod(forecastWeek, currentWeek, earliestWeek);
        if (forecastWeek > currentWeek)
        {
            return Empty(activeProducts.Count, period, "เลือกได้ถึงสัปดาห์ปัจจุบัน เมื่อสัปดาห์ก่อนหน้าปิดแล้วจึงจะพยากรณ์สัปดาห์ถัดไปได้");
        }
        if (earliestWeek is DateOnly firstForecast && forecastWeek < firstForecast)
        {
            return Empty(activeProducts.Count, period,
                $"เริ่มพยากรณ์ได้ตั้งแต่สัปดาห์ {SmartStockForecastPeriod.FormatWeek(firstForecast)} หลังช่วงข้อมูลที่ใช้เตรียมโมเดล");
        }
        if (earliestWeek == null)
        {
            return Empty(activeProducts.Count, period, "ยังยืนยันวันสิ้นสุดข้อมูลหรือระยะพยากรณ์หนึ่งสัปดาห์ของโมเดลไม่ได้");
        }
        var salesQueryTime = Stopwatch.StartNew();
        var saleType = await saleBillService.GetPrimarySaleOutTypeIdAsync();
        if (saleType == null)
        {
            return Empty(activeProducts.Count, period, "ยังไม่พบประเภทรายการขาย");
        }

        var historyLimit = DateOnly.FromDayNumber(Math.Max(0, forecastWeek.DayNumber - 7 * HistoryWeeks));
        var rows = await LoadSalesAsync(saleType.Value, historyLimit, forecastWeek, cancellationToken);
        salesQueryTime.Stop();
        if (rows.Count == 0)
        {
            return Empty(activeProducts.Count, period, "ยังไม่มียอดขายจากฐานข้อมูลก่อนสัปดาห์ที่เลือก");
        }

        var firstSale = rows.Min(row => row.Date);
        var lastSale = rows.Max(row => row.Date);
        var firstCompleteWeek = firstSale.DayOfWeek == DayOfWeek.Monday
            ? firstSale
            : StartOfWeek(firstSale).AddDays(7);
        var lastCompleteWeek = forecastWeek.AddDays(-7);
        if (firstCompleteWeek > lastCompleteWeek)
        {
            return Empty(activeProducts.Count, period, "ยังมีข้อมูลขายไม่ครบหนึ่งสัปดาห์ก่อนสัปดาห์ที่เลือก");
        }

        var skuMap = ReadAsset<SkuMap>("sku_segments.json");
        var catalogQueryStart = Stopwatch.GetTimestamp();
        var catalog = await context.Products.AsNoTracking()
            .Select(product => new CatalogItem(product.ProductId, product.Sku, product.ProductName,
                product.Category.CategoryName, product.Unit))
            .ToListAsync(cancellationToken);
        logger.LogInformation(
            "Smart Stock SQL loaded sales in {SalesQueryMilliseconds} ms and product catalog in {CatalogQueryMilliseconds} ms",
            salesQueryTime.ElapsedMilliseconds, (long)Stopwatch.GetElapsedTime(catalogQueryStart).TotalMilliseconds);
        var products = catalog.ToDictionary(product => product.Id, product => new
        {
            Segment = MatchSegment(product, skuMap),
            UsesCases = ProductUnits.IsCaseUnit(product.Unit)
        });

        var weekly = new Dictionary<(DateOnly Week, string Segment), long>();
        var recentByProduct = new Dictionary<int, long>();
        var includedSaleLines = 0;
        var allocationStart = forecastWeek.AddDays(-7 * DisplayWeeks);
        foreach (var row in rows)
        {
            if (!products.TryGetValue(row.ProductId, out var product))
            {
                continue;
            }
            var quantity = product.UsesCases ? row.Cases : row.Pieces;
            if (product.Segment == null || quantity is <= 0 or > BulkThreshold || row.Date < firstCompleteWeek)
            {
                continue;
            }

            var key = (StartOfWeek(row.Date), product.Segment);
            weekly[key] = weekly.GetValueOrDefault(key) + quantity;
            includedSaleLines++;
            if (row.Date >= allocationStart)
            {
                recentByProduct[row.ProductId] = recentByProduct.GetValueOrDefault(row.ProductId) + quantity;
            }
        }

        var actualThrough = lastSale >= lastCompleteWeek
            ? lastCompleteWeek
            : StartOfWeek(lastSale);
        var actualFrom = allocationStart > firstCompleteWeek ? allocationStart : firstCompleteWeek;
        IReadOnlyDictionary<string, SmartStockForecast> predictions = new Dictionary<string, SmartStockForecast>();
        SmartStockForecastInput? modelInput = null;
        DateOnly? suggestedForecastDate = null;
        string? status = null;
        if (actualThrough < lastCompleteWeek)
        {
            status = $"ไม่พบรายการขายในสัปดาห์ {SmartStockForecastPeriod.FormatWeek(lastCompleteWeek)} ก่อนสัปดาห์ที่เลือก";
            var latestForecast = actualThrough.AddDays(7);
            if (actualThrough >= firstCompleteWeek && earliestWeek is DateOnly firstSupported && latestForecast >= firstSupported)
            {
                suggestedForecastDate = latestForecast;
            }
        }
        else
        {
            var archive = ReadAsset<ForecastArchive>("verified_history.json");
            var history = BuildForecastInput(archive, firstCompleteWeek, lastCompleteWeek,
                forecastWeek, historyLimit, weekly);
            var observedWeeks = history.History.ToDictionary(pair => pair.Key,
                pair => pair.Value.Count(value => value.HasValue));
            logger.LogInformation(
                "Smart Stock forecast input from {StartWeek} to {ForecastWeek} (exclusive): {CalendarWeeks} calendar weeks, {IncludedSaleLines}/{SaleLines} database sale lines included, {ObservedWeeksBySegment} observed weeks by segment, {ActiveProductsWithRecentSales}/{ActiveProducts} active products with eligible recent sales",
                history.StartWeek, history.ForecastWeek, (history.ForecastWeek.DayNumber - history.StartWeek.DayNumber) / 7,
                includedSaleLines, rows.Count, string.Join(", ", observedWeeks.Select(pair => $"{pair.Key}={pair.Value}")),
                activeProducts.Count(product => recentByProduct.ContainsKey(product.ProductId)), activeProducts.Count);
            if (observedWeeks.Values.All(count => count < 52))
            {
                status = "ยังมีประวัติยอดขายไม่พอสำหรับพยากรณ์ โมเดลต้องใช้ข้อมูลอย่างน้อย 52 สัปดาห์ต่อกลุ่ม";
            }
            else
            {
                modelInput = history;
                var result = await runner.PredictAsync(modelInput, cancellationToken);
                predictions = result.Predictions;
                if (predictions.Count == 0)
                {
                    status = result.FailureMessage ?? "โมเดลยังไม่คืนผลพยากรณ์สำหรับสัปดาห์ที่เลือก";
                }
                else if (predictions.Count < SegmentLabels.Count)
                {
                    status = $"มีผลพยากรณ์ {predictions.Count} จาก {SegmentLabels.Count} กลุ่ม";
                }
            }
        }

        var salesPoints = new List<SmartStockSalesPoint>();
        foreach (var segment in SegmentLabels.Keys)
        {
            for (var week = actualFrom; week <= actualThrough; week = week.AddDays(7))
            {
                salesPoints.Add(new(week, segment, weekly.GetValueOrDefault((week, segment)), null));
            }

            if (predictions.TryGetValue(segment, out var prediction))
            {
                salesPoints.Add(new(forecastWeek, segment, null, prediction.Quantity));
            }
        }

        var activeById = activeProducts.ToDictionary(product => product.ProductId);
        var analyses = new List<SmartStockAnalysis>();
        var historical = forecastWeek < currentWeek;
        var targetActuals = new Dictionary<string, long>();
        if (historical && predictions.Count > 0)
        {
            // Comparison only. These rows are read after inference and never enter the model input.
            var targetRows = await LoadSalesAsync(saleType.Value, forecastWeek, forecastWeek.AddDays(7), cancellationToken);
            foreach (var row in targetRows)
            {
                if (!products.TryGetValue(row.ProductId, out var product) ||
                    product.Segment is not string segment || !predictions.ContainsKey(segment))
                {
                    continue;
                }

                var quantity = product.UsesCases ? row.Cases : row.Pieces;
                if (quantity is > 0 and <= BulkThreshold)
                {
                    targetActuals[segment] = targetActuals.GetValueOrDefault(segment) + quantity;
                }
            }
        }

        var historicalStock = historical && predictions.Count > 0 && recentByProduct.Count > 0
            ? await GetHistoricalStockAsync(forecastWeek, cancellationToken)
            : null;
        var safetyStock = Math.Max(0, configuration.GetValue("SmartStockForecast:SafetyStock", SmartStockDemoCalculator.DefaultSafetyStock));
        foreach (var (segment, prediction) in predictions)
        {
            var recentSales = recentByProduct.Where(sale => products[sale.Key].Segment == segment).ToArray();
            if (recentSales.Length == 0 || !double.IsFinite(prediction.Quantity) ||
                prediction.Quantity is < 0 or > int.MaxValue)
            {
                continue;
            }

            foreach (var allocation in AllocateDemand(recentSales, prediction.Quantity))
            {
                if (!activeById.TryGetValue(allocation.ProductId, out var product))
                {
                    continue;
                }

                var usesCases = products[product.ProductId].UsesCases;
                int stock;
                if (historical)
                {
                    if (historicalStock == null || !historicalStock.TryGetValue(product.ProductId, out var snapshot))
                    {
                        continue;
                    }
                    stock = usesCases ? snapshot.Cases : snapshot.Pieces;
                }
                else
                {
                    stock = product.ProductVariants.Where(variant => variant.IsActive).Sum(variant => usesCases
                        ? variant.StockBalance?.QtyCases ?? 0
                        : variant.StockBalance?.QtyPieces ?? 0);
                }
                var (risk, purchase) = SmartStockDemoCalculator.Analyze(new(
                    product.ProductId, product.ProductName, segment, stock, allocation.Demand,
                    allocation.Demand > 0 ? safetyStock : 0));
                analyses.Add(new(product.Sku, ProductUnits.Normalize(product.Unit), SegmentLabels[segment],
                    prediction.Model, allocation.Share, risk, purchase));
            }
        }

        var segments = SegmentLabels.Select(pair =>
        {
            predictions.TryGetValue(pair.Key, out var prediction);
            DateOnly? inputThrough = null;
            if (prediction != null && modelInput != null)
            {
                var latestIndex = Array.FindLastIndex(modelInput.History[pair.Key], value => value.HasValue);
                if (latestIndex >= 0)
                {
                    inputThrough = SmartStockForecastPeriod.EndOfWeek(modelInput.StartWeek.AddDays(latestIndex * 7));
                }
            }

            return new SmartStockSegmentSummary(pair.Key, pair.Value,
                actualThrough >= firstCompleteWeek ? weekly.GetValueOrDefault((actualThrough, pair.Key)) : null,
                prediction?.Quantity, prediction?.Model, inputThrough,
                targetActuals.TryGetValue(pair.Key, out var actual) ? actual : null);
        }).ToArray();

        return new SmartStockDashboardViewModel
        {
            Period = period,
            SuggestedForecastDate = suggestedForecastDate,
            StockAsOf = historical ? forecastWeek.AddDays(-1) : null,
            ActualsFrom = actualFrom <= actualThrough ? actualFrom : null,
            ActualsThrough = actualThrough >= firstCompleteWeek ? actualThrough : null,
            ActualSales = actualFrom <= actualThrough ? salesPoints.Sum(point => point.Actual ?? 0) : null,
            ForecastSales = predictions.Count > 0 ? predictions.Values.Sum(prediction => prediction.Quantity) : null,
            ProductCount = activeProducts.Count,
            ForecastStatus = status,
            WeeklySales = salesPoints,
            Segments = segments,
            Analyses = analyses.OrderByDescending(item => item.Risk.RiskScore)
                .ThenByDescending(item => item.Purchase.SuggestedQuantity)
                .ThenBy(item => item.Sku, StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    private Task<List<SaleLine>> LoadSalesAsync(int saleType, DateOnly from, DateOnly before, CancellationToken cancellationToken) =>
        context.StockTransactions.AsNoTracking()
            .Where(row => row.TransactionTypeId == saleType && row.TxnDate >= from &&
                          row.TxnDate < before && (row.QtyPieces > 0 || row.QtyCases > 0))
            .Select(row => new SaleLine(row.Variant.ProductId, row.TxnDate, row.QtyPieces, row.QtyCases))
            .ToListAsync(cancellationToken);

    private Task<Dictionary<int, StockSnapshot>> GetHistoricalStockAsync(DateOnly forecastWeek, CancellationToken cancellationToken)
    {
        return context.StockTransactions.AsNoTracking()
            .Where(row => row.TxnDate < forecastWeek && row.Variant.IsActive &&
                          row.Variant.Product.IsActive && row.Variant.Product.Category.IsActive)
            .GroupBy(row => row.Variant.ProductId)
            .Select(group => new StockSnapshot(group.Key,
                group.Sum(row => row.QtyPieces * row.TransactionType.Direction),
                group.Sum(row => row.QtyCases * row.TransactionType.Direction)))
            .ToDictionaryAsync(stock => stock.ProductId, cancellationToken);
    }

    private static SmartStockForecastInput BuildForecastInput(ForecastArchive? archive, DateOnly firstCompleteWeek,
        DateOnly lastCompleteWeek, DateOnly forecastWeek, DateOnly historyLimit,
        Dictionary<(DateOnly Week, string Segment), long> weekly)
    {
        var start = archive != null && archive.StartWeek < firstCompleteWeek ? archive.StartWeek : firstCompleteWeek;
        if (start < historyLimit)
        {
            start = historyLimit;
        }
        var count = (forecastWeek.DayNumber - start.DayNumber) / 7;
        var history = new Dictionary<string, double?[]>();
        foreach (var segment in SegmentLabels.Keys)
        {
            var values = new double?[count];
            for (var index = 0; index < count; index++)
            {
                var week = start.AddDays(index * 7);
                if (week >= firstCompleteWeek && week <= lastCompleteWeek)
                {
                    values[index] = weekly.GetValueOrDefault((week, segment));
                }
                else if (archive != null && week >= archive.StartWeek && week <= archive.DataThrough &&
                         archive.History.TryGetValue(segment, out var archiveValues))
                {
                    var archiveIndex = (week.DayNumber - archive.StartWeek.DayNumber) / 7;
                    values[index] = archiveIndex < archiveValues.Length ? archiveValues[archiveIndex] : null;
                }
            }
            history[segment] = values;
        }
        return new(start, forecastWeek, history);
    }

    private static IEnumerable<(int ProductId, int Demand, decimal Share)> AllocateDemand(
        KeyValuePair<int, long>[] sales, double rawDemand)
    {
        var demand = (int)Math.Round(rawDemand, MidpointRounding.AwayFromZero);
        var total = sales.Sum(sale => sale.Value);
        var shares = sales.Select(sale =>
        {
            var share = (decimal)sale.Value / total;
            var exact = share * demand;
            return (ProductId: sale.Key, Share: share, Whole: (int)exact, Fraction: exact % 1);
        }).OrderByDescending(item => item.Fraction).ThenBy(item => item.ProductId).ToArray();
        var remainder = demand - shares.Sum(item => item.Whole);
        return shares.Select((item, index) => (item.ProductId, item.Whole + (index < remainder ? 1 : 0), item.Share));
    }

    private static SmartStockDashboardViewModel Empty(int count, SmartStockForecastPeriod period, string status) => new()
    {
        ProductCount = count,
        Period = period,
        ForecastStatus = status,
        Segments = SegmentLabels.Select(pair => new SmartStockSegmentSummary(pair.Key, pair.Value, null, null, null)).ToArray()
    };

    private T? ReadAsset<T>(string fileName) where T : class
    {
        return cache.GetOrCreate(fileName, entry =>
        {
            var path = Path.Combine(environment.ContentRootPath, "Forecasting", fileName);
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), SmartStockForecastRunner.JsonOptions);
            }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
                logger.LogWarning(error, "Unable to read Smart Stock asset {FileName}", fileName);
                return null;
            }
        });
    }

    private static DateOnly StartOfWeek(DateOnly date) => date.AddDays(-((int)date.DayOfWeek + 6) % 7);

    private static string? MatchSegment(CatalogItem product, SkuMap? skuMap)
    {
        var sku = product.Sku.Trim().ToUpperInvariant();
        var category = product.Category;
        if (skuMap != null && skuMap.Segments.TryGetValue(sku, out var mapped))
        {
            return mapped;
        }

        if (category.Contains("อะไหล่", StringComparison.Ordinal))
        {
            return null;
        }
        if (category.Contains("ยาง", StringComparison.Ordinal))
        {
            return "tyre";
        }
        if (category.Contains("สระน้ำ", StringComparison.Ordinal))
        {
            return "pool";
        }
        if (category.Contains("รถหัดเดิน", StringComparison.Ordinal) ||
            category.Contains("รถเด็ก", StringComparison.Ordinal))
        {
            return "ride_on";
        }
        if (sku.StartsWith("BLB-", StringComparison.Ordinal) ||
            category.Contains("จักรยาน", StringComparison.Ordinal) ||
            category.Contains("จักรบยาน", StringComparison.Ordinal))
        {
            var size = BicycleSize().Match(product.Name);
            return size.Success ? $"bicycle_{size.Groups[1].Value}" : "bicycle_other";
        }
        return null;
    }

    [GeneratedRegex("""(?<!\d)(12|16|18|20|24)\s*(?:["″“”]|นิ้ว|in\b)""", RegexOptions.IgnoreCase)]
    private static partial Regex BicycleSize();

    private sealed record SaleLine(int ProductId, DateOnly Date, int Pieces, int Cases);
    private sealed record StockSnapshot(int ProductId, int Pieces, int Cases);
    private sealed record CatalogItem(int Id, string Sku, string Name, string Category, string Unit);
    private sealed record ForecastArchive(DateOnly StartWeek, DateOnly DataThrough, Dictionary<string, double?[]> History);
    private sealed record ForecastRegistry(
        [property: JsonPropertyName("data_through")] DateOnly? DataThrough,
        [property: JsonPropertyName("horizon_weeks")] int HorizonWeeks);
    private sealed record SkuMap(Dictionary<string, string> Segments);
}
