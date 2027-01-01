/*
 * Module Name
 *
 *      MediaBlobNames.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 6
 *
 * Abstract
 *
 *      Which names the media stores accept, so a name can never leave its
 *      folder: a note's file (`<vessel>/<32 hex>/<32 hex>`) or a post's photo
 *      (`<vessel>/posts/<id>/<id>`, made by PostBlobNames).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Linq;
using NashaLib.Content;

namespace NashaLib.Common;

public static class MediaBlobNames
{
    private const int MinPostIdLength = 8;

    private const int MaxPostIdLength = 64;

    private const string PostsFolder = "posts";

    // <vessel>/inventory/<item>/<attachment>: an inventory item's files.
    public const string InventoryFolder = "inventory";

    public static bool IsValid(string? name) =>
        IsNoteFile(name) || IsPostPhoto(name) || IsInventoryFile(name);

    // A post or photo id from a request: the part of a name the server compares
    // before it touches storage.
    public static bool IsValidPostId(string? id) =>
        id is not null && IsPostFolder(id);

    // `prefix` is what a store was asked to delete: a note's folder or a
    // post's, ending in "/".
    public static bool IsValidPrefix(string? prefix) =>
        prefix is { Length: > 0 }
        && prefix[^1] == '/'
        && IsValid(prefix + new string('0', 32));

    private static bool IsNoteFile(string? name)
    {
        string[]? parts = name?.Split('/');
        return parts is [string vessel, string note, string file]
            && Vessels.IsKnown(vessel)
            && IsHexId(note)
            && IsHexId(file);
    }

    private static bool IsInventoryFile(string? name)
    {
        string[]? parts = name?.Split('/');
        return parts
                is [string vessel, InventoryFolder, string item, string file]
            && Vessels.IsKnown(vessel)
            && IsHexId(item)
            && IsHexId(file);
    }

    private static bool IsPostPhoto(string? name)
    {
        string[]? parts = name?.Split('/');
        return parts is [string vessel, PostsFolder, string post, string photo]
            && Vessels.IsKnown(vessel)
            && IsPostFolder(post)
            && IsPostId(photo);
    }

    private static bool IsHexId(string text) =>
        text.Length == 32 && text.All(char.IsAsciiHexDigitLower);

    private static bool IsPostId(string text) =>
        text.Length is >= MinPostIdLength and <= MaxPostIdLength
        && text.All(char.IsAsciiLetterOrDigit);

    // The folder of a post: a ULID, or a guide's fixed name.
    private static bool IsPostFolder(string text) =>
        IsPostId(text) || PostRules.IsGuideName(text);
}
