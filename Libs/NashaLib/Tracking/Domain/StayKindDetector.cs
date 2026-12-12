/*
 * Module Name
 *
 *      StayKindDetector.cs
 *
 * Abstract
 *
 *      The one place a Stay's kind is guessed (S3, open item #75). Today every Stay is a Marina with source Default. Its Version is part of
 *      the splitter version (SplitRules), so a better guess is a new version and needs a rebuild. An Owner's choice is never guessed over.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Tracking;

public static class StayKindDetector
{
    // Bump with every change to the guess below.
    public const string Version = "1";

    public static (StayKind Kind, StayKindSource Source) Guess(Segment stay)
    {
        ArgumentNullException.ThrowIfNull(stay);

        return (StayKind.Marina, StayKindSource.Default);
    }
}
