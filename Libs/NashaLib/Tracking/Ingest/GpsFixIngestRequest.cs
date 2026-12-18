/*
 * Module Name
 *
 *      GpsFixIngestRequest.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      One batch handed to the ingest core by any door: the check-in endpoint,
 *      the poller, the simulator or an import.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Tracking;

// What the door received, kept as it came; the ingest core compresses it and
// names it by its hash.
public sealed record RawPayload(
    ReadOnlyMemory<byte> Content,
    string ContentType
)
{
    // A short original name such as `export.kml`, used only for the extension.
    public string? FileName { get; init; }

    public static async Task<RawPayload> ReadAsync(
        Stream stream,
        string contentType,
        string? fileName,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(stream);

        using MemoryStream buffer = new();
        await stream.CopyToAsync(buffer, cancellationToken);
        return new RawPayload(buffer.ToArray(), contentType)
        {
            FileName = fileName,
        };
    }
}

public sealed class GpsFixIngestRequest(
    SourceDescriptor source,
    IReadOnlyList<GpsFix> gpsFixes,
    string requestedBy
)
{
    public SourceDescriptor Source { get; } =
        source ?? throw new ArgumentNullException(nameof(source));

    public IReadOnlyList<GpsFix> GpsFixes { get; } =
        gpsFixes ?? throw new ArgumentNullException(nameof(gpsFixes));

    // Who asked, for the audit entry: `cli`, `checkin`, `poller:inreach-1`.
    // Never a person's name or email.
    public string RequestedBy { get; } =
        requestedBy ?? throw new ArgumentNullException(nameof(requestedBy));

    public RawPayload? RawPayload { get; init; }

    // Runs validation and the stored-GPS-fix read only; writes nothing, not
    // even the raw payload.
    public bool DryRun { get; init; }

    // GPS fixes before this are left out and counted (an import's --since);
    // null keeps everything.
    public DateTimeOffset? NotBefore { get; init; }
}
