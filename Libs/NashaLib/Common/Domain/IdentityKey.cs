/*
 * Module Name
 *
 *      IdentityKey.cs
 *
 * Abstract
 *
 *      Who is signed in: an External ID object id, and nothing else (no
 *      emails).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace NashaLib.Common;

// Object ids only: an email in a sign-in can't be verified on our side, so it
// never decides who someone is.
public sealed record IdentityKey
{
    private IdentityKey(string value)
    {
        Value = value;
    }

    // A lower-case GUID in "D" format.
    public string Value { get; }

    public static IdentityKey ForObjectId(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            throw new ArgumentException(
                "The empty GUID is not an object id.",
                nameof(objectId)
            );
        }

        return new IdentityKey(objectId.ToString("D"));
    }

    // Accepts a non-empty GUID in any format Guid.TryParse reads; emails and
    // everything else are refused.
    public static bool TryParse(
        [NotNullWhen(true)] string? text,
        [NotNullWhen(true)] out IdentityKey? key
    )
    {
        key = null;

        // No trimming: surrounding whitespace means the value didn't come from
        // Entra.
        if (
            string.IsNullOrEmpty(text)
            || text.Any(char.IsWhiteSpace)
            || !Guid.TryParse(text, out Guid objectId)
            || objectId == Guid.Empty
        )
        {
            return false;
        }

        key = ForObjectId(objectId);
        return true;
    }

    public override string ToString() => Value;
}
