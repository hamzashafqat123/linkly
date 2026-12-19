using System.Net;
using Linkly.Core.Validation;

namespace Linkly.Tests;

public class UrlSafetyTests
{
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/path?q=1#frag")]
    [InlineData("https://sub.domain.co.uk:8443/a/b")]
    [InlineData("https://8.8.8.8/dns")]
    [InlineData("https://172.15.255.255/")] // just outside 172.16.0.0/12
    [InlineData("https://[2606:4700:4700::1111]/")]
    [InlineData("  https://example.com/trimmed  ")]
    public void Accepts_public_http_and_https_urls(string url)
    {
        UrlSafety.TryValidate(url, out var uri, out var error).Should().BeTrue(error);
        uri.Should().NotBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.com")]
    [InlineData("/relative/path")]
    [InlineData("ftp://example.com/file")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///etc/passwd")]
    [InlineData("mailto:someone@example.com")]
    public void Rejects_missing_relative_and_non_http_urls(string? url) =>
        UrlSafety.TryValidate(url, out _, out _).Should().BeFalse();

    [Theory]
    [InlineData("http://localhost/")]
    [InlineData("http://LOCALHOST:8080/admin")]
    [InlineData("http://app.localhost/")]
    [InlineData("http://printer.local/")]
    [InlineData("http://db.internal/")]
    [InlineData("http://intranet/")]
    [InlineData("http://localhost./")]
    public void Rejects_localhost_and_internal_host_names(string url) =>
        UrlSafety.TryValidate(url, out _, out _).Should().BeFalse();

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://127.1.2.3:9000/")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("http://172.16.0.1/")]
    [InlineData("http://172.31.255.255/")]
    [InlineData("http://192.168.1.1/router")]
    [InlineData("http://169.254.169.254/latest/meta-data/")] // cloud metadata endpoint
    [InlineData("http://0.0.0.0/")]
    [InlineData("http://100.64.0.1/")]
    [InlineData("http://224.0.0.1/")]
    [InlineData("http://255.255.255.255/")]
    [InlineData("http://2130706433/")] // 127.0.0.1 written as an integer
    [InlineData("http://0x7f000001/")] // 127.0.0.1 in hex
    [InlineData("http://[::1]/")]
    [InlineData("http://[::]/")]
    [InlineData("http://[fd00::1]/")]
    [InlineData("http://[fe80::1]/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]
    [InlineData("http://[::ffff:10.0.0.1]/")]
    public void Rejects_private_loopback_and_reserved_ip_addresses(string url)
    {
        UrlSafety.TryValidate(url, out _, out var error).Should().BeFalse();
        error.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Rejects_embedded_credentials() =>
        UrlSafety.TryValidate("https://user:pass@example.com/", out _, out _).Should().BeFalse();

    [Fact]
    public void Rejects_overlong_urls() =>
        UrlSafety.TryValidate("https://example.com/" + new string('a', UrlSafety.MaxUrlLength), out _, out _)
            .Should().BeFalse();

    [Theory]
    [InlineData("8.8.8.8", false)]
    [InlineData("1.1.1.1", false)]
    [InlineData("192.0.2.10", true)]
    [InlineData("198.18.0.1", true)]
    [InlineData("100.63.255.255", false)]
    [InlineData("100.128.0.0", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("fc00::1", true)]
    [InlineData("ff02::1", true)]
    public void Classifies_addresses(string address, bool blocked) =>
        UrlSafety.IsBlockedAddress(IPAddress.Parse(address)).Should().Be(blocked);
}

public class AliasRulesTests
{
    [Theory]
    [InlineData("abc")]
    [InlineData("my-link_2026")]
    [InlineData("ABCdef123")]
    public void Accepts_valid_aliases(string alias) =>
        AliasRules.TryValidate(alias, out var error).Should().BeTrue(error);

    [Theory]
    [InlineData("ab")]
    [InlineData("has space")]
    [InlineData("slash/inside")]
    [InlineData("dot.html")]
    [InlineData("emoji❤")]
    public void Rejects_malformed_aliases(string alias) =>
        AliasRules.TryValidate(alias, out _).Should().BeFalse();

    [Fact]
    public void Rejects_aliases_longer_than_32_chars() =>
        AliasRules.TryValidate(new string('a', 33), out _).Should().BeFalse();

    [Theory]
    [InlineData("swagger")]
    [InlineData("HEALTH")]
    [InlineData("api")]
    public void Rejects_reserved_paths_case_insensitively(string alias)
    {
        AliasRules.TryValidate(alias, out var error).Should().BeFalse();
        error.Should().Contain("reserved");
    }

    [Theory]
    [InlineData("abc1234", true)]
    [InlineData("index.html", false)]
    [InlineData("ab", false)]
    [InlineData(null, false)]
    public void IsWellFormedCode_guards_the_redirect_route(string? code, bool expected) =>
        AliasRules.IsWellFormedCode(code).Should().Be(expected);
}
