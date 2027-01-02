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
    public static Task WriteAsync(
        TextWriter output,
        string container,
        int count,
        IReadOnlyDictionary<string, int> types
    ) =>
        output.WriteLineAsync(
            $"  {container}: {count} documents"
                + (
                    types.Count == 0
                        ? string.Empty
                        : " ("
                            + string.Join(
                                ", ",
                                types
                                    .OrderBy(
                                        pair => pair.Key,
                                        StringComparer.Ordinal
                                    )
                                    .Select(pair => $"{pair.Key} {pair.Value}")
                            )
                            + ")"
                )
        );
}
