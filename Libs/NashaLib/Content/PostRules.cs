/*
 * Module Name
 *
 *      PostRules.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 2
 *      docs/architecture/content/post-api.md section 5.1
 *
 * Abstract
 *
 *      Pure rules for the posts API: the limits, the shape checks, ULID ids and
 *      the audience ceiling of a role set. No I/O.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;

namespace NashaLib.Content;

// What the editor sends, as the rules see it (the API's request type lives in
// NashaApi).
public sealed record PostFields(
    string Kind,
    string Body,
    PostAudience Audience,
    PostState State
)
{
    public string? CoverMediaId { get; init; }
}

public static partial class PostRules
{
    public const int MaxBodyLength = 200_000;

    public const int MaxMediaIdLength = 64;

    private const string UlidAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public const int MinGuideNameLength = 3;

    public const int MaxGuideNameLength = 40;

    // A post id is a ULID, or the fixed name of a guide.
    public static bool IsPostId(string? id) => IsUlid(id) || IsGuideName(id);

    // A 26-character Crockford base32 ULID, upper case; the first character
    // stays at 7 or below so it fits 128 bits.
    public static bool IsUlid(string? id) =>
        id is { Length: 26 }
        && id[0] <= '7'
        && id.All(character => UlidAlphabet.Contains(character));

    // Lower-case letters and digits, single hyphens between them. A ULID is
    // 26 upper-case characters, so a guide name can never be one.
    public static bool IsGuideName(string? id) =>
        id is { Length: >= MinGuideNameLength and <= MaxGuideNameLength }
        && id[0] != '-'
        && id[^1] != '-'
        && !id.Contains("--", StringComparison.Ordinal)
        && id.All(character =>
            char.IsAsciiLetterLower(character)
            || char.IsAsciiDigit(character)
            || character == '-'
        );

    // A guide name is allowed on a guide only; checked on every save.
    public static Result CheckIdForKind(string postId, string kind) =>
        IsGuideName(postId) && kind != PostKinds.Guide
            ? Error.Validation(
                "postId",
                "Only a guide can have a name as its address."
            )
            : Result.Success();

    public static bool IsMediaId(string? id) =>
        id is { Length: > 0 and <= MaxMediaIdLength }
        && id.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '_' or '-'
        );

    // Guest reads Public only; Crew and Lookout read up to Crew; the higher
    // roles include the lower ones.
    public static PostAudience CeilingOf(IReadOnlySet<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        if (RoleRules.Satisfies(roles, Role.Owner))
        {
            return PostAudience.Owner;
        }

        if (RoleRules.Satisfies(roles, Role.Editor))
        {
            return PostAudience.Editor;
        }

        return RoleRules.Satisfies(roles, Role.Crew)
            ? PostAudience.Crew
            : PostAudience.Public;
    }

    public static bool CanManage(IReadOnlySet<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        return RoleRules.Satisfies(roles, Role.Editor);
    }

    // Every bad field together, keyed by the wire name of the request field.
    public static Result CheckShape(PostFields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        FieldErrors errors = new();
        errors.AddIf(
            !PostKinds.IsKnown(fields.Kind),
            "kind",
            "Choose blog, journal, recipe or guide."
        );
        errors.AddIf(
            (fields.Body ?? string.Empty).Length > MaxBodyLength,
            "body",
            $"The text can be at most {MaxBodyLength} characters."
        );
        errors.AddIf(
            !Enum.IsDefined(fields.Audience),
            "audience",
            "Choose who may read the post."
        );
        errors.AddIf(
            !Enum.IsDefined(fields.State),
            "state",
            "The state must be Draft, Published or Unpublished."
        );
        errors.AddIf(
            fields.CoverMediaId is not null && !IsMediaId(fields.CoverMediaId),
            "coverMediaId",
            "That is not a photo of this post."
        );
        return errors.ToResult();
    }

    // Collects messages per field, in the shape of RFC 9457's "errors"
    // extension.
    internal sealed class FieldErrors
    {
        private readonly Dictionary<string, List<string>> _fields = new(
            StringComparer.Ordinal
        );

        public bool Any => _fields.Count > 0;

        public void Add(string field, string message)
        {
            if (!_fields.TryGetValue(field, out List<string>? messages))
            {
                messages = [];
                _fields[field] = messages;
            }

            messages.Add(message);
        }

        public void AddIf(bool condition, string field, string message)
        {
            if (condition)
            {
                Add(field, message);
            }
        }

        public Result ToResult() =>
            Any
                ? Error.Validation(
                    _fields.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value.ToArray(),
                        StringComparer.Ordinal
                    )
                )
                : Result.Success();
    }
}
