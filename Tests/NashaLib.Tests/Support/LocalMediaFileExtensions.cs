/*
 * Module Name
 *
 *      LocalMediaFileExtensions.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Reads a Local media answer's stream whole, for the facts that compare
 *      its bytes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.IO;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tests;

internal static class LocalMediaFileExtensions
{
    public static async Task<byte[]> BytesAsync(this LocalMediaFile file)
    {
        await using Stream content = file.Content;
        using MemoryStream all = new();
        await content.CopyToAsync(all);
        return all.ToArray();
    }
}
