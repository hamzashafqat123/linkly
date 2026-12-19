namespace Linkly.Core.Domain;

/// <summary>A short link owned by one API key.</summary>
public sealed class Link
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string TargetUrl { get; set; } = string.Empty;
    public bool IsCustomAlias { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public long ApiKeyId { get; set; }

    public bool IsExpired(DateTime nowUtc) => ExpiresAtUtc is { } expires && expires <= nowUtc;
}

/// <summary>One recorded redirect. Only derived, low-cardinality data is stored (no raw IPs or user agents).</summary>
public sealed class Click
{
    public long Id { get; set; }
    public long LinkId { get; set; }
    public DateTime OccurredAtUtc { get; set; }

    /// <summary>Referrer host (for example "news.ycombinator.com"), or null for direct traffic.</summary>
    public string? Referrer { get; set; }

    public DeviceType Device { get; set; }

    /// <summary>ISO 3166-1 alpha-2 code, or "Unknown".</summary>
    public string Country { get; set; } = GeoConstants.Unknown;
}

/// <summary>A management API key. Only the SHA-256 hash of the key is stored.</summary>
public sealed class ApiKey
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;

    /// <summary>First characters of the key, safe to show in logs and UIs.</summary>
    public string Prefix { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }
}

public enum DeviceType
{
    Unknown = 0,
    Desktop = 1,
    Mobile = 2,
    Tablet = 3,
    Bot = 4,
}

public static class GeoConstants
{
    public const string Unknown = "Unknown";
}
