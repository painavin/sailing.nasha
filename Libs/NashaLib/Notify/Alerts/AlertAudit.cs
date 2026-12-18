/*
 * Module Name
 *
 *      AlertAudit.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The audit entry for a change to a person's alarm channels: the person's
 *      name, never a key, a token or an email.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;

namespace NashaLib.Notify;

internal static class AlertAudit
{
    public const string SystemActor = "system";

    // The log refuses a field name over its limit, so a very long display name
    // is cut.
    private const string NamePrefix = "name: ";

    // Throws when the entry cannot be written: the change then fails loudly,
    // never silently unaudited.
    public static Task AppendAsync(
        IAuditLog log,
        TimeProvider time,
        PersonRecord person,
        string action,
        string actor,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(person);

        string target = IdentityKey.TryParse(person.Id, out IdentityKey? id)
            ? PersonKeys.For(id)
            : "unknown";
        string name =
            person.DisplayName.Length
            > AuditLimits.MaxFieldNameLength - NamePrefix.Length
                ? person.DisplayName[
                    ..(AuditLimits.MaxFieldNameLength - NamePrefix.Length)
                ]
                : person.DisplayName;
        return log.AppendAsync(
            new AuditEntry(
                time.GetUtcNow(),
                actor,
                Vessels.Nasha,
                action,
                "person",
                target,
                [NamePrefix + name]
            ),
            cancellationToken
        );
    }
}
