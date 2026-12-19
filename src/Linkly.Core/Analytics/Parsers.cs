using Linkly.Core.Domain;

namespace Linkly.Core.Analytics;

/// <summary>
/// Small heuristic User-Agent classifier. Good enough for dashboard buckets; a real deployment
/// could swap in a maintained UA database behind the same method.
/// </summary>
public static class UserAgentParser
{
    private static readonly string[] BotMarkers =
        ["bot", "crawler", "spider", "slurp", "curl/", "wget/", "python-requests", "httpclient",
         "facebookexternalhit", "headless", "preview"];

    private static readonly string[] TabletMarkers = ["ipad", "tablet", "kindle", "silk/", "playbook"];

    private static readonly string[] MobileMarkers =
        ["mobi", "iphone", "ipod", "android", "windows phone", "blackberry", "opera mini"];

    private static readonly string[] DesktopMarkers = ["windows nt", "macintosh", "x11", "linux", "cros"];

    public static DeviceType Parse(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return DeviceType.Unknown;
        }

        var ua = userAgent.ToLowerInvariant();

        if (ContainsAny(ua, BotMarkers))
        {
            return DeviceType.Bot;
        }

        // Android tablets omit "Mobile" from their UA string.
        if (ContainsAny(ua, TabletMarkers) || (ua.Contains("android", StringComparison.Ordinal) && !ua.Contains("mobile", StringComparison.Ordinal)))
        {
            return DeviceType.Tablet;
        }

        if (ContainsAny(ua, MobileMarkers))
        {
            return DeviceType.Mobile;
        }

        return ContainsAny(ua, DesktopMarkers) ? DeviceType.Desktop : DeviceType.Unknown;
    }

    private static bool ContainsAny(string value, string[] markers) =>
        markers.Any(m => value.Contains(m, StringComparison.Ordinal));
}

public static class ReferrerParser
{
    public const string Direct = "(direct)";

    /// <summary>Reduces a Referer header to its host ("www." stripped), or null when absent or invalid.</summary>
    public static string? ToHost(string? referrer)
    {
        if (string.IsNullOrWhiteSpace(referrer)
            || !Uri.TryCreate(referrer.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        return host.Length > 255 ? host[..255] : host;
    }
}
