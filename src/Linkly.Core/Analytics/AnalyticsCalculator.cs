using Linkly.Core.Domain;

namespace Linkly.Core.Analytics;

public sealed record ClickSnapshot(DateTime OccurredAtUtc, string? Referrer, DeviceType Device, string Country);

public sealed record DailyCount(DateOnly Date, int Clicks);

public sealed record NamedCount(string Name, int Clicks);

public sealed record LinkAnalytics(
    string Code,
    DateOnly From,
    DateOnly To,
    int TotalClicks,
    IReadOnlyList<DailyCount> Daily,
    IReadOnlyList<NamedCount> TopReferrers,
    IReadOnlyList<NamedCount> Devices,
    IReadOnlyList<NamedCount> Countries);

/// <summary>Pure aggregation of click rows into the analytics response.</summary>
public static class AnalyticsCalculator
{
    public static LinkAnalytics Build(
        string code, IReadOnlyCollection<ClickSnapshot> clicks, DateOnly from, DateOnly to, int top = 5)
    {
        ArgumentNullException.ThrowIfNull(clicks);
        if (to < from)
        {
            throw new ArgumentException("'to' must not be before 'from'.", nameof(to));
        }

        var inRange = clicks
            .Where(c => DateOnly.FromDateTime(c.OccurredAtUtc) is var d && d >= from && d <= to)
            .ToList();

        var perDay = inRange
            .GroupBy(c => DateOnly.FromDateTime(c.OccurredAtUtc))
            .ToDictionary(g => g.Key, g => g.Count());

        var daily = new List<DailyCount>(to.DayNumber - from.DayNumber + 1);
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            daily.Add(new DailyCount(day, perDay.GetValueOrDefault(day)));
        }

        return new LinkAnalytics(
            code,
            from,
            to,
            inRange.Count,
            daily,
            Rank(inRange.Select(c => c.Referrer ?? ReferrerParser.Direct), top),
            Rank(inRange.Select(c => c.Device.ToString()), int.MaxValue),
            Rank(inRange.Select(c => c.Country), top));
    }

    private static List<NamedCount> Rank(IEnumerable<string> values, int top) =>
        values
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Select(g => new NamedCount(g.Key, g.Count()))
            .OrderByDescending(n => n.Clicks)
            .ThenBy(n => n.Name, StringComparer.Ordinal)
            .Take(top)
            .ToList();
}
