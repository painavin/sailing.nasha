/*
 * Module Name
 *
 *      LazyExportBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      An IExportBlobs that resolves the real store on first use.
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
using Microsoft.Extensions.DependencyInjection;

namespace NashaLib.Export;

internal sealed class LazyExportBlobs(IServiceProvider provider) : IExportBlobs
{
    private readonly Lazy<IExportBlobs> _blobs = new(
        provider.GetRequiredService<IExportBlobs>
    );

    public IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        CancellationToken cancellationToken
    ) => _blobs.Value.ListAsync(container, cancellationToken);

    public Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    ) => _blobs.Value.OpenReadAsync(blob, cancellationToken);

    public Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    ) => _blobs.Value.FindAsync(container, name, cancellationToken);

    public Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    ) => _blobs.Value.UploadAsync(blob, content, cancellationToken);

    public Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    ) => _blobs.Value.HashAsync(blob, cancellationToken);
}
