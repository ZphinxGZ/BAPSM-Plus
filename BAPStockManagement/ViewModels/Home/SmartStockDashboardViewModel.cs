using System.Globalization;

namespace BAPStockManagement.ViewModels.Home;

public sealed class SmartStockDashboardViewModel
{
    public SmartStockForecastPeriod Period { get; init; } = new(default, default, null);
    public DateOnly ForecastWeek => Period.WeekStart;
    public DateOnly? SuggestedForecastDate { get; init; }
    public DateOnly? StockAsOf { get; init; }
    public DateOnly? ActualsThrough { get; init; }
    public DateOnly? ActualsFrom { get; init; }
    public long? ActualSales { get; init; }
    public double? ForecastSales { get; init; }
    public int ProductCount { get; init; }
    public string? ForecastStatus { get; init; }
    public IReadOnlyList<SmartStockSalesPoint> WeeklySales { get; init; } = [];
    public IReadOnlyList<SmartStockSegmentSummary> Segments { get; init; } = [];
    public IReadOnlyList<SmartStockAnalysis> Analyses { get; init; } = [];
}

public sealed record SmartStockForecastPeriod(DateOnly WeekStart, DateOnly CurrentWeek, DateOnly? EarliestWeek)
{
    public DateOnly WeekEnd => EndOfWeek(WeekStart);
    public static DateOnly EndOfWeek(DateOnly monday) =>
        monday.AddDays(Math.Min(6, DateOnly.MaxValue.DayNumber - monday.DayNumber));

    public static string FormatDate(DateOnly date) =>
        $"{date.Day} {date.ToString("MMMM", CultureInfo.GetCultureInfo("th-TH"))} {date.Year}";

    public static string FormatWeek(DateOnly monday) => $"{FormatDate(monday)} – {FormatDate(EndOfWeek(monday))}";
}

public sealed record SmartStockSalesPoint(DateOnly WeekStart, string Segment, long? Actual, double? Forecast);

public sealed record SmartStockSegmentSummary(
    string Segment, string Label, long? LastWeekActual, double? Forecast, string? Model,
    DateOnly? InputThrough = null, long? TargetWeekActual = null);

public sealed record SmartStockAnalysis(
    string Sku, string Unit, string SegmentLabel, string Model, decimal SalesShare,
    SmartStockDemoRiskItem Risk, SmartStockDemoPurchaseItem Purchase);

public sealed record SmartStockAnalysisListViewModel(
    IReadOnlyList<SmartStockAnalysis> Items, bool Buying, string EmptyMessage);
