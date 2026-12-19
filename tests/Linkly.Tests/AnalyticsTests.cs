using Linkly.Core.Analytics;
using Linkly.Core.Clicks;
using Linkly.Core.Domain;
using Linkly.Infrastructure.Runtime;

namespace Linkly.Tests;

public class UserAgentParserTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0 Safari/537.36", DeviceType.Desktop)]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_5) AppleWebKit/605.1.15 Version/17.5 Safari/605.1.15", DeviceType.Desktop)]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0", DeviceType.Desktop)]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148", DeviceType.Mobile)]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36", DeviceType.Mobile)]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 17_5 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148", DeviceType.Tablet)]
    [InlineData("Mozilla/5.0 (Linux; Android 13; SM-X710) AppleWebKit/537.36 Chrome/131.0 Safari/537.36", DeviceType.Tablet)]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", DeviceType.Bot)]
    [InlineData("curl/8.5.0", DeviceType.Bot)]
    [InlineData("facebookexternalhit/1.1", DeviceType.Bot)]
    [InlineData("SomethingElse/1.0", DeviceType.Unknown)]
    [InlineData("", DeviceType.Unknown)]
    [InlineData(null, DeviceType.Unknown)]
    public void Classifies_user_agents(string? userAgent, DeviceType expected) =>
        UserAgentParser.Parse(userAgent).Should().Be(expected);
}

public class ReferrerParserTests
{
    [Theory]
    [InlineData("https://www.linkedin.com/feed/", "linkedin.com")]
    [InlineData("https://News.YCombinator.com/item?id=1", "news.ycombinator.com")]
    [InlineData("http://example.org", "example.org")]
    [InlineData("android-app://com.slack", null)]
    [InlineData("not a url", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Reduces_referrer_to_host(string? referrer, string? expected) =>
        ReferrerParser.ToHost(referrer).Should().Be(expected);
}

public class AnalyticsCalculatorTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 7);

    private static ClickSnapshot Click(int day, string? referrer = null, DeviceType device = DeviceType.Desktop, string country = "US") =>
        new(new DateTime(2026, 12, day, 12, 0, 0, DateTimeKind.Utc), referrer, device, country);

    [Fact]
    public void Daily_series_covers_every_day_and_fills_gaps_with_zero()
    {
        var result = AnalyticsCalculator.Build("abc", [Click(2), Click(2), Click(5)], From, To);

        result.Daily.Should().HaveCount(7);
        result.Daily.Select(d => d.Clicks).Should().Equal(0, 2, 0, 0, 1, 0, 0);
        result.TotalClicks.Should().Be(3);
    }

    [Fact]
    public void Clicks_outside_the_window_are_ignored()
    {
        var result = AnalyticsCalculator.Build("abc", [Click(8), Click(3)], From, To);
        result.TotalClicks.Should().Be(1);
    }

    [Fact]
    public void Referrers_are_ranked_and_direct_traffic_is_labelled()
    {
        var clicks = new[]
        {
            Click(1, "x.com"), Click(1, "linkedin.com"), Click(2, "linkedin.com"), Click(3), Click(3), Click(3),
        };

        var result = AnalyticsCalculator.Build("abc", clicks, From, To, top: 2);

        result.TopReferrers.Should().Equal(
            new NamedCount(ReferrerParser.Direct, 3),
            new NamedCount("linkedin.com", 2));
    }

    [Fact]
    public void Devices_and_countries_are_counted()
    {
        var clicks = new[]
        {
            Click(1, device: DeviceType.Mobile, country: "PK"),
            Click(1, device: DeviceType.Mobile, country: "PK"),
            Click(1, device: DeviceType.Desktop, country: "GB"),
        };

        var result = AnalyticsCalculator.Build("abc", clicks, From, To);

        result.Devices.Should().Equal(new NamedCount("Mobile", 2), new NamedCount("Desktop", 1));
        result.Countries.Should().Equal(new NamedCount("PK", 2), new NamedCount("GB", 1));
    }

    [Fact]
    public void Rejects_inverted_range() =>
        FluentActions.Invoking(() => AnalyticsCalculator.Build("abc", [], To, From)).Should().Throw<ArgumentException>();
}

public class ClickFactoryTests
{
    [Fact]
    public void Raw_click_is_reduced_to_stored_fields()
    {
        var factory = new ClickFactory(new HeaderGeoLocator());
        var at = new DateTime(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc);
        var raw = new RawClick(42, at, new ClickInfo(
            "https://www.google.com/search?q=linkly",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) Mobile/15E148",
            "203.0.113.9",
            "pk"));

        var click = factory.Create(raw);

        click.LinkId.Should().Be(42);
        click.OccurredAtUtc.Should().Be(at);
        click.Referrer.Should().Be("google.com");
        click.Device.Should().Be(DeviceType.Mobile);
        click.Country.Should().Be("PK");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("USA")]
    [InlineData("1A")]
    public void Unknown_or_malformed_country_header_maps_to_unknown(string? hint) =>
        new HeaderGeoLocator().ResolveCountry(null, hint).Should().Be(GeoConstants.Unknown);
}
