using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Linkly.Core.Domain;

namespace Linkly.IntegrationTests;

public class ApiTests(LinklyApiFactory factory) : IClassFixture<LinklyApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync() => factory.EnsureKeysAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record LinkDto(string Code, string ShortUrl, string TargetUrl, bool IsCustomAlias, DateTime? ExpiresAt, int Clicks);

    private sealed record NamedCountDto(string Name, int Clicks);

    private sealed record DailyDto(DateOnly Date, int Clicks);

    private sealed record AnalyticsDto(
        string Code, int TotalClicks, List<DailyDto> Daily, List<NamedCountDto> TopReferrers,
        List<NamedCountDto> Devices, List<NamedCountDto> Countries);

    private async Task<LinkDto> CreateAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/links", body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<LinkDto>(Json))!;
    }

    private static string UniqueAlias() => "t" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task Health_swagger_and_demo_page_are_served()
    {
        var client = factory.CreateAnonymousClient();

        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);

        var swagger = await client.GetStringAsync("/swagger/v1/swagger.json");
        swagger.Should().Contain("/api/links").And.Contain("X-Api-Key");

        var page = await client.GetAsync("/");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        (await page.Content.ReadAsStringAsync()).Should().Contain("Linkly");
    }

    [Fact]
    public async Task Management_endpoints_require_a_valid_api_key()
    {
        var anonymous = await factory.CreateAnonymousClient().GetAsync("/api/links");
        var wrongKey = await factory.CreateClientWithKey("lk_not_a_real_key").PostAsJsonAsync("/api/links", new { url = "https://example.com" });

        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        anonymous.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        wrongKey.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Create_returns_201_with_location_and_short_url()
    {
        var client = factory.CreateClientWithKey(LinklyApiFactory.KeyA);

        var response = await client.PostAsJsonAsync("/api/links", new { url = "https://example.com/some/long/path?x=1" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var link = await response.Content.ReadFromJsonAsync<LinkDto>(Json);
        link!.Code.Should().HaveLength(7);
        link.ShortUrl.Should().EndWith("/" + link.Code);
        response.Headers.Location!.ToString().Should().Be($"/api/links/{link.Code}");
    }

    [Theory]
    [InlineData("http://localhost:5000/admin")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.1.2.3/")]
    [InlineData("javascript:alert(1)")]
    public async Task Create_rejects_unsafe_urls_with_validation_problem(string url)
    {
        var response = await factory.CreateClientWithKey(LinklyApiFactory.KeyA).PostAsJsonAsync("/api/links", new { url });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("errors").TryGetProperty("url", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Duplicate_alias_returns_409()
    {
        var client = factory.CreateClientWithKey(LinklyApiFactory.KeyA);
        var alias = UniqueAlias();
        await CreateAsync(client, new { url = "https://example.com", alias });

        var second = await factory.CreateClientWithKey(LinklyApiFactory.KeyB)
            .PostAsJsonAsync("/api/links", new { url = "https://example.org", alias });

        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Redirect_returns_302_to_target_and_404_for_unknown_codes()
    {
        var link = await CreateAsync(factory.CreateClientWithKey(LinklyApiFactory.KeyA), new { url = "https://example.com/target" });
        var visitor = factory.CreateAnonymousClient();

        var hit = await visitor.GetAsync("/" + link.Code);
        var miss = await visitor.GetAsync("/doesNotExist1");

        hit.StatusCode.Should().Be(HttpStatusCode.Redirect);
        hit.Headers.Location.Should().Be(new Uri("https://example.com/target"));
        miss.StatusCode.Should().Be(HttpStatusCode.NotFound);
        miss.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Expired_link_returns_410()
    {
        var alias = UniqueAlias();
        await factory.WithDbAsync(async db =>
        {
            var owner = db.ApiKeys.First();
            db.Links.Add(new Link
            {
                Code = alias,
                TargetUrl = "https://example.com/",
                CreatedAtUtc = DateTime.UtcNow.AddDays(-2),
                ExpiresAtUtc = DateTime.UtcNow.AddDays(-1),
                ApiKeyId = owner.Id,
            });
            await db.SaveChangesAsync();
        });

        var response = await factory.CreateAnonymousClient().GetAsync("/" + alias);

        response.StatusCode.Should().Be(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task Clicks_are_recorded_in_the_background_and_show_up_in_analytics()
    {
        var owner = factory.CreateClientWithKey(LinklyApiFactory.KeyA);
        var link = await CreateAsync(owner, new { url = "https://example.com/tracked", alias = UniqueAlias() });
        var visitor = factory.CreateAnonymousClient();

        for (var i = 0; i < 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/" + link.Code);
            request.Headers.Add("User-Agent", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) Mobile/15E148");
            request.Headers.Referrer = new Uri("https://www.linkedin.com/feed/");
            request.Headers.Add("X-Country", "pk");
            (await visitor.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        // The writer is asynchronous; poll briefly until the clicks land.
        AnalyticsDto? analytics = null;
        for (var attempt = 0; attempt < 50 && analytics?.TotalClicks != 3; attempt++)
        {
            await Task.Delay(100);
            analytics = await owner.GetFromJsonAsync<AnalyticsDto>($"/api/links/{link.Code}/analytics?days=7", Json);
        }

        analytics!.TotalClicks.Should().Be(3);
        analytics.Daily.Should().HaveCount(7);
        analytics.Daily[^1].Clicks.Should().Be(3);
        analytics.TopReferrers.Should().ContainSingle().Which.Should().Be(new NamedCountDto("linkedin.com", 3));
        analytics.Devices.Should().ContainSingle().Which.Should().Be(new NamedCountDto("Mobile", 3));
        analytics.Countries.Should().ContainSingle().Which.Should().Be(new NamedCountDto("PK", 3));

        var listed = await owner.GetFromJsonAsync<List<LinkDto>>("/api/links", Json);
        listed!.Single(l => l.Code == link.Code).Clicks.Should().Be(3);
    }

    [Fact]
    public async Task Analytics_validates_the_window()
    {
        var owner = factory.CreateClientWithKey(LinklyApiFactory.KeyA);
        var link = await CreateAsync(owner, new { url = "https://example.com" });

        var response = await owner.GetAsync($"/api/links/{link.Code}/analytics?days=0");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Links_are_isolated_per_api_key()
    {
        var alpha = factory.CreateClientWithKey(LinklyApiFactory.KeyA);
        var bravo = factory.CreateClientWithKey(LinklyApiFactory.KeyB);
        var link = await CreateAsync(alpha, new { url = "https://example.com/private", alias = UniqueAlias() });

        var bravoList = await bravo.GetFromJsonAsync<List<LinkDto>>("/api/links", Json);
        bravoList!.Should().NotContain(l => l.Code == link.Code);
        (await bravo.GetAsync($"/api/links/{link.Code}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bravo.GetAsync($"/api/links/{link.Code}/analytics")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bravo.DeleteAsync($"/api/links/{link.Code}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alpha.GetAsync($"/api/links/{link.Code}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_removes_the_link_and_invalidates_the_cache()
    {
        var owner = factory.CreateClientWithKey(LinklyApiFactory.KeyA);
        var link = await CreateAsync(owner, new { url = "https://example.com/bye" });
        var visitor = factory.CreateAnonymousClient();
        (await visitor.GetAsync("/" + link.Code)).StatusCode.Should().Be(HttpStatusCode.Redirect); // now cached

        (await owner.DeleteAsync($"/api/links/{link.Code}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await visitor.GetAsync("/" + link.Code)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Create_accepts_future_expiry_and_rejects_past_expiry()
    {
        var owner = factory.CreateClientWithKey(LinklyApiFactory.KeyA);

        var future = await CreateAsync(owner, new { url = "https://example.com", expiresAt = DateTimeOffset.UtcNow.AddDays(3) });
        var past = await owner.PostAsJsonAsync("/api/links", new { url = "https://example.com", expiresAt = DateTimeOffset.UtcNow.AddDays(-1) });

        future.ExpiresAt.Should().NotBeNull();
        past.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Demo_key_endpoint_is_disabled_outside_development()
    {
        var response = await factory.CreateAnonymousClient().GetAsync("/api/demo/key");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}

public class RateLimitTests(LowRateLimitFactory factory) : IClassFixture<LowRateLimitFactory>
{
    [Fact]
    public async Task Link_creation_is_rate_limited_per_api_key()
    {
        await factory.EnsureKeysAsync();
        var alpha = factory.CreateClientWithKey(LinklyApiFactory.KeyA);
        var bravo = factory.CreateClientWithKey(LinklyApiFactory.KeyB);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await alpha.PostAsJsonAsync("/api/links", new { url = "https://example.com" })).StatusCode);
        }

        var limited = await alpha.PostAsJsonAsync("/api/links", new { url = "https://example.com" });
        var otherKey = await bravo.PostAsJsonAsync("/api/links", new { url = "https://example.com" });

        statuses.Should().Equal(HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.TooManyRequests);
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        limited.Headers.Contains("Retry-After").Should().BeTrue();
        otherKey.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}
