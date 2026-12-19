namespace Linkly.Core;

/// <summary>Tunables for link creation and lookups (bound from the "Links" config section).</summary>
public sealed class LinkOptions
{
    public const string SectionName = "Links";

    /// <summary>Length of generated codes (4-10).</summary>
    public int CodeLength { get; set; } = 7;

    /// <summary>How many random codes to try before giving up.</summary>
    public int MaxCodeAttempts { get; set; } = 5;

    /// <summary>How long a code-to-URL mapping stays in the cache.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Upper bound for the analytics window.</summary>
    public int MaxAnalyticsDays { get; set; } = 365;
}
