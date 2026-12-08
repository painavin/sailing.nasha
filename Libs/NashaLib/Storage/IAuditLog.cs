/*
 * Module Name
 *
 *      IAuditLog.cs
 *
 * Abstract
 *
 *      The audit log (X4, decision #38): append only. In Azure it is the write-once `audit` blob container;
 *      locally, a list. Callers append after a successful write, and a failed append fails the request.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;

namespace NashaLib.Storage;

// Names of what changed, never the values: an entry must not copy notes, money or anything personal.
public sealed record AuditEntry(
    DateTimeOffset At,
    string Actor,
    string VesselId,
    string Action,
    string TargetType,
    string TargetId,
    IReadOnlyList<string> ChangedFields)
{
    // Throws: an entry outside these is a bug in its caller, and the request must fail with it (X4).
    public void EnsureValid()
    {
        if (!Vessels.IsKnown(VesselId))
        {
            throw new ArgumentException($"Audit entry for unknown vessel '{VesselId}'.");
        }

        ArgumentNullException.ThrowIfNull(ChangedFields);
        if ((TargetId?.Length ?? 0) > AuditLimits.MaxTargetIdLength
            || ChangedFields.Count > AuditLimits.MaxChangedFields
            || ChangedFields.Any(field => string.IsNullOrEmpty(field) || field.Length > AuditLimits.MaxFieldNameLength))
        {
            throw new ArgumentException(
                $"Audit entry for {TargetType} {TargetId} is over the limits in {nameof(AuditLimits)} (architecture §3.2).");
        }
    }
}

// Values in architecture §3.2; they keep one entry well inside an append block.
public static class AuditLimits
{
    public const int MaxTargetIdLength = 200;

    public const int MaxChangedFields = 50;

    public const int MaxFieldNameLength = 100;
}

public static class AuditActions
{
    public const string ProjectCreate = "project.create";

    public const string ProjectUpdate = "project.update";

    public const string ProjectDelete = "project.delete";

    public const string TaskCreate = "task.create";

    public const string TaskUpdate = "task.update";

    public const string TaskDelete = "task.delete";

    public const string NoteCreate = "note.create";

    public const string NoteUpdate = "note.update";

    public const string NoteDelete = "note.delete";
}

public interface IAuditLog
{
    // Throws on failure, never swallows it: an edit that can't be audited must not look successful.
    Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken);
}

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

    public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken)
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
