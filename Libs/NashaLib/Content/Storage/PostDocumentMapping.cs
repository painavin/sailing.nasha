/*
 * Module Name
 *
 *      PostDocumentMapping.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 2
 *
 * Abstract
 *
 *      How a post is stored in the `content` container: the record's own JSON
 *      (camelCase, dates as epoch milliseconds, enums as names) with the
 *      envelope `id`, `type` and the derived `sortAt`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NashaLib.Common;

namespace NashaLib.Content;

internal static class PostDocumentMapping
{
    public const string PostType = "post";

    public const string IdProperty = "id";

    public const string TypeProperty = "type";

    public const string SortAtProperty = "sortAt";

    public const int MaxIdLength = 100;

    private const string DocumentIdPrefix = PostType + ":";

    // The logbook's options, plus enums as names (Post's enums carry no
    // converter of their own).
    private static readonly JsonSerializerOptions _options = new(
        StorageJson.Options
    )
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // Cosmos refuses / \ ? # in an id, and ':' is the separator of the document
    // id.
    private static readonly char[] _forbiddenIdCharacters =
    [
        '/',
        '\\',
        '?',
        '#',
        ':',
    ];

    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id)
        && id.Length <= MaxIdLength
        && id.IndexOfAny(_forbiddenIdCharacters) < 0
        && !id.Any(character =>
            char.IsControl(character) || char.IsWhiteSpace(character)
        );

    public static string DocumentId(string postId) => DocumentIdPrefix + postId;

    public static JsonObject ToDocument(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);

        JsonObject document = JsonSerializer
            .SerializeToNode(post, _options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "A post serialised to nothing."
            );
        foreach (
            string name in new[] { IdProperty, TypeProperty, SortAtProperty }
        )
        {
            // A record field named like the envelope would be overwritten or
            // misread: a bug, so stop.
            if (document.ContainsKey(name))
            {
                throw new InvalidOperationException(
                    $"Post.{name} collides with the post document envelope."
                );
            }
        }

        document[IdProperty] = DocumentId(post.PostId);
        document[TypeProperty] = PostType;
        document[SortAtProperty] = PostListing
            .SortAt(post)
            .ToUnixTimeMilliseconds();
        return document;
    }

    public static Post ToPost(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        string? type =
            document[TypeProperty] is JsonValue typeValue
            && typeValue.TryGetValue(out string? text)
                ? text
                : null;
        if (type != PostType)
        {
            throw new InvalidDataException(
                $"Document {document[IdProperty]} is a '{type}', not a '{PostType}'."
            );
        }

        JsonObject body = new();
        foreach ((string name, JsonNode? value) in document)
        {
            // Cosmos's own properties (_rid, _etag, _ts and the rest) and ours
            // are not the record's.
            if (
                name is IdProperty or TypeProperty or SortAtProperty
                || name.StartsWith('_')
            )
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        try
        {
            return body.Deserialize<Post>(_options)
                ?? throw new InvalidDataException(
                    $"Document {document[IdProperty]} is empty."
                );
        }
        catch (JsonException refused)
        {
            throw new InvalidDataException(
                $"In document {document[IdProperty]} at {refused.Path}: {refused.Message}",
                refused
            );
        }
    }
}
