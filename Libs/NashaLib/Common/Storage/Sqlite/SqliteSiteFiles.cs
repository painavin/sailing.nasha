/*
 * Module Name
 *
 *      SqliteSiteFiles.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 5
 *
 * Abstract
 *
 *      Local stand-in for the private site container: the public files of
 *      the site pages (Our Story photos and the like) as rows of the blobs
 *      table, in the `site` container under `<folder>/<file>`. Filled by
 *      `import`; NashaWeb serves them at /site-files.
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

namespace NashaLib.Common;

public sealed record LocalSiteFile(
    Stream Content,
    long Length,
    DateTimeOffset UpdatedAt
);

public interface ILocalSiteFiles
{
    // The direct children of the folder, sorted by name; none when there is
    // no such folder.
    Task<IReadOnlyList<string>> ListAsync(
        string folder,
        CancellationToken cancellationToken
    );

    // Null when there is no such file; the caller disposes the stream.
    Task<LocalSiteFile?> OpenAsync(
        string folder,
        string file,
        CancellationToken cancellationToken
    );
}

internal sealed class SqliteSiteFiles(SqliteBlobs blobs) : ILocalSiteFiles
{
    public const string Container = "site";

    public async Task<IReadOnlyList<string>> ListAsync(
        string folder,
        CancellationToken cancellationToken
    )
    {
        string prefix = folder + "/";
        List<string> names = [];
        await foreach (
            SqliteBlobInfo blob in blobs.ListAsync(
                Container,
                prefix,
                cancellationToken
            )
        )
        {
            string child = blob.Name[prefix.Length..];
            if (!child.Contains('/', StringComparison.Ordinal))
            {
                names.Add(child);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    public async Task<LocalSiteFile?> OpenAsync(
        string folder,
        string file,
        CancellationToken cancellationToken
    )
    {
        string name = folder + "/" + file;
        SqliteBlobInfo? info = await blobs.FindAsync(
            Container,
            name,
            cancellationToken
        );
        if (info is null)
        {
            return null;
        }

        Stream? content = await blobs.OpenReadAsync(
            Container,
            name,
            cancellationToken
        );
        return content is null
            ? null
            : new LocalSiteFile(content, content.Length, info.UpdatedAt);
    }
}

// Local with no database: no site files.
internal sealed class EmptySiteFiles : ILocalSiteFiles
{
    public Task<IReadOnlyList<string>> ListAsync(
        string folder,
        CancellationToken cancellationToken
    ) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<LocalSiteFile?> OpenAsync(
        string folder,
        string file,
        CancellationToken cancellationToken
    ) => Task.FromResult<LocalSiteFile?>(null);
}
