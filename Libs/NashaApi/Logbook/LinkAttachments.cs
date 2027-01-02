/*
 * Module Name
 *
 *      LinkAttachments.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      A link is added through the attachment route like a file: this turns
 *      the request into a Ready link, or says which file fields were sent.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaApi.Apis;

internal static class LinkAttachments
{
    public static bool IsLinkRequest(UploadAttachmentRequest request) =>
        NoteLinks.IsLink(request.Kind);

    // The fields of a file are never sent with a link, nor Url for a file.
    public static Result<NoteAttachment> Build(UploadAttachmentRequest request)
    {
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        Refuse(errors, "fileName", request.FileName is not null);
        Refuse(errors, "contentType", request.ContentType is not null);
        Refuse(errors, "sizeBytes", request.SizeBytes != 0);
        Refuse(errors, "isMoney", request.IsMoney);
        Refuse(errors, "caption", request.Caption is not null);
        Refuse(errors, "capture", request.Capture is not null);
        if (errors.Count > 0)
        {
            return Error.Validation(errors);
        }

        return NoteLinks.Create(new NoteLinkInput(request.Url, request.Title));
    }

    // A file takes no Url or Title.
    public static Result CheckFile(UploadAttachmentRequest request)
    {
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        if (request.Url is not null)
        {
            errors["url"] = ["Only a link has a web address."];
        }

        if (request.Title is not null)
        {
            errors["title"] =
            [
                "Only a link has a title; a file has a caption.",
            ];
        }

        return errors.Count == 0 ? Result.Success() : Error.Validation(errors);
    }

    // A file's caption or a link's title; null leaves it, empty clears it.
    public static Result<NoteAttachment> ApplyText(
        NoteAttachment current,
        UpdateAttachmentRequest request
    )
    {
        bool isLink = NoteLinks.IsLink(current.Kind);
        if (isLink && request.Caption is not null)
        {
            return Error.Validation(
                "caption",
                "A link has a title, not a caption."
            );
        }

        if (!isLink && request.Title is not null)
        {
            return Error.Validation(
                "title",
                "A file has a caption, not a title."
            );
        }

        if (isLink)
        {
            string? title = request.Title?.Trim();
            if (title is { Length: > LogbookLimits.MaxLinkTitleLength })
            {
                return Error.Validation(
                    "title",
                    $"A link title can be at most {LogbookLimits.MaxLinkTitleLength} characters."
                );
            }

            return request.Title is null
                ? current
                : current with
                {
                    Title = string.IsNullOrEmpty(title) ? null : title,
                };
        }

        string? caption = request.Caption?.Trim();
        if (NoteMedia.CaptionProblem(caption) is { } problem)
        {
            return Error.Validation("caption", problem);
        }

        return request.Caption is null
            ? current
            : current with
            {
                Caption = string.IsNullOrEmpty(caption) ? null : caption,
            };
    }

    private static void Refuse(
        Dictionary<string, string[]> errors,
        string field,
        bool sent
    )
    {
        if (sent)
        {
            errors[field] = ["A link has no file: leave this out."];
        }
    }
}
