using Linkly.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Linkly.Infrastructure.Data;

/// <summary>
/// Shared model. Each database provider has its own small subclass so it can keep its own
/// migration history (SQLite and PostgreSQL generate different DDL).
/// </summary>
public abstract class LinklyDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Link> Links => Set<Link>();
    public DbSet<Click> Clicks => Set<Click>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApiKey>(e =>
        {
            e.ToTable("api_keys");
            e.HasKey(k => k.Id);
            e.Property(k => k.Name).HasMaxLength(100).IsRequired();
            e.Property(k => k.KeyHash).HasMaxLength(64).IsRequired();
            e.Property(k => k.Prefix).HasMaxLength(12).IsRequired();
            e.HasIndex(k => k.KeyHash).IsUnique();
        });

        modelBuilder.Entity<Link>(e =>
        {
            e.ToTable("links");
            e.HasKey(l => l.Id);
            e.Property(l => l.Code).HasMaxLength(32).IsRequired();
            e.Property(l => l.TargetUrl).HasMaxLength(2048).IsRequired();
            e.HasIndex(l => l.Code).IsUnique();
            e.HasIndex(l => new { l.ApiKeyId, l.CreatedAtUtc });
            e.HasOne<ApiKey>().WithMany().HasForeignKey(l => l.ApiKeyId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Click>(e =>
        {
            e.ToTable("clicks");
            e.HasKey(c => c.Id);
            e.Property(c => c.Referrer).HasMaxLength(255);
            e.Property(c => c.Country).HasMaxLength(16).IsRequired();
            e.Property(c => c.Device).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(c => new { c.LinkId, c.OccurredAtUtc });
            e.HasOne<Link>().WithMany().HasForeignKey(c => c.LinkId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed class SqliteLinklyDbContext(DbContextOptions<SqliteLinklyDbContext> options) : LinklyDbContext(options);

public sealed class PostgresLinklyDbContext(DbContextOptions<PostgresLinklyDbContext> options) : LinklyDbContext(options);

/// <summary>Used only by `dotnet ef` to generate SQLite migrations.</summary>
public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteLinklyDbContext>
{
    public SqliteLinklyDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteLinklyDbContext>().UseSqlite("Data Source=design.db").Options);
}

/// <summary>Used only by `dotnet ef` to generate PostgreSQL migrations (no server needed).</summary>
public sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<PostgresLinklyDbContext>
{
    public PostgresLinklyDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresLinklyDbContext>()
            .UseNpgsql("Host=localhost;Database=linkly;Username=linkly;Password=design").Options);
}
