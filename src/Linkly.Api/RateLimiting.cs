using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Linkly.Api;

public static class RateLimiting
{
    public const string CreatePolicy = "create";
    public const string RedirectPolicy = "redirect";

    /// <summary>
    /// Fixed-window limits: link creation per API key, redirects per client IP.
    /// Limits are read from <see cref="RateLimitSettings"/> when a partition is first created.
    /// </summary>
    public static IServiceCollection AddLinklyRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                var problems = http.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = http,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests",
                        Detail = "Rate limit exceeded. Retry after the time given in the Retry-After header.",
                        Type = "https://tools.ietf.org/html/rfc6585#section-4",
                    },
                });
            };

            o.AddPolicy(CreatePolicy, http =>
            {
                var limit = Settings(http).CreatePerMinute;
                var partition = http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } keyId
                    ? "key:" + keyId
                    : "ip:" + ClientIp(http);
                return RateLimitPartition.GetFixedWindowLimiter(partition, _ => Window(limit));
            });

            o.AddPolicy(RedirectPolicy, http =>
            {
                var limit = Settings(http).RedirectPerMinute;
                return RateLimitPartition.GetFixedWindowLimiter("ip:" + ClientIp(http), _ => Window(limit));
            });
        });

        return services;
    }

    private static RateLimitSettings Settings(HttpContext http) =>
        http.RequestServices.GetRequiredService<IOptions<RateLimitSettings>>().Value;

    private static string ClientIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static FixedWindowRateLimiterOptions Window(int permitLimit) => new()
    {
        PermitLimit = Math.Max(1, permitLimit),
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
