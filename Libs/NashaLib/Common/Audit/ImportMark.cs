/*
 * Module Name
 *
 *      ImportMark.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *
 * Abstract
 *
 *      Says that an audit entry came from another site's archive.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Common;

// Source is the --source-name, Archive the manifest's archiveId.
public sealed record ImportMark(
    string Source,
    string Archive,
    DateTimeOffset At
);
