# Linkly

A URL shortener API with click analytics, built with ASP.NET Core 8.

[![CI](https://github.com/hamzashafqat123/linkly/actions/workflows/ci.yml/badge.svg)](https://github.com/hamzashafqat123/linkly/actions/workflows/ci.yml) [![License: MIT](https://img.shields.io/badge/License-MIT-0e4f4a.svg)](LICENSE)

![Linkly demo page](docs/screenshot.png)

Author: Hamza Shafqat · https://hamza-shafqat.pages.dev

## What it does

- Creates short links with a random base62 code or a custom alias, plus an optional expiry date.
- Redirects `/{code}` with a 302 and records the click in the background, so the redirect does not wait on the database.
- Reports analytics per link: clicks per day, top referrers, device type (from the User-Agent) and country.
- Protects the management endpoints with API keys (`X-Api-Key`). Each key only sees its own links.
- Ships with a one-page demo UI, Swagger docs, a health check and seeded demo data.

## Why it's interesting

- **The redirect path stays fast.** It checks an `IMemoryCache` lookup first and only goes to the database on a miss. The click goes onto a bounded `System.Threading.Channels` queue with `TryWrite`, which never blocks. A `BackgroundService` reads that queue and saves clicks in batches with one `SaveChanges` per batch. If the queue is full, the click is dropped and counted rather than slowing visitors down.
- **SSRF-style URL safety.** Only absolute `http`/`https` URLs are accepted. The validator blocks localhost and internal host names (`.local`, `.internal`, single-label names), embedded credentials, and private, loopback, link-local, CGNAT, multicast and IPv4-mapped IPv6 addresses. That includes encodings such as `http://2130706433/` and `http://0x7f000001/`, which both mean 127.0.0.1, and the cloud metadata address `169.254.169.254`.
- **Collision-safe short codes.** A code is a random 64-bit value from `RandomNumberGenerator`, reduced modulo 62^7 and base62-encoded. The unique index in the database is the source of truth. When an insert collides, the service retries with a fresh code (up to 5 times), and this also covers two requests racing for the same code.
- **API keys are never stored in plain text.** The app stores the SHA-256 hash of each key and looks keys up by that hash. Keys are high-entropy random strings, so a fast hash is the right choice here. A slow password hash would add latency without adding security.
- **One model, two databases.** SQLite is the default for local runs and tests. PostgreSQL (Npgsql) is a config switch used by docker-compose. Each provider has a small `DbContext` subclass with its own EF Core migration history, because the two generate different DDL.

## Architecture

```mermaid
flowchart LR
    Client[Browser / API client] -->|GET /code| Redirect[Redirect endpoint]
    Client -->|X-Api-Key| Mgmt[/api/links endpoints/]
    Redirect --> Service[LinkService]
    Mgmt --> Auth[ApiKey auth + rate limiter] --> Service
    Service --> Cache[(ILinkCache<br/>IMemoryCache)]
    Service --> Repo[EF Core repositories]
    Service -->|TryEnqueue| Queue[[Channel click queue]]
    Queue --> Worker[ClickIngestionWorker<br/>BackgroundService]
    Worker -->|batched inserts| Repo
    Repo --> DB[(SQLite or PostgreSQL)]
```

- **Linkly.Core** holds the domain, the application service (`LinkService`) and pure logic: base62 codes, URL and alias validation, User-Agent and referrer parsing, and analytics aggregation. It has no package or framework references. Ports such as `ILinkRepository`, `ILinkCache`, `IClickQueue` and `IGeoLocator` are interfaces defined here.
- **Linkly.Infrastructure** implements those ports: EF Core context, repositories and migrations, the memory cache, the channel queue, a header-based geo lookup, and the demo seeder.
- **Linkly.Api** is the ASP.NET Core host: minimal API endpoints, API-key authentication, rate limiting, ProblemDetails errors, Swagger, health checks, the background worker and the static demo page.

Errors use RFC 7807/9457 `application/problem+json` throughout: validation errors (400), missing or invalid key (401), not found (404), alias taken (409), expired link (410) and rate limited (429, with `Retry-After`).

## Tech stack

.NET 8, ASP.NET Core minimal APIs, EF Core 8 (SQLite and Npgsql), built-in rate limiter (`Microsoft.AspNetCore.RateLimiting`), `IMemoryCache`, `System.Threading.Channels`, Swashbuckle (Swagger UI), xUnit, FluentAssertions, `WebApplicationFactory`, Chart.js (CDN, demo page only), Docker, GitHub Actions.

## API overview

| Method | Path | Purpose |
| --- | --- | --- |
| `POST` | `/api/links` | Create a short link (`url`, optional `alias`, optional `expiresAt`). Rate limited per key. |
| `GET` | `/api/links?limit=50` | List your links, newest first, with total click counts. |
| `GET` | `/api/links/{code}` | Get one of your links. |
| `DELETE` | `/api/links/{code}` | Delete a link and its clicks (also evicts it from the cache). |
| `GET` | `/api/links/{code}/analytics?days=30` | Clicks per day, top referrers, devices and countries. |
| `GET` | `/{code}` | 302 redirect to the target. 404 if unknown, 410 if expired. Rate limited per IP. |
| `GET` | `/health` | Health check (includes the database). |
| `GET` | `/swagger` | Swagger UI. The OpenAPI document is at `/swagger/v1/swagger.json`. |

All `/api/links` endpoints need the `X-Api-Key` header. Country comes from an `X-Country` header (for example, a CDN's country header forwarded by a proxy). This sits behind `IGeoLocator`, so a GeoIP database can replace it later.

Example:

```powershell
$h = @{ "X-Api-Key" = "lk_demo_portfolio_key_2026" }
Invoke-RestMethod http://localhost:8201/api/links -Method Post -Headers $h -ContentType "application/json" `
  -Body '{"url":"https://example.com/a/long/path","alias":"hello"}'
Invoke-RestMethod "http://localhost:8201/api/links/hello/analytics?days=7" -Headers $h
```

## Run locally

Requires the .NET 8 SDK. No database server is needed: the app creates `linkly.db` (SQLite) on first run.

```powershell
cd linkly
dotnet run --project src/Linkly.Api
```

- Demo page: http://localhost:8201/
- Swagger UI: http://localhost:8201/swagger
- Health: http://localhost:8201/health

In Development, the app applies migrations and seeds demo data on first run: five links with about 30 days of clicks. The demo API key is `lk_demo_portfolio_key_2026` (set in `src/Linkly.Api/appsettings.Development.json`), and the demo page fills it in automatically. It is for local demos only. Production settings have seeding and key exposure turned off.

Useful commands:

```powershell
# Seed demo data on demand (only inserts links if the database has none)
dotnet run --project src/Linkly.Api -- seed

# Create a real API key; it is printed once and only its hash is stored
dotnet run --project src/Linkly.Api -- create-key my-app
```

## Run tests

```powershell
dotnet test
```

154 tests, all offline:

- **Linkly.Tests (137 unit tests):** base62 encoding and the code generator, URL safety (including private, reserved and encoded IP addresses), alias rules, User-Agent and referrer parsing, analytics aggregation, `LinkService` with in-memory fakes (collision retry, cache use, expiry, ownership), the memory cache, queue back-pressure and API key hashing.
- **Linkly.IntegrationTests (17 tests):** run the real app through `WebApplicationFactory` against a temporary SQLite file. They cover create, validation, 409 on a duplicate alias, the 302, 404 and 410 redirects, background click recording appearing in analytics, auth, per-key isolation, cache eviction on delete, the per-key rate limit (429 with `Retry-After`), Swagger, health and the demo page.

Lint (same check as CI): `dotnet format --verify-no-changes`

## Run with Docker

```powershell
Copy-Item .env.example .env   # then edit the values
docker compose up --build
```

This starts PostgreSQL 16 and the API on http://localhost:8201. The app runs with `Database__Provider=Postgres` and applies the PostgreSQL migrations on startup.

## Project structure

```
linkly/
├─ src/
│  ├─ Linkly.Core/            Domain, LinkService, validation, base62, analytics (no dependencies)
│  ├─ Linkly.Infrastructure/  EF Core context, repositories, migrations (Sqlite/ and Postgres/),
│  │                          memory cache, channel queue, geo stub, demo seeder
│  └─ Linkly.Api/             Program.cs, endpoints, API-key auth, rate limiting,
│                             background worker, wwwroot/index.html (demo page)
├─ tests/
│  ├─ Linkly.Tests/             Unit tests
│  └─ Linkly.IntegrationTests/  WebApplicationFactory tests
├─ .config/dotnet-tools.json  Local dotnet-ef tool (dotnet tool restore)
├─ .github/workflows/ci.yml   Restore, format check, build, test, Docker build
├─ Dockerfile, docker-compose.yml, .env.example
└─ Linkly.sln
```

To add a migration after changing the model, run the command once per provider:

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project src/Linkly.Infrastructure --startup-project src/Linkly.Infrastructure --context SqliteLinklyDbContext --output-dir Migrations/Sqlite
dotnet ef migrations add <Name> --project src/Linkly.Infrastructure --startup-project src/Linkly.Infrastructure --context PostgresLinklyDbContext --output-dir Migrations/Postgres
```

## What I'd add next

- A Redis `ILinkCache` and a shared rate-limit store, so several API instances can run behind a load balancer.
- Daily click rollup tables. Analytics currently reads raw click rows for the window, which is fine at portfolio scale but not for very popular links.
- A real GeoIP lookup (for example a MaxMind database) behind `IGeoLocator`, plus bot filtering in the analytics totals.
- DNS resolution at creation time, to catch public names that resolve to private addresses, and checks against a malware or phishing URL list.
- Key management endpoints (rotate and revoke) and per-key scopes.

## License

MIT, see [LICENSE](LICENSE).
