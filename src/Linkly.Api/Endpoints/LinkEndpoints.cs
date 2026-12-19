using System.Security.Claims;
using Linkly.Api.Auth;
using Linkly.Core.Analytics;
using Linkly.Core.Clicks;
using Linkly.Core.Services;
using Linkly.Core.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Linkly.Api.Endpoints;

public static class LinkEndpoints
{
    public static IEndpointRouteBuilder MapLinkEndpoints(this IEndpointRouteBuilder app)
    {
        var links = app.MapGroup("/api/links")
            .RequireAuthorization()
            .WithTags("Links");

        links.MapPost("/", CreateAsync)
            .RequireRateLimiting(RateLimiting.CreatePolicy)
            .WithName("CreateLink")
            .WithSummary("Create a short link (optional custom alias and expiry).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithOpenApi();

        links.MapGet("/", ListAsync)
            .WithName("ListLinks")
            .WithSummary("List your links, newest first, with total click counts.")
            .WithOpenApi();

        links.MapGet("/{code}", GetAsync)
            .WithName("GetLink")
            .WithSummary("Get one of your links.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithOpenApi();

        links.MapDelete("/{code}", DeleteAsync)
            .WithName("DeleteLink")
            .WithSummary("Delete one of your links and its clicks.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithOpenApi();

        links.MapGet("/{code}/analytics", AnalyticsAsync)
            .WithName("GetLinkAnalytics")
            .WithSummary("Clicks per day, top referrers, devices and countries for the last N days.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithOpenApi();

        return app;
    }

    public static IEndpointRouteBuilder MapRedirectEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/{code:minlength(3):maxlength(32)}", RedirectAsync)
            .RequireRateLimiting(RateLimiting.RedirectPolicy)
            .WithTags("Redirect")
            .WithName("FollowShortLink")
            .WithSummary("302 redirect to the target URL. The click is recorded asynchronously.")
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .WithOpenApi();
        return app;
    }

    public static IEndpointRouteBuilder MapDemoEndpoints(this IEndpointRouteBuilder app)
    {
        // Lets the demo page pick up the development demo key. Returns 404 unless explicitly enabled.
        app.MapGet("/api/demo/key", Results<Ok<DemoKeyResponse>, NotFound> (IOptions<SeedSettings> seed) =>
                seed.Value is { ExposeDemoKey: true, DemoApiKey: { Length: > 0 } key }
                    ? TypedResults.Ok(new DemoKeyResponse(key))
                    : TypedResults.NotFound())
            .ExcludeFromDescription();
        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateLinkRequest request, ClaimsPrincipal user, HttpRequest http, LinkService service, CancellationToken ct)
    {
        var command = new CreateLinkCommand(request.Url, request.Alias, request.ExpiresAt?.UtcDateTime);
        var result = await service.CreateAsync(command, user.GetApiKeyId(), ct);
        if (!result.Succeeded)
        {
            return ToProblem(result);
        }

        var body = LinkResponse.From(result.Value!, 0, http);
        return TypedResults.Created($"/api/links/{body.Code}", body);
    }

    private static async Task<Ok<List<LinkResponse>>> ListAsync(
        ClaimsPrincipal user, HttpRequest http, LinkService service, CancellationToken ct, int limit = 50)
    {
        var summaries = await service.ListAsync(user.GetApiKeyId(), limit, ct);
        return TypedResults.Ok(summaries.Select(s => LinkResponse.From(s, http)).ToList());
    }

    private static async Task<IResult> GetAsync(
        string code, ClaimsPrincipal user, HttpRequest http, LinkService service, CancellationToken ct)
    {
        var summary = await service.GetSummaryAsync(code, user.GetApiKeyId(), ct);
        return summary is null ? NotFound(code) : TypedResults.Ok(LinkResponse.From(summary, http));
    }

    private static async Task<IResult> DeleteAsync(string code, ClaimsPrincipal user, LinkService service, CancellationToken ct) =>
        await service.DeleteAsync(code, user.GetApiKeyId(), ct) ? TypedResults.NoContent() : NotFound(code);

    private static async Task<IResult> AnalyticsAsync(
        string code, ClaimsPrincipal user, LinkService service, CancellationToken ct, int days = 30)
    {
        var result = await service.GetAnalyticsAsync(code, user.GetApiKeyId(), days, ct);
        return result.Succeeded ? TypedResults.Ok<LinkAnalytics>(result.Value!) : ToProblem(result);
    }

    private static async Task<IResult> RedirectAsync(string code, HttpContext http, LinkService service, CancellationToken ct)
    {
        if (!AliasRules.IsWellFormedCode(code))
        {
            return NotFound(code);
        }

        var headers = http.Request.Headers;
        var info = new ClickInfo(
            Referrer: headers.Referer.ToString(),
            UserAgent: headers.UserAgent.ToString(),
            IpAddress: http.Connection.RemoteIpAddress?.ToString(),
            CountryHint: headers["X-Country"].ToString());

        var result = await service.RedirectAsync(code, info, ct);
        switch (result.Status)
        {
            case RedirectStatus.Found:
                http.Response.Headers.CacheControl = "no-store"; // every visit should reach us and be counted
                return TypedResults.Redirect(result.TargetUrl!, permanent: false);
            case RedirectStatus.Expired:
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status410Gone, title: "Link expired", detail: $"Short link '{code}' has expired.");
            default:
                return NotFound(code);
        }
    }

    private static ProblemHttpResult NotFound(string code) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: $"Short link '{code}' was not found.");

    private static IResult ToProblem<T>(OperationResult<T> result) => result.Error switch
    {
        ErrorKind.Validation => TypedResults.ValidationProblem(
            result.ValidationErrors!.ToDictionary(kv => kv.Key, kv => kv.Value)),
        ErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: result.Message),
        ErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: result.Message),
        _ => TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Unavailable", detail: result.Message),
    };
}

public sealed record DemoKeyResponse(string ApiKey);
