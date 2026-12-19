using Linkly.Core.Abstractions;
using Linkly.Core.Analytics;
using Linkly.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Linkly.Infrastructure.Data;

public sealed class EfLinkRepository(LinklyDbContext db) : ILinkRepository
{
    public Task<Link?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
        db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.Code == code, cancellationToken);

    public async Task<bool> TryAddAsync(Link link, CancellationToken cancellationToken)
    {
        db.Links.Add(link);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Unique index on Code is the source of truth (it also covers concurrent inserts).
            db.Entry(link).State = EntityState.Detached;
            if (await db.Links.AnyAsync(l => l.Code == link.Code, cancellationToken))
            {
                return false;
            }

            throw;
        }
    }

    public async Task<IReadOnlyList<LinkSummary>> ListAsync(long apiKeyId, int limit, CancellationToken cancellationToken)
    {
        var rows = await db.Links
            .AsNoTracking()
            .Where(l => l.ApiKeyId == apiKeyId)
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.Id)
            .Take(limit)
            .Select(l => new { Link = l, Clicks = db.Clicks.Count(c => c.LinkId == l.Id) })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new LinkSummary(r.Link, r.Clicks)).ToList();
    }

    public async Task DeleteAsync(Link link, CancellationToken cancellationToken) =>
        await db.Links.Where(l => l.Id == link.Id).ExecuteDeleteAsync(cancellationToken);
}

public sealed class EfClickRepository(LinklyDbContext db) : IClickRepository
{
    public async Task AddRangeAsync(IReadOnlyCollection<Click> clicks, CancellationToken cancellationToken)
    {
        if (clicks.Count == 0)
        {
            return;
        }

        // A link can be deleted between the redirect and the batch write; drop those clicks.
        var linkIds = clicks.Select(c => c.LinkId).Distinct().ToList();
        var existing = (await db.Links.Where(l => linkIds.Contains(l.Id)).Select(l => l.Id).ToListAsync(cancellationToken))
            .ToHashSet();

        db.Clicks.AddRange(clicks.Where(c => existing.Contains(c.LinkId)));
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    public Task<int> CountAsync(long linkId, CancellationToken cancellationToken) =>
        db.Clicks.CountAsync(c => c.LinkId == linkId, cancellationToken);

    public async Task<IReadOnlyList<ClickSnapshot>> GetSnapshotsAsync(
        long linkId, DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken) =>
        await db.Clicks
            .AsNoTracking()
            .Where(c => c.LinkId == linkId && c.OccurredAtUtc >= fromUtc && c.OccurredAtUtc < toUtcExclusive)
            .Select(c => new ClickSnapshot(c.OccurredAtUtc, c.Referrer, c.Device, c.Country))
            .ToListAsync(cancellationToken);
}

public sealed class EfApiKeyRepository(LinklyDbContext db) : IApiKeyRepository
{
    public Task<ApiKey?> FindByHashAsync(string keyHash, CancellationToken cancellationToken) =>
        db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(k => k.KeyHash == keyHash, cancellationToken);

    public async Task AddAsync(ApiKey apiKey, CancellationToken cancellationToken)
    {
        db.ApiKeys.Add(apiKey);
        await db.SaveChangesAsync(cancellationToken);
    }
}
