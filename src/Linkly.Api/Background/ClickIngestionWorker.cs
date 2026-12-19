using Linkly.Core.Abstractions;
using Linkly.Core.Clicks;
using Linkly.Infrastructure.Runtime;

namespace Linkly.Api.Background;

/// <summary>
/// Single reader of the click channel. Drains clicks in batches and writes them with one
/// SaveChanges per batch. On shutdown it flushes whatever is still queued.
/// </summary>
public sealed class ClickIngestionWorker(
    ChannelClickQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<ClickIngestionWorker> logger) : BackgroundService
{
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<RawClick>(BatchSize);
        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                while (batch.Count < BatchSize && queue.Reader.TryRead(out var click))
                {
                    batch.Add(click);
                }

                await FlushAsync(batch);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: fall through and drain.
        }

        while (queue.Reader.TryRead(out var click))
        {
            batch.Add(click);
            if (batch.Count >= BatchSize)
            {
                await FlushAsync(batch);
            }
        }

        await FlushAsync(batch);
    }

    private async Task FlushAsync(List<RawClick> batch)
    {
        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var factory = scope.ServiceProvider.GetRequiredService<ClickFactory>();
            var repository = scope.ServiceProvider.GetRequiredService<IClickRepository>();
            await repository.AddRangeAsync(batch.Select(factory.Create).ToList(), CancellationToken.None);
        }
#pragma warning disable CA1031 // A failed batch must never kill the worker.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Failed to persist a batch of {Count} clicks", batch.Count);
        }
        finally
        {
            batch.Clear();
        }
    }
}
