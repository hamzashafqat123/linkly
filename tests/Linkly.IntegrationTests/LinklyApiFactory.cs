using Linkly.Core.ApiKeys;
using Linkly.Core.Domain;
using Linkly.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Linkly.IntegrationTests;

/// <summary>Boots the real app against a throwaway SQLite file with two known API keys.</summary>
public class LinklyApiFactory : WebApplicationFactory<Program>
{
    public const string KeyA = "lk_test_key_alpha";
    public const string KeyB = "lk_test_key_bravo";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"linkly-tests-{Guid.NewGuid():N}.db");

    protected virtual int CreatePerMinute => 1_000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Database:ConnectionString", $"Data Source={_dbPath}");
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Seed:OnStartup", "false");
        builder.UseSetting("RateLimiting:CreatePerMinute", CreatePerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimiting:RedirectPerMinute", "10000");
    }

    public HttpClient CreateClientWithKey(string apiKey)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    public HttpClient CreateAnonymousClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Runs code against the app's database (for arranging state the API cannot create).</summary>
    public async Task WithDbAsync(Func<LinklyDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<LinklyDbContext>());
    }

    public async Task EnsureKeysAsync()
    {
        await WithDbAsync(async db =>
        {
            foreach (var (name, key) in new[] { ("alpha", KeyA), ("bravo", KeyB) })
            {
                var hash = ApiKeyHasher.Hash(key);
                if (!db.ApiKeys.Any(k => k.KeyHash == hash))
                {
                    db.ApiKeys.Add(new ApiKey { Name = name, KeyHash = hash, Prefix = key[..8], CreatedAtUtc = DateTime.UtcNow });
                }
            }

            await db.SaveChangesAsync();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // Best effort: temp files are cleaned up by the OS eventually.
        }
    }
}

/// <summary>Same app with a very low creation limit, used by the rate limit test.</summary>
public sealed class LowRateLimitFactory : LinklyApiFactory
{
    protected override int CreatePerMinute => 2;
}
