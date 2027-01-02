/*
 * Module Name
 *
 *      ArchiveCensus.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.2
 *
 * Abstract
 *
 *      The census line printed by export and verify.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace NashaLib.Export;

internal static class ArchiveCensus
{
    // The total, then one line per document type, counts aligned.
    public static async Task WriteAsync(
        TextWriter output,
        string container,
        int count,
        IReadOnlyDictionary<string, int> types
    )
    {
        await output.WriteLineAsync($"  {container}: {count} documents");
        int width = types.Count == 0 ? 0 : types.Keys.Max(key => key.Length);
        foreach (
            KeyValuePair<string, int> pair in types.OrderBy(
                pair => pair.Key,
                StringComparer.Ordinal
            )
        )
        {
            await output.WriteLineAsync(
                $"    {pair.Key.PadRight(width)}  {pair.Value, 6}"
            );
        }
    }
}
