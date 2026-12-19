using System.Threading.Channels;
using Linkly.Core;
using Linkly.Core.Abstractions;
using Linkly.Core.Clicks;
using Linkly.Core.Domain;
using Microsoft.Extensions.Caching.Memory;

namespace Linkly.Infrastructure.Runtime;

/// <summary><see cref="ILinkCache"/> backed by <see cref="IMemoryCache"/>.</summary>
public sealed class MemoryLinkCache(IMemoryCache cache, LinkOptions options) : ILinkCache
{
    private static string Key(string code) => "link:" + code;

    public bool TryGet(string code, out CachedLink? link) => cache.TryGetValue(Key(code), out link);

    public void Set(CachedLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        cache.Set(Key(link.Code), link, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = options.CacheDuration,
            Size = 1,
        });
    }

    public void Remove(string code) => cache.Remove(Key(code));
}

/// <summary>
/// Bounded in-process queue between the redirect endpoint and the background writer.
/// When full, new clicks are dropped (counted) instead of slowing redirects down.
/// </summary>
public sealed class ChannelClickQueue : IClickQueue
{
    private readonly Channel<RawClick> _channel;
    private long _dropped;

    public ChannelClickQueue(int capacity = 10_000)
    {
        _channel = Channel.CreateBounded<RawClick>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // with TryWrite this means "reject when full"
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public ChannelReader<RawClick> Reader => _channel.Reader;

    public long DroppedCount => Interlocked.Read(ref _dropped);

    public bool TryEnqueue(RawClick click)
    {
        if (_channel.Writer.TryWrite(click))
        {
            return true;
        }

        Interlocked.Increment(ref _dropped);
        return false;
    }

    public void Complete() => _channel.Writer.TryComplete();
}

/// <summary>
/// Stub geo lookup: trusts a two-letter country code supplied by an upstream proxy or CDN
/// (for example Cloudflare's CF-IPCountry, forwarded as X-Country). Swap for a GeoIP database later.
/// </summary>
public sealed class HeaderGeoLocator : IGeoLocator
{
    public string ResolveCountry(string? ipAddress, string? countryHint)
    {
        var hint = countryHint?.Trim();
        return hint is { Length: 2 } && hint.All(char.IsAsciiLetter)
            ? hint.ToUpperInvariant()
            : GeoConstants.Unknown;
    }
}
