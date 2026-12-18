/*
 * Module Name
 *
 *      InMemoryAuditLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The in-memory audit log used locally and in tests.
 *
 * Author
 *
 *      Navin Pai
 *
 */

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Common;

public sealed class InMemoryAuditLog : IAuditLog
{
    private readonly Lock _gate = new();

    private readonly List<AuditEntry> _entries = [];

    public IReadOnlyList<AuditEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.EnsureValid();

        lock (_gate)
        {
            _entries.Add(entry);
        }

        return Task.CompletedTask;
    }
}
