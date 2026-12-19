using Linkly.Core.Abstractions;
using Linkly.Core.Domain;

namespace Linkly.Api.Endpoints;

/// <param name="Url">Destination URL (http or https, public host).</param>
/// <param name="Alias">Optional custom code, 3-32 chars of [A-Za-z0-9_-].</param>
/// <param name="ExpiresAt">Optional expiry; after it the short link returns 410 Gone.</param>
public sealed record CreateLinkRequest(string? Url, string? Alias, DateTimeOffset? ExpiresAt);

public sealed record LinkResponse(
    string Code,
    string ShortUrl,
    string TargetUrl,
    bool IsCustomAlias,
    DateTime CreatedAt,
    DateTime? ExpiresAt,
    int Clicks)
{
    public static LinkResponse From(Link link, int clicks, HttpRequest request) => new(
        link.Code,
        $"{request.Scheme}://{request.Host}/{link.Code}",
        link.TargetUrl,
        link.IsCustomAlias,
        AsUtc(link.CreatedAtUtc),
        link.ExpiresAtUtc is { } e ? AsUtc(e) : null,
        clicks);

    public static LinkResponse From(LinkSummary summary, HttpRequest request) => From(summary.Link, summary.Clicks, request);

    // SQLite hands DateTimes back as Unspecified; everything is stored in UTC.
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
