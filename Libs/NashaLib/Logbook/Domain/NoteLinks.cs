/*
 * Module Name
 *
 *      NoteLinks.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      Pure rules for the links on a project note: https only, never fetched,
 *      and a YouTube link gets its video id so the site can play it after a
 *      click.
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

namespace NashaLib.Logbook;

// One link as a caller sent it; the server sets the id, kind and video id.
public sealed record NoteLinkInput(string? Url, string? Title);

public static class NoteLinks
{
    private const string HttpsPrefix = "https://";

    private const int YouTubeIdLength = 11;

    private static readonly string[] _youTubeHosts =
    [
        "youtube.com",
        "www.youtube.com",
        "m.youtube.com",
        "youtu.be",
    ];

    private static readonly string[] _youTubePathPrefixes =
    [
        "/embed/",
        "/shorts/",
        "/live/",
    ];

    // Wire names: links[n].url, links[n].title, and links for the count.
    // otherAttachments are the note's files, counted toward the limit.
    public static Result<IReadOnlyList<NoteAttachment>> Build(
        IReadOnlyList<NoteLinkInput?>? inputs,
        int otherAttachments
    )
    {
        IReadOnlyList<NoteLinkInput?> links = inputs ?? [];
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        if (
            links.Count + otherAttachments
            > LogbookLimits.MaxAttachmentsPerNote
        )
        {
            errors["links"] =
            [
                $"A note can have at most {LogbookLimits.MaxAttachmentsPerNote} attachments, links included.",
            ];
        }

        List<NoteAttachment> built = new(links.Count);
        for (int linkIdx = 0; linkIdx < links.Count; linkIdx++)
        {
            NoteLinkInput? link = links[linkIdx];
            string? urlProblem = UrlProblem(link?.Url, out Uri? uri);
            if (urlProblem is not null)
            {
                errors[$"links[{linkIdx}].url"] = [urlProblem];
            }

            string? title = link?.Title?.Trim();
            if (title is { Length: > LogbookLimits.MaxLinkTitleLength })
            {
                errors[$"links[{linkIdx}].title"] =
                [
                    $"A link title can be at most {LogbookLimits.MaxLinkTitleLength} characters.",
                ];
            }

            if (
                urlProblem is null
                && uri is not null
                && !errors.ContainsKey($"links[{linkIdx}].title")
            )
            {
                built.Add(
                    Make(
                        LogbookIds.NewId(),
                        uri,
                        string.IsNullOrEmpty(title) ? null : title
                    )
                );
            }
        }

        if (errors.Count > 0)
        {
            return Error.Validation(errors);
        }

        return built;
    }

    // A stored link must still pass the rules; the problem names what's wrong,
    // or null.
    public static string? Problem(NoteAttachment link)
    {
        ArgumentNullException.ThrowIfNull(link);

        if (
            link.IsMoney
            || link.SizeBytes != 0
            || !string.IsNullOrEmpty(link.FileName)
            || !string.IsNullOrEmpty(link.ContentType)
        )
        {
            return "A link has no file, size or content type, and is never money.";
        }

        if (link.Title is { Length: > LogbookLimits.MaxLinkTitleLength })
        {
            return $"A link title can be at most {LogbookLimits.MaxLinkTitleLength} characters.";
        }

        string? problem = UrlProblem(link.Url, out Uri? uri);
        if (problem is not null || uri is null)
        {
            return problem;
        }

        NoteAttachment expected = Make(link.Id, uri, link.Title);
        return expected.Kind == link.Kind && expected.VideoId == link.VideoId
            ? null
            : "The link's kind or video id doesn't match its address.";
    }

    public static bool IsLink(NoteAttachmentKind kind) =>
        kind is NoteAttachmentKind.Link or NoteAttachmentKind.YouTube;

    // The video id of a YouTube address (youtube.com/watch?v=, /embed/,
    // /shorts/, /live/, and youtu.be/), or null.
    public static string? YouTubeId(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (!_youTubeHosts.Contains(uri.Host, StringComparer.Ordinal))
        {
            return null;
        }

        string? candidate;
        if (uri.Host == "youtu.be")
        {
            candidate = FirstSegment(uri.AbsolutePath);
        }
        else if (uri.AbsolutePath == "/watch")
        {
            candidate = System.Web.HttpUtility.ParseQueryString(uri.Query)["v"];
        }
        else
        {
            string? prefix = _youTubePathPrefixes.FirstOrDefault(known =>
                uri.AbsolutePath.StartsWith(known, StringComparison.Ordinal)
            );
            candidate = prefix is null
                ? null
                : FirstSegment(uri.AbsolutePath[prefix.Length..]);
        }

        return
            candidate is { Length: YouTubeIdLength } && candidate.All(IsIdChar)
            ? candidate
            : null;
    }

    private static NoteAttachment Make(string id, Uri uri, string? title)
    {
        string? videoId = YouTubeId(uri);
        return new NoteAttachment(
            id,
            videoId is null
                ? NoteAttachmentKind.Link
                : NoteAttachmentKind.YouTube,
            string.Empty,
            string.Empty,
            0,
            false,
            NoteAttachmentStatus.Ready
        )
        {
            Url = uri.AbsoluteUri,
            Title = title,
            VideoId = videoId,
        };
    }

    // https only, no userinfo, no spaces or control characters, within the
    // length limit; Uri does the parsing.
    private static string? UrlProblem(string? url, out Uri? uri)
    {
        uri = null;
        string? text = url?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return "Enter a web address.";
        }

        if (text.Length > LogbookLimits.MaxLinkUrlLength)
        {
            return $"A web address can be at most {LogbookLimits.MaxLinkUrlLength} characters.";
        }

        if (!text.StartsWith(HttpsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return "A link must start with https://.";
        }

        if (
            text.Any(character =>
                char.IsControl(character)
                || char.IsWhiteSpace(character)
                || character == '\\'
            )
        )
        {
            return "A web address can't contain spaces, control characters or backslashes.";
        }

        if (
            !Uri.TryCreate(text, UriKind.Absolute, out Uri? parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(parsed.Host)
        )
        {
            return "That isn't a valid web address.";
        }

        if (parsed.UserInfo.Length > 0)
        {
            return "A web address can't contain a user name or password.";
        }

        if (parsed.AbsoluteUri.Length > LogbookLimits.MaxLinkUrlLength)
        {
            return $"A web address can be at most {LogbookLimits.MaxLinkUrlLength} characters.";
        }

        uri = parsed;
        return null;
    }

    private static string FirstSegment(string path) =>
        path.Trim('/').Split('/')[0];

    private static bool IsIdChar(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '-' or '_';
}
