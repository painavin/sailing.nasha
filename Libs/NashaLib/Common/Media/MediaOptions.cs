/*
 * Module Name
 *
 *      MediaOptions.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/common/storage.md section 2
 *
 * Abstract
 *
 *      Settings for photos and PDFs on project notes: how long upload and read
 *      links live, the block size the browser uploads in, the largest photo and
 *      PDF, and when an unfinished upload counts as stale. Bound from
 *      Nasha:Media, validated at startup. The values are owned by storage
 *      section 2.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class MediaOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Media";

    // How long the write-only link for one file works.
    public int UploadUrlMinutes { get; set; } = 30;

    // How long a read-only link works once handed out.
    public int ReadUrlMinutes { get; set; } = 3;

    // Block size the browser should stage a large file in (Put Block).
    public int BlockSizeBytes { get; set; } = 4 * 1024 * 1024;

    // A Pending file older than this is what `logbook clean-pending` removes.
    public int StalePendingHours { get; set; } = 24;

    // Applies to new uploads only; a stored file is checked against the range
    // ends (MediaLimits.Ceiling).
    public int MaxPhotoBytes { get; set; } = MediaLimits.DefaultMaxPhotoBytes;

    public int MaxPdfMiB { get; set; } = MediaLimits.DefaultMaxPdfMiB;

    // Served to the browser as the top rung of its shrink ladder; the server
    // does no image processing.
    public int PhotoLongEdgePx { get; set; } =
        MediaLimits.DefaultPhotoLongEdgePx;

    public MediaLimits Limits => new(MaxPhotoBytes, MaxPdfMiB * 1024L * 1024);

    public TimeSpan UploadUrlLifetime => TimeSpan.FromMinutes(UploadUrlMinutes);

    public TimeSpan ReadUrlLifetime => TimeSpan.FromMinutes(ReadUrlMinutes);

    public TimeSpan StalePendingAge => TimeSpan.FromHours(StalePendingHours);
}

public sealed class MediaOptionsValidator : IValidateOptions<MediaOptions>
{
    public ValidateOptionsResult Validate(string? name, MediaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = new();
        AddRange(
            failures,
            nameof(MediaOptions.UploadUrlMinutes),
            options.UploadUrlMinutes,
            1,
            120
        );
        AddRange(
            failures,
            nameof(MediaOptions.ReadUrlMinutes),
            options.ReadUrlMinutes,
            1,
            60
        );
        AddRange(
            failures,
            nameof(MediaOptions.BlockSizeBytes),
            options.BlockSizeBytes,
            256 * 1024,
            16 * 1024 * 1024
        );
        AddRange(
            failures,
            nameof(MediaOptions.StalePendingHours),
            options.StalePendingHours,
            1,
            168
        );
        AddRange(
            failures,
            nameof(MediaOptions.MaxPhotoBytes),
            options.MaxPhotoBytes,
            MediaLimits.MinMaxPhotoBytes,
            MediaLimits.CeilingMaxPhotoBytes
        );
        AddRange(
            failures,
            nameof(MediaOptions.MaxPdfMiB),
            options.MaxPdfMiB,
            MediaLimits.MinMaxPdfMiB,
            MediaLimits.CeilingMaxPdfMiB
        );
        AddRange(
            failures,
            nameof(MediaOptions.PhotoLongEdgePx),
            options.PhotoLongEdgePx,
            MediaLimits.MinPhotoLongEdgePx,
            MediaLimits.CeilingPhotoLongEdgePx
        );
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void AddRange(
        List<string> failures,
        string name,
        int value,
        int min,
        int max
    )
    {
        if (value < min || value > max)
        {
            failures.Add(
                $"{MediaOptions.SectionName}:{name} must be from {min} to {max}."
            );
        }
    }
}
