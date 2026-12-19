using Linkly.Core.Abstractions;
using Linkly.Core.Analytics;
using Linkly.Core.Clicks;
using Linkly.Core.Domain;
using Linkly.Core.ShortCodes;
using Linkly.Core.Validation;

namespace Linkly.Core.Services;

public sealed record CreateLinkCommand(string? Url, string? Alias, DateTime? ExpiresAtUtc);

/// <summary>Application service for links: create, resolve (redirect), list, delete, analytics.</summary>
public sealed class LinkService(
    ILinkRepository links,
    IClickRepository clicks,
    IShortCodeGenerator codeGenerator,
    ILinkCache cache,
    IClickQueue clickQueue,
    TimeProvider time,
    LinkOptions options)
{
    public async Task<OperationResult<Link>> CreateAsync(
        CreateLinkCommand command, long apiKeyId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = time.GetUtcNow().UtcDateTime;
        var errors = new Dictionary<string, string[]>();

        if (!UrlSafety.TryValidate(command.Url, out var uri, out var urlError))
        {
            errors["url"] = [urlError];
        }

        var alias = string.IsNullOrWhiteSpace(command.Alias) ? null : command.Alias.Trim();
        if (alias is not null && !AliasRules.TryValidate(alias, out var aliasError))
        {
            errors["alias"] = [aliasError];
        }

        if (command.ExpiresAtUtc is { } expires && expires <= now)
        {
            errors["expiresAt"] = ["Expiry must be in the future."];
        }

        if (errors.Count > 0 || uri is null)
        {
            return OperationResult<Link>.Invalid(errors);
        }

        var targetUrl = uri.AbsoluteUri;
        if (alias is not null)
        {
            var link = NewLink(alias, isCustom: true);
            return await links.TryAddAsync(link, cancellationToken)
                ? Created(link)
                : OperationResult<Link>.Fail(ErrorKind.Conflict, $"The alias '{alias}' is already taken.");
        }

        // Random codes: collisions are rare but possible, so retry with a fresh code a few times.
        for (var attempt = 0; attempt < options.MaxCodeAttempts; attempt++)
        {
            var link = NewLink(codeGenerator.Generate(), isCustom: false);
            if (await links.TryAddAsync(link, cancellationToken))
            {
                return Created(link);
            }
        }

        return OperationResult<Link>.Fail(
            ErrorKind.Unavailable, "Could not allocate a unique short code. Please try again.");

        Link NewLink(string code, bool isCustom) => new()
        {
            Code = code,
            TargetUrl = targetUrl,
            IsCustomAlias = isCustom,
            CreatedAtUtc = now,
            ExpiresAtUtc = command.ExpiresAtUtc,
            ApiKeyId = apiKeyId,
        };
    }

    /// <summary>Hot path: cache first, database on miss, click queued without awaiting any I/O.</summary>
    public async Task<RedirectResult> RedirectAsync(
        string code, ClickInfo clickInfo, CancellationToken cancellationToken = default)
    {
        if (!cache.TryGet(code, out var cached) || cached is null)
        {
            var link = await links.FindByCodeAsync(code, cancellationToken);
            if (link is null)
            {
                return new RedirectResult(RedirectStatus.NotFound, null);
            }

            cached = ToCached(link);
            cache.Set(cached);
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (cached.ExpiresAtUtc is { } expires && expires <= now)
        {
            return new RedirectResult(RedirectStatus.Expired, null);
        }

        clickQueue.TryEnqueue(new RawClick(cached.Id, now, clickInfo));
        return new RedirectResult(RedirectStatus.Found, cached.TargetUrl);
    }

    public Task<IReadOnlyList<LinkSummary>> ListAsync(
        long apiKeyId, int limit, CancellationToken cancellationToken = default) =>
        links.ListAsync(apiKeyId, Math.Clamp(limit, 1, 200), cancellationToken);

    public async Task<Link?> GetOwnedAsync(string code, long apiKeyId, CancellationToken cancellationToken = default)
    {
        var link = await links.FindByCodeAsync(code, cancellationToken);
        return link is not null && link.ApiKeyId == apiKeyId ? link : null;
    }

    public async Task<LinkSummary?> GetSummaryAsync(string code, long apiKeyId, CancellationToken cancellationToken = default)
    {
        var link = await GetOwnedAsync(code, apiKeyId, cancellationToken);
        return link is null ? null : new LinkSummary(link, await clicks.CountAsync(link.Id, cancellationToken));
    }

    public async Task<bool> DeleteAsync(string code, long apiKeyId, CancellationToken cancellationToken = default)
    {
        var link = await GetOwnedAsync(code, apiKeyId, cancellationToken);
        if (link is null)
        {
            return false;
        }

        await links.DeleteAsync(link, cancellationToken);
        cache.Remove(code);
        return true;
    }

    public async Task<OperationResult<LinkAnalytics>> GetAnalyticsAsync(
        string code, long apiKeyId, int days, CancellationToken cancellationToken = default)
    {
        if (days < 1 || days > options.MaxAnalyticsDays)
        {
            return OperationResult<LinkAnalytics>.Invalid(new Dictionary<string, string[]>
            {
                ["days"] = [$"days must be between 1 and {options.MaxAnalyticsDays}."],
            });
        }

        var link = await GetOwnedAsync(code, apiKeyId, cancellationToken);
        if (link is null)
        {
            return OperationResult<LinkAnalytics>.Fail(ErrorKind.NotFound, $"Link '{code}' was not found.");
        }

        var to = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var from = to.AddDays(-(days - 1));
        var snapshots = await clicks.GetSnapshotsAsync(
            link.Id,
            from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            cancellationToken);

        return OperationResult<LinkAnalytics>.Ok(AnalyticsCalculator.Build(link.Code, snapshots.ToList(), from, to));
    }

    private OperationResult<Link> Created(Link link)
    {
        cache.Set(ToCached(link));
        return OperationResult<Link>.Ok(link);
    }

    private static CachedLink ToCached(Link link) => new(link.Id, link.Code, link.TargetUrl, link.ExpiresAtUtc);
}
