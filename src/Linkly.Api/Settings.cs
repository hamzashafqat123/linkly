namespace Linkly.Api;

public sealed class RateLimitSettings
{
    public const string SectionName = "RateLimiting";

    /// <summary>Link creations allowed per API key per minute.</summary>
    public int CreatePerMinute { get; set; } = 30;

    /// <summary>Redirects allowed per client IP per minute.</summary>
    public int RedirectPerMinute { get; set; } = 300;
}

public sealed class SeedSettings
{
    public const string SectionName = "Seed";

    /// <summary>Seed demo data on startup if the database has no links.</summary>
    public bool OnStartup { get; set; }

    /// <summary>Plain-text demo key. Only its hash is stored. Set this only in development.</summary>
    public string? DemoApiKey { get; set; }

    /// <summary>Lets the demo page fetch the demo key from /api/demo/key. Development only.</summary>
    public bool ExposeDemoKey { get; set; }
}
