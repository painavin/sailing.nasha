/*
 * Module Name
 *
 *      FixIngestRequest.cs
 *
 * Abstract
 *
 *      One batch handed to the ingest core by any door: the check-in endpoint, the poller, the simulator or an
 *      import (decision #84).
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

using NashaLib.Domain.Tracking;

namespace NashaLib.Tracking;

// What the door received, kept as it came; the ingest core compresses it and names it by its hash.
public sealed record RawPayload(ReadOnlyMemory<byte> Content, string ContentType)
{
    // A short original name such as `export.kml`, used only for the extension.
    public string? FileName { get; init; }

    public static async Task<RawPayload> ReadAsync(Stream stream, string contentType, string? fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return new RawPayload(buffer.ToArray(), contentType) { FileName = fileName };
    }
}

public sealed class FixIngestRequest(SourceDescriptor source, IReadOnlyList<PositionFix> fixes, string requestedBy)
{
    public SourceDescriptor Source { get; } = source ?? throw new ArgumentNullException(nameof(source));

    public IReadOnlyList<PositionFix> Fixes { get; } = fixes ?? throw new ArgumentNullException(nameof(fixes));

    // Who asked, for the audit entry: `cli`, `checkin`, `poller:inreach-1`. Never a person's name or email.
    public string RequestedBy { get; } = requestedBy ?? throw new ArgumentNullException(nameof(requestedBy));

    public RawPayload? RawPayload { get; init; }

    // Runs validation and the stored-fix read only; writes nothing, not even the raw payload.
    public bool DryRun { get; init; }

    // Fixes before this are left out and counted (an import's --since); null keeps everything.
    public DateTimeOffset? NotBefore { get; init; }
}
