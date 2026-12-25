/*
 * Module Name
 *
 *      ExportCosmosReading.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 9
 *
 * Abstract
 *
 *      Paged reads of one Cosmos container for the export, paced to the RU/s
 *      cap, waiting out a 429. The SDK sits behind a seam so this is tested
 *      with a fake and a fake clock.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

internal sealed record ExportPage(
    HttpStatusCode Status,
    IReadOnlyList<JsonObject> Documents,
    string? Continuation,
    double RequestCharge,
    TimeSpan? RetryAfter
);

internal sealed record ExportCountAnswer(
    HttpStatusCode Status,
    int Count,
    double RequestCharge,
    TimeSpan? RetryAfter
);

// One container; the partition (the vessel) is chosen per call.
internal interface IExportCosmosContainer
{
    Task<ExportPage> ReadPageAsync(
        string vesselId,
        string? continuation,
        CancellationToken cancellationToken
    );

    Task<ExportCountAnswer> CountAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

// Spends request units at the cap: after each request it waits until the
// units it cost are paid for. One instance is shared by every container.
internal sealed class RequestUnitPacer(
    TimeProvider clock,
    double unitsPerSecond = ExportOptions.MaxRequestUnitsPerSecond
)
{
    private DateTimeOffset _paidUntil = DateTimeOffset.MinValue;

    public async Task AfterRequestAsync(
        double requestCharge,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset start = _paidUntil > now ? _paidUntil : now;
        _paidUntil =
            start + TimeSpan.FromSeconds(requestCharge / unitsPerSecond);
        TimeSpan wait = _paidUntil - now;
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, clock, cancellationToken);
        }
    }
}

internal sealed class CosmosExportDocumentSource(
    string containerName,
    IExportCosmosContainer container,
    RequestUnitPacer pacer,
    TimeProvider clock
) : IExportDocumentSource
{
    // Waits in a row on 429 before the export gives up and says so.
    internal const int MaxThrottleWaits = 20;

    internal static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(
        1
    );

    public string ContainerName => containerName;

    public async Task<int> CountAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        for (int waitIdx = 0; ; waitIdx++)
        {
            ExportCountAnswer answer = await container.CountAsync(
                vesselId,
                cancellationToken
            );
            if (answer.Status == HttpStatusCode.OK)
            {
                await pacer.AfterRequestAsync(
                    answer.RequestCharge,
                    cancellationToken
                );
                return answer.Count;
            }

            await WaitOrFailAsync(
                answer.Status,
                answer.RetryAfter,
                waitIdx,
                cancellationToken
            );
        }
    }

    public async IAsyncEnumerable<ExportDocument> ReadAsync(
        string vesselId,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        string? continuation = null;
        do
        {
            ExportPage page = await ReadPageAsync(
                vesselId,
                continuation,
                cancellationToken
            );
            foreach (JsonObject document in page.Documents)
            {
                yield return ExportDocuments.From(document);
            }

            await pacer.AfterRequestAsync(
                page.RequestCharge,
                cancellationToken
            );
            continuation = page.Continuation;
        } while (continuation is not null);
    }

    private async Task<ExportPage> ReadPageAsync(
        string vesselId,
        string? continuation,
        CancellationToken cancellationToken
    )
    {
        for (int waitIdx = 0; ; waitIdx++)
        {
            ExportPage page = await container.ReadPageAsync(
                vesselId,
                continuation,
                cancellationToken
            );
            if (page.Status == HttpStatusCode.OK)
            {
                return page;
            }

            await WaitOrFailAsync(
                page.Status,
                page.RetryAfter,
                waitIdx,
                cancellationToken
            );
        }
    }

    // Only 429 is waited out; any other answer is a failure, never skipped.
    private async Task WaitOrFailAsync(
        HttpStatusCode status,
        TimeSpan? retryAfter,
        int waitIdx,
        CancellationToken cancellationToken
    )
    {
        if (status != HttpStatusCode.TooManyRequests)
        {
            throw new InvalidOperationException(
                $"Cosmos answered {(int)status} {status} reading the {containerName} container."
            );
        }

        if (waitIdx >= MaxThrottleWaits)
        {
            throw new InvalidOperationException(
                $"Cosmos kept answering 429 reading the {containerName} container ({MaxThrottleWaits} waits); the export stopped."
            );
        }

        await Task.Delay(
            retryAfter ?? DefaultRetryAfter,
            clock,
            cancellationToken
        );
    }
}
