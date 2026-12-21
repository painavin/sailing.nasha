/*
 * Module Name
 *
 *      PostRules.Publish.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 5.2
 *
 * Abstract
 *
 *      The publish checks: title, text not empty, the cover Ready, the
 *      audience. The body is the editor's JSON kept as text; it is never
 *      parsed, so no check looks inside it.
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

public static partial class PostRules
{
    // Run against the media list the store just read. Every failure is reported
    // together, by field.
    public static Result CheckPublish(
        PostFields fields,
        IReadOnlyList<PostMedia> media,
        PostAudience ceiling
    )
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(media);

        FieldErrors errors = new();
        errors.AddIf(
            fields.Audience > ceiling,
            "audience",
            "You cannot publish a post for an audience above your own role."
        );
        errors.AddIf(
            string.IsNullOrWhiteSpace(fields.Body),
            "body",
            "The text is empty."
        );

        if (
            fields.CoverMediaId is { } cover
            && !media.Any(item =>
                item.MediaId == cover
                && item.Status == PostMediaStatus.Ready
                && !MediaFiles.IsType(item.ContentType, MediaFiles.PdfType)
            )
        )
        {
            errors.Add(
                "coverMediaId",
                "The cover must be a photo of this post that has finished uploading."
            );
        }

        return errors.ToResult();
    }
}
