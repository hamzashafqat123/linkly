using Linkly.Core;
using Linkly.Core.Abstractions;
using Linkly.Core.Analytics;
using Linkly.Core.ApiKeys;
using Linkly.Core.Clicks;
using Linkly.Core.Domain;
using Linkly.Core.Services;
using Linkly.Core.ShortCodes;
using Linkly.Infrastructure.Runtime;
using Microsoft.Extensions.Caching.Memory;

namespace Linkly.Tests;

public class LinkServiceTests
{
    private const long Owner = 1;
    private const long OtherOwner = 2;

    private readonly FakeLinkRepository _links = new();
    private readonly FakeClickRepository _clicks = new();
    private readonly QueueCodes _codes = new();
    private readonly FakeCache _cache = new();
    private readonly RecordingQueue _queue = new();
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
    private readonly LinkService _service;

    public LinkServiceTests()
    {
        _service = new LinkService(_links, _clicks, _codes, _cache, _queue, _time, new LinkOptions { MaxCodeAttempts = 3 });
    }

    private static readonly ClickInfo AnyClick = new("https://x.com/", "curl/8", "203.0.113.1", "US");

    [Fact]
    public async Task Creates_link_with_generated_code_and_caches_it()
    {
        _codes.Enqueue("Abc1234");

        var result = await _service.CreateAsync(new CreateLinkCommand("https://example.com/page", null, null), Owner);

        result.Succeeded.Should().BeTrue();
        result.Value!.Code.Should().Be("Abc1234");
        result.Value.TargetUrl.Should().Be("https://example.com/page");
        result.Value.IsCustomAlias.Should().BeFalse();
        result.Value.ApiKeyId.Should().Be(Owner);
        _cache.Entries.Should().ContainKey("Abc1234");
    }

    [Fact]
    public async Task Retries_with_a_new_code_on_collision()
    {
        await _links.TryAddAsync(new Link { Code = "taken01", TargetUrl = "https://a.com/", ApiKeyId = Owner }, default);
        _codes.Enqueue("taken01", "taken01", "fresh01");

        var result = await _service.CreateAsync(new CreateLinkCommand("https://example.com", null, null), Owner);

        result.Succeeded.Should().BeTrue();
        result.Value!.Code.Should().Be("fresh01");
        _codes.Calls.Should().Be(3);
    }

    [Fact]
    public async Task Gives_up_after_max_attempts()
    {
        await _links.TryAddAsync(new Link { Code = "taken01", TargetUrl = "https://a.com/", ApiKeyId = Owner }, default);
        _codes.Enqueue("taken01", "taken01", "taken01", "never01");

        var result = await _service.CreateAsync(new CreateLinkCommand("https://example.com", null, null), Owner);

        result.Error.Should().Be(ErrorKind.Unavailable);
        _codes.Calls.Should().Be(3);
    }

    [Fact]
    public async Task Custom_alias_is_used_and_conflicts_are_reported()
    {
        var first = await _service.CreateAsync(new CreateLinkCommand("https://example.com", "launch", null), Owner);
        var second = await _service.CreateAsync(new CreateLinkCommand("https://other.com", "launch", null), OtherOwner);

        first.Value!.Code.Should().Be("launch");
        first.Value.IsCustomAlias.Should().BeTrue();
        second.Error.Should().Be(ErrorKind.Conflict);
        _codes.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Invalid_input_returns_field_errors()
    {
        var result = await _service.CreateAsync(
            new CreateLinkCommand("http://192.168.0.10/admin", "a b", _time.GetUtcNow().UtcDateTime.AddMinutes(-1)), Owner);

        result.Error.Should().Be(ErrorKind.Validation);
        result.ValidationErrors.Should().ContainKeys("url", "alias", "expiresAt");
        _links.Count.Should().Be(0);
    }

    [Fact]
    public async Task Redirect_returns_target_and_queues_a_click()
    {
        _codes.Enqueue("Abc1234");
        var link = (await _service.CreateAsync(new CreateLinkCommand("https://example.com/", null, null), Owner)).Value!;

        var result = await _service.RedirectAsync("Abc1234", AnyClick);

        result.Status.Should().Be(RedirectStatus.Found);
        result.TargetUrl.Should().Be("https://example.com/");
        _queue.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new RawClick(link.Id, _time.GetUtcNow().UtcDateTime, AnyClick));
    }

    [Fact]
    public async Task Redirect_uses_the_cache_after_the_first_lookup()
    {
        await _links.TryAddAsync(new Link { Code = "cached1", TargetUrl = "https://example.com/", ApiKeyId = Owner }, default);

        await _service.RedirectAsync("cached1", AnyClick);
        await _service.RedirectAsync("cached1", AnyClick);
        await _service.RedirectAsync("cached1", AnyClick);

        _links.FindCalls.Should().Be(1);
        _queue.Items.Should().HaveCount(3);
    }

    [Fact]
    public async Task Redirect_to_unknown_code_is_not_found_and_records_nothing()
    {
        var result = await _service.RedirectAsync("missing", AnyClick);

        result.Status.Should().Be(RedirectStatus.NotFound);
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Expired_link_is_gone_and_records_nothing()
    {
        var expiry = _time.GetUtcNow().UtcDateTime.AddHours(1);
        await _service.CreateAsync(new CreateLinkCommand("https://example.com", "promo", expiry), Owner);

        _time.Advance(TimeSpan.FromHours(2));
        var result = await _service.RedirectAsync("promo", AnyClick);

        result.Status.Should().Be(RedirectStatus.Expired);
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_only_works_for_the_owner_and_evicts_the_cache()
    {
        await _service.CreateAsync(new CreateLinkCommand("https://example.com", "mine", null), Owner);

        (await _service.DeleteAsync("mine", OtherOwner)).Should().BeFalse();
        _cache.Entries.Should().ContainKey("mine");

        (await _service.DeleteAsync("mine", Owner)).Should().BeTrue();
        _cache.Entries.Should().NotContainKey("mine");
        (await _service.RedirectAsync("mine", AnyClick)).Status.Should().Be(RedirectStatus.NotFound);
    }

    [Fact]
    public async Task Analytics_are_scoped_to_the_owner_and_window()
    {
        var link = (await _service.CreateAsync(new CreateLinkCommand("https://example.com", "stats", null), Owner)).Value!;
        var now = _time.GetUtcNow().UtcDateTime;
        _clicks.Add(link.Id, now.AddHours(-1), "x.com");
        _clicks.Add(link.Id, now.AddDays(-2), null);
        _clicks.Add(link.Id, now.AddDays(-40), "old.com");

        var mine = await _service.GetAnalyticsAsync("stats", Owner, days: 7);
        var theirs = await _service.GetAnalyticsAsync("stats", OtherOwner, days: 7);
        var invalid = await _service.GetAnalyticsAsync("stats", Owner, days: 0);

        mine.Value!.TotalClicks.Should().Be(2);
        mine.Value.Daily.Should().HaveCount(7);
        mine.Value.To.Should().Be(new DateOnly(2026, 12, 18));
        theirs.Error.Should().Be(ErrorKind.NotFound);
        invalid.Error.Should().Be(ErrorKind.Validation);
    }

    [Fact]
    public async Task List_returns_only_the_callers_links()
    {
        await _service.CreateAsync(new CreateLinkCommand("https://a.com", "aaa", null), Owner);
        await _service.CreateAsync(new CreateLinkCommand("https://b.com", "bbb", null), OtherOwner);

        var list = await _service.ListAsync(Owner, 50);

        list.Select(s => s.Link.Code).Should().Equal("aaa");
    }

    // ---- fakes -------------------------------------------------------------------------------

    private sealed class FakeLinkRepository : ILinkRepository
    {
        private readonly List<Link> _items = [];
        private long _nextId = 1;
        public int FindCalls { get; private set; }
        public int Count => _items.Count;

        public Task<Link?> FindByCodeAsync(string code, CancellationToken cancellationToken)
        {
            FindCalls++;
            return Task.FromResult(_items.FirstOrDefault(l => l.Code == code));
        }

        public Task<bool> TryAddAsync(Link link, CancellationToken cancellationToken)
        {
            if (_items.Any(l => l.Code == link.Code))
            {
                return Task.FromResult(false);
            }

            link.Id = _nextId++;
            _items.Add(link);
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<LinkSummary>> ListAsync(long apiKeyId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LinkSummary>>(
                _items.Where(l => l.ApiKeyId == apiKeyId).Take(limit).Select(l => new LinkSummary(l, 0)).ToList());

        public Task DeleteAsync(Link link, CancellationToken cancellationToken)
        {
            _items.RemoveAll(l => l.Id == link.Id);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeClickRepository : IClickRepository
    {
        private readonly List<Click> _items = [];

        public void Add(long linkId, DateTime at, string? referrer) =>
            _items.Add(new Click { LinkId = linkId, OccurredAtUtc = at, Referrer = referrer, Country = "US" });

        public Task AddRangeAsync(IReadOnlyCollection<Click> clicks, CancellationToken cancellationToken)
        {
            _items.AddRange(clicks);
            return Task.CompletedTask;
        }

        public Task<int> CountAsync(long linkId, CancellationToken cancellationToken) =>
            Task.FromResult(_items.Count(c => c.LinkId == linkId));

        public Task<IReadOnlyList<ClickSnapshot>> GetSnapshotsAsync(
            long linkId, DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClickSnapshot>>(_items
                .Where(c => c.LinkId == linkId && c.OccurredAtUtc >= fromUtc && c.OccurredAtUtc < toUtcExclusive)
                .Select(c => new ClickSnapshot(c.OccurredAtUtc, c.Referrer, c.Device, c.Country))
                .ToList());
    }

    private sealed class QueueCodes : IShortCodeGenerator
    {
        private readonly Queue<string> _codes = new();
        public int Calls { get; private set; }
        public void Enqueue(params string[] codes) => Array.ForEach(codes, _codes.Enqueue);

        public string Generate()
        {
            Calls++;
            return _codes.Dequeue();
        }
    }

    private sealed class FakeCache : ILinkCache
    {
        public Dictionary<string, CachedLink> Entries { get; } = [];

        public bool TryGet(string code, out CachedLink? link) => Entries.TryGetValue(code, out link);
        public void Set(CachedLink link) => Entries[link.Code] = link;
        public void Remove(string code) => Entries.Remove(code);
    }

    private sealed class RecordingQueue : IClickQueue
    {
        public List<RawClick> Items { get; } = [];

        public bool TryEnqueue(RawClick click)
        {
            Items.Add(click);
            return true;
        }
    }
}

public sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

public class InfrastructureRuntimeTests
{
    [Fact]
    public void Memory_cache_round_trips_and_evicts()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions { SizeLimit = 10 });
        var cache = new MemoryLinkCache(memory, new LinkOptions());
        var link = new CachedLink(7, "abc", "https://example.com/", null);

        cache.Set(link);
        cache.TryGet("abc", out var hit).Should().BeTrue();
        hit.Should().Be(link);

        cache.Remove("abc");
        cache.TryGet("abc", out _).Should().BeFalse();
    }

    [Fact]
    public void Click_queue_rejects_instead_of_blocking_when_full()
    {
        var queue = new ChannelClickQueue(capacity: 2);
        var click = new RawClick(1, DateTime.UtcNow, new ClickInfo(null, null, null, null));

        queue.TryEnqueue(click).Should().BeTrue();
        queue.TryEnqueue(click).Should().BeTrue();
        queue.TryEnqueue(click).Should().BeFalse();
        queue.DroppedCount.Should().Be(1);

        queue.Reader.TryRead(out _).Should().BeTrue();
        queue.TryEnqueue(click).Should().BeTrue();
    }

    [Fact]
    public void Api_keys_are_hashed_deterministically_and_generated_randomly()
    {
        var key = ApiKeyHasher.Generate();

        key.Should().StartWith(ApiKeyHasher.KeyPrefix).And.HaveLength(3 + 33);
        ApiKeyHasher.Generate().Should().NotBe(key);
        ApiKeyHasher.Hash(key).Should().HaveLength(64).And.Be(ApiKeyHasher.Hash(key));
        ApiKeyHasher.Hash("abc").Should().Be("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }
}
