using System.Text.Json.Serialization;
using Linkly.Api;
using Linkly.Api.Auth;
using Linkly.Api.Background;
using Linkly.Api.Endpoints;
using Linkly.Core.Clicks;
using Linkly.Core.Services;
using Linkly.Core.ShortCodes;
using Linkly.Infrastructure;
using Linkly.Infrastructure.Data;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using LinkOptions = Linkly.Core.LinkOptions;

// Optional one-shot commands: `seed` and `create-key <name>`. Everything else starts the web app.
var command = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null;
var hostArgs = command is null ? args : args[1..];

var builder = WebApplication.CreateBuilder(hostArgs);
var services = builder.Services;
var config = builder.Configuration;

services.Configure<DatabaseOptions>(config.GetSection(DatabaseOptions.SectionName));
services.Configure<LinkOptions>(config.GetSection(LinkOptions.SectionName));
services.Configure<RateLimitSettings>(config.GetSection(RateLimitSettings.SectionName));
services.Configure<SeedSettings>(config.GetSection(SeedSettings.SectionName));
services.AddSingleton(sp => sp.GetRequiredService<IOptions<LinkOptions>>().Value);

// Core
services.AddSingleton(TimeProvider.System);
services.AddSingleton<IRandomSource, CryptoRandomSource>();
services.AddSingleton<IShortCodeGenerator, ShortCodeGenerator>();
services.AddSingleton<ClickFactory>();
services.AddScoped<LinkService>();

// Infrastructure + background click writer
services.AddLinklyInfrastructure();
services.AddHostedService<ClickIngestionWorker>();

// HTTP concerns
services.AddProblemDetails();
services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddApiKeyAuthentication();
services.AddLinklyRateLimiting();
services.AddHealthChecks().AddDbContextCheck<LinklyDbContext>("database");
services.AddEndpointsApiExplorer();
services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Linkly API",
        Version = "v1",
        Description = "URL shortener with click analytics. Management endpoints need an X-Api-Key header.",
    });
    var scheme = new OpenApiSecurityScheme
    {
        Name = ApiKeyAuthenticationHandler.HeaderName,
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Description = "API key for /api/links endpoints.",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = ApiKeyAuthenticationHandler.SchemeName },
    };
    o.AddSecurityDefinition(ApiKeyAuthenticationHandler.SchemeName, scheme);
    o.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = [] });
});

var app = builder.Build();

if (command is not null)
{
    return await Commands.RunAsync(app, command, hostArgs);
}

await Startup.InitializeDatabaseAsync(app.Services, app.Logger);

app.UseExceptionHandler();
app.UseStatusCodePages();

// Static files and Swagger run before routing so the catch-all /{code} route never shadows them.
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI(o =>
{
    o.SwaggerEndpoint("/swagger/v1/swagger.json", "Linkly API v1");
    o.DocumentTitle = "Linkly API";
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health");
app.MapLinkEndpoints();
app.MapDemoEndpoints();
app.MapRedirectEndpoint();

await app.RunAsync();
return 0;

/// <summary>Exposed for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
