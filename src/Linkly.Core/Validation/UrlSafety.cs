using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Linkly.Core.Validation;

/// <summary>
/// Validates destination URLs. Only absolute http/https URLs to public hosts are accepted, so the
/// shortener cannot be used to point at localhost, internal names or private address ranges.
/// Note: this checks the URL as written. It does not resolve DNS, so a public name that resolves to
/// a private address is not caught here (Linkly never fetches target URLs itself).
/// </summary>
public static class UrlSafety
{
    public const int MaxUrlLength = 2048;

    private static readonly string[] BlockedHostSuffixes =
        [".localhost", ".local", ".internal", ".localdomain", ".home.arpa", ".lan"];

    public static bool TryValidate(
        string? input,
        [NotNullWhen(true)] out Uri? uri,
        [NotNullWhen(false)] out string? error)
    {
        uri = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "URL is required.";
            return false;
        }

        input = input.Trim();
        if (input.Length > MaxUrlLength)
        {
            error = $"URL must be at most {MaxUrlLength} characters.";
            return false;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var parsed))
        {
            error = "URL must be an absolute URL such as https://example.com/page.";
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            error = "Only http and https URLs are allowed.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "URLs with embedded credentials are not allowed.";
            return false;
        }

        var host = parsed.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0)
        {
            error = "URL must include a host.";
            return false;
        }

        if (IPAddress.TryParse(host, out var address))
        {
            if (IsBlockedAddress(address))
            {
                error = "URLs pointing to private, loopback or reserved IP addresses are not allowed.";
                return false;
            }
        }
        else
        {
            if (host == "localhost" || BlockedHostSuffixes.Any(s => host.EndsWith(s, StringComparison.Ordinal)))
            {
                error = "URLs pointing to localhost or internal host names are not allowed.";
                return false;
            }

            if (!host.Contains('.', StringComparison.Ordinal))
            {
                error = "URL host must be a fully qualified domain name.";
                return false;
            }
        }

        uri = parsed;
        error = null;
        return true;
    }

    /// <summary>True for loopback, private, link-local, CGNAT, multicast and other non-public ranges.</summary>
    public static bool IsBlockedAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] switch
            {
                0 => true,                                  // 0.0.0.0/8 "this network"
                10 => true,                                 // 10.0.0.0/8 private
                100 => b[1] is >= 64 and <= 127,            // 100.64.0.0/10 carrier-grade NAT
                127 => true,                                // loopback
                169 => b[1] == 254,                         // link-local, incl. cloud metadata 169.254.169.254
                172 => b[1] is >= 16 and <= 31,             // 172.16.0.0/12 private
                192 => (b[1] == 168)                        // 192.168.0.0/16 private
                       || (b[1] == 0 && b[2] == 0)          // 192.0.0.0/24 IETF protocol assignments
                       || (b[1] == 0 && b[2] == 2),         // 192.0.2.0/24 documentation
                198 => b[1] is 18 or 19                     // 198.18.0.0/15 benchmarking
                       || (b[1] == 51 && b[2] == 100),      // 198.51.100.0/24 documentation
                203 => b[1] == 0 && b[2] == 113,            // 203.0.113.0/24 documentation
                >= 224 => true,                             // multicast, reserved, broadcast
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast)
            {
                return true;
            }

            var b = address.GetAddressBytes();
            return (b[0] & 0xFE) == 0xFC; // fc00::/7 unique local
        }

        return true;
    }
}
