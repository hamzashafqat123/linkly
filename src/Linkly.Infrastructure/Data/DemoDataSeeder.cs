using Linkly.Core.ApiKeys;
using Linkly.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Linkly.Infrastructure.Data;

/// <summary>Creates the demo API key and a handful of links with ~30 days of fake clicks.</summary>
public static class DemoDataSeeder
{
    private static readonly (string Code, string Url, int DailyBase)[] DemoLinks =
    [
        ("portfolio", "https://hamza-shafqat.pages.dev/", 14),
        ("dotnet8", "https://learn.microsoft.com/dotnet/core/whats-new/dotnet-8/overview", 9),
        ("efcore", "https://learn.microsoft.com/ef/core/", 6),
        ("rfc9457", "https://www.rfc-editor.org/rfc/rfc9457", 3),
        ("ratelimit", "https://learn.microsoft.com/aspnet/core/performance/rate-limit", 5),
    ];

    private static readonly (string? Host, int Weight)[] Referrers =
    [
        (null, 30), ("linkedin.com", 25), ("news.ycombinator.com", 15), ("google.com", 12),
        ("x.com", 10), ("github.com", 8),
    ];

    private static readonly (DeviceType Device, int Weight)[] Devices =
    [
        (DeviceType.Desktop, 52), (DeviceType.Mobile, 38), (DeviceType.Tablet, 6), (DeviceType.Bot, 4),
    ];

    private static readonly (string Country, int Weight)[] Countries =
    [
        ("PK", 30), ("US", 22), ("GB", 12), ("DE", 9), ("AE", 9), ("IN", 8), ("CA", 6), ("Unknown", 4),
    ];

    /// <summary>Ensures the demo key exists. Adds demo links and clicks only if the database has no links.</summary>
    /// <returns>True if demo links were inserted.</returns>
    public static async Task<bool> SeedAsync(
        LinklyDbContext db, string demoApiKey, TimeProvider time, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(demoApiKey);
        var now = time.GetUtcNow().UtcDateTime;

        var hash = ApiKeyHasher.Hash(demoApiKey);
        var key = await db.ApiKeys.FirstOrDefaultAsync(k => k.KeyHash == hash, cancellationToken);
        if (key is null)
        {
            key = new ApiKey
            {
                Name = "Demo key",
                KeyHash = hash,
                Prefix = ApiKeyHasher.DisplayPrefix(demoApiKey),
                CreatedAtUtc = now,
            };
            db.ApiKeys.Add(key);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (await db.Links.AnyAsync(cancellationToken))
        {
            return false;
        }

        var random = new Random(42); // deterministic demo data
        var today = now.Date;
        var created = today.AddDays(-31);

        foreach (var (code, url, dailyBase) in DemoLinks)
        {
            var link = new Link
            {
                Code = code,
                TargetUrl = url,
                IsCustomAlias = true,
                CreatedAtUtc = created,
                ApiKeyId = key.Id,
            };
            db.Links.Add(link);
            await db.SaveChangesAsync(cancellationToken);

            var clicks = new List<Click>();
            for (var dayOffset = 29; dayOffset >= 0; dayOffset--)
            {
                var day = today.AddDays(-dayOffset);
                var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                var trend = 1.0 + ((29 - dayOffset) / 40.0); // gentle upward trend
                var count = (int)Math.Round(dailyBase * trend * (weekend ? 0.6 : 1.0) * (0.6 + random.NextDouble() * 0.8));

                for (var i = 0; i < count; i++)
                {
                    var at = day.AddSeconds(random.Next(0, 86_400));
                    if (at > now)
                    {
                        at = now.AddMinutes(-random.Next(1, 60));
                    }

                    clicks.Add(new Click
                    {
                        LinkId = link.Id,
                        OccurredAtUtc = DateTime.SpecifyKind(at, DateTimeKind.Utc),
                        Referrer = Pick(random, Referrers),
                        Device = Pick(random, Devices),
                        Country = Pick(random, Countries),
                    });
                }
            }

            db.Clicks.AddRange(clicks);
            await db.SaveChangesAsync(cancellationToken);
        }

        db.ChangeTracker.Clear();
        return true;
    }

    private static T Pick<T>(Random random, (T Value, int Weight)[] options)
    {
        var roll = random.Next(options.Sum(o => o.Weight));
        foreach (var (value, weight) in options)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        return options[^1].Value;
    }
}
