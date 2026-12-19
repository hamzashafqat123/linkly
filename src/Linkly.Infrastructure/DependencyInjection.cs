using Linkly.Core.Abstractions;
using Linkly.Infrastructure.Data;
using Linkly.Infrastructure.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Linkly.Infrastructure;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>"Sqlite" (default) or "Postgres".</summary>
    public string Provider { get; set; } = "Sqlite";

    public string ConnectionString { get; set; } = "Data Source=linkly.db";

    /// <summary>Apply pending EF Core migrations when the app starts.</summary>
    public bool MigrateOnStartup { get; set; } = true;

    public bool IsPostgres => Provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase)
                              || Provider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase);
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers EF Core, repositories, cache and click queue. Database settings are read from
    /// <see cref="DatabaseOptions"/> when the first context is created, not at registration time.
    /// </summary>
    public static IServiceCollection AddLinklyInfrastructure(this IServiceCollection services)
    {
        services.AddDbContext<SqliteLinklyDbContext>((sp, o) =>
            o.UseSqlite(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));
        services.AddDbContext<PostgresLinklyDbContext>((sp, o) =>
            o.UseNpgsql(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));

        services.AddScoped<LinklyDbContext>(sp =>
            sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.IsPostgres
                ? sp.GetRequiredService<PostgresLinklyDbContext>()
                : sp.GetRequiredService<SqliteLinklyDbContext>());

        services.AddScoped<ILinkRepository, EfLinkRepository>();
        services.AddScoped<IClickRepository, EfClickRepository>();
        services.AddScoped<IApiKeyRepository, EfApiKeyRepository>();

        services.AddMemoryCache(o => o.SizeLimit = 100_000);
        services.AddSingleton<ILinkCache, MemoryLinkCache>();
        services.AddSingleton<ChannelClickQueue>(_ => new ChannelClickQueue());
        services.AddSingleton<IClickQueue>(sp => sp.GetRequiredService<ChannelClickQueue>());
        services.AddSingleton<IGeoLocator, HeaderGeoLocator>();

        return services;
    }
}
