/*
 * Module Name
 *
 *      MediaLimits.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 6
 *      docs/architecture/common/storage.md section 2
 *
 * Abstract
 *
 *      The largest photo and PDF a new upload may be, and the range ends of the
 *      Nasha:Media size settings. Moved out of Logbook so notes and posts share
 *      them; the values did not change.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Settings;

namespace NashaLib.Common;

// The largest photo and PDF a new upload may be (the Nasha:Media settings).
public sealed record MediaLimits(long MaxPhotoBytes, long MaxDocumentBytes)
{
    // Defaults and range ends of the two upload-size settings (Nasha:Media,
    // MediaOptions); the browser shrinks photos, the server does no image
    // processing.
    public const int DefaultMaxPhotoBytes = 1_000_000;

    public const int MinMaxPhotoBytes = 200_000;

    public const int CeilingMaxPhotoBytes = 5_000_000;

    public const int DefaultMaxPdfMiB = 50;

    public const int MinMaxPdfMiB = 5;

    public const int CeilingMaxPdfMiB = 200;

    // The photo long edge setting: the top rung of the browser's shrink ladder
    // (served to the browser, not checked by the server).
    public const int DefaultPhotoLongEdgePx = 2048;

    public const int MinPhotoLongEdgePx = 1024;

    public const int CeilingPhotoLongEdgePx = 4096;

    // The largest any upload can be whatever the setting says: the range ends,
    // for stored-file checks and the local upload cap.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest PDF the local development upload endpoint accepts, whatever the Largest PDF setting says",
        "bytes"
    )]
    public const long MaxAttachmentBytes = CeilingMaxPdfMiB * 1024L * 1024;

    public static MediaLimits Default { get; } =
        new(DefaultMaxPhotoBytes, DefaultMaxPdfMiB * 1024L * 1024);

    // The range ends: what a stored file is checked against, so a lowered
    // setting leaves existing notes valid.
    public static MediaLimits Ceiling { get; } =
        new(CeilingMaxPhotoBytes, CeilingMaxPdfMiB * 1024L * 1024);
}
