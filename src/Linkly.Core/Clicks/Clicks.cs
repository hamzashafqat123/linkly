using Linkly.Core.Abstractions;
using Linkly.Core.Analytics;
using Linkly.Core.Domain;

namespace Linkly.Core.Clicks;

/// <summary>Request details captured on the redirect path, before any parsing.</summary>
public sealed record ClickInfo(string? Referrer, string? UserAgent, string? IpAddress, string? CountryHint);

/// <summary>A click as it sits in the queue.</summary>
public sealed record RawClick(long LinkId, DateTime OccurredAtUtc, ClickInfo Info);

/// <summary>Turns a queued raw click into the stored, privacy-reduced row (runs off the hot path).</summary>
public sealed class ClickFactory(IGeoLocator geoLocator)
{
    public Click Create(RawClick raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return new Click
        {
            LinkId = raw.LinkId,
            OccurredAtUtc = raw.OccurredAtUtc,
            Referrer = ReferrerParser.ToHost(raw.Info.Referrer),
            Device = UserAgentParser.Parse(raw.Info.UserAgent),
            Country = geoLocator.ResolveCountry(raw.Info.IpAddress, raw.Info.CountryHint),
        };
    }
}
