using Linkly.Core.Analytics;
using Linkly.Core.Clicks;
using Linkly.Core.Domain;

namespace Linkly.Core.Abstractions;

public sealed record LinkSummary(Link Link, int Clicks);

public interface ILinkRepository
{
    Task<Link?> FindByCodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>Inserts the link. Returns false (and inserts nothing) if the code already exists.</summary>
    Task<bool> TryAddAsync(Link link, CancellationToken cancellationToken);

    Task<IReadOnlyList<LinkSummary>> ListAsync(long apiKeyId, int limit, CancellationToken cancellationToken);

    Task DeleteAsync(Link link, CancellationToken cancellationToken);
}

public interface IClickRepository
{
    /// <summary>Persists clicks; clicks for links that no longer exist are skipped.</summary>
    Task AddRangeAsync(IReadOnlyCollection<Click> clicks, CancellationToken cancellationToken);

    Task<int> CountAsync(long linkId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ClickSnapshot>> GetSnapshotsAsync(
        long linkId, DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken);
}

public interface IApiKeyRepository
{
    Task<ApiKey?> FindByHashAsync(string keyHash, CancellationToken cancellationToken);

    Task AddAsync(ApiKey apiKey, CancellationToken cancellationToken);
}

/// <summary>What the redirect hot path needs; small enough to cache.</summary>
public sealed record CachedLink(long Id, string Code, string TargetUrl, DateTime? ExpiresAtUtc);

/// <summary>Code-to-URL cache. In-memory by default; a Redis implementation can sit behind it.</summary>
public interface ILinkCache
{
    bool TryGet(string code, out CachedLink? link);

    void Set(CachedLink link);

    void Remove(string code);
}

/// <summary>Fire-and-forget queue for clicks so redirects never wait on the database.</summary>
public interface IClickQueue
{
    /// <summary>Returns false if the queue is full and the click was dropped.</summary>
    bool TryEnqueue(RawClick click);
}

/// <summary>Resolves a country for a click. The default implementation trusts an upstream header.</summary>
public interface IGeoLocator
{
    string ResolveCountry(string? ipAddress, string? countryHint);
}
