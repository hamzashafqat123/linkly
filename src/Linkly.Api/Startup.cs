using Linkly.Core.ApiKeys;
using Linkly.Core.Domain;
using Linkly.Infrastructure;
using Linkly.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Linkly.Api;

internal static class Startup
{
    /// <summary>Applies migrations and (if configured) seeds demo data.</summary>
    public static async Task InitializeDatabaseAsync(IServiceProvider services, ILogger logger, bool forceSeed = false)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<LinklyDbContext>();
        var dbOptions = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var seed = sp.GetRequiredService<IOptions<SeedSettings>>().Value;

        if (dbOptions.MigrateOnStartup || forceSeed)
        {
            await db.Database.MigrateAsync();
        }

        if (!seed.OnStartup && !forceSeed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(seed.DemoApiKey))
        {
            logger.LogWarning("Seeding skipped: Seed:DemoApiKey is not configured");
            return;
        }

        var inserted = await DemoDataSeeder.SeedAsync(db, seed.DemoApiKey, sp.GetRequiredService<TimeProvider>());
        if (inserted)
        {
            logger.LogInformation("Demo data seeded");
        }
        else
        {
            logger.LogInformation("Demo data already present, nothing to seed");
        }
    }
}

internal static class Commands
{
    public static async Task<int> RunAsync(WebApplication app, string command, string[] args)
    {
        switch (command)
        {
            case "seed":
                await Startup.InitializeDatabaseAsync(app.Services, app.Logger, forceSeed: true);
                return 0;

            case "create-key":
                {
                    var name = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "default";
                    await using var scope = app.Services.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<LinklyDbContext>();
                    await db.Database.MigrateAsync();

                    var key = ApiKeyHasher.Generate();
                    db.ApiKeys.Add(new ApiKey
                    {
                        Name = name,
                        KeyHash = ApiKeyHasher.Hash(key),
                        Prefix = ApiKeyHasher.DisplayPrefix(key),
                        CreatedAtUtc = DateTime.UtcNow,
                    });
                    await db.SaveChangesAsync();
                    Console.WriteLine($"Created API key '{name}'. Store it now, it is not shown again:");
                    Console.WriteLine(key);
                    return 0;
                }

            default:
                await Console.Error.WriteLineAsync($"Unknown command '{command}'. Use 'seed' or 'create-key <name>'.");
                return 1;
        }
    }
}
