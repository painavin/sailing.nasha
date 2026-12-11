/*
 * Module Name
 *
 *      IPassageVisibilityStore.cs
 *
 * Abstract
 *
 *      The Owner's hidden-passage set, one document per vessel (S5), kept apart from the segments so that an applied rebuild,
 *      which deletes every segment, never un-hides a passage. ApplyAsync is a checked read-modify-write and idempotent.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Tracking;

public interface IPassageVisibilityStore
{
    // Empty when nothing was ever hidden.
    Task<Result<IReadOnlyList<HiddenPassage>>> ListAsync(string vesselId, CancellationToken cancellationToken);

    // True when the set changed; false when the change was already in effect. A hide past HiddenPassages.MaxHidden is a Validation error.
    Task<Result<bool>> ApplyAsync(string vesselId, PassageVisibilityChange change, CancellationToken cancellationToken);
}

internal static class PassageVisibilityChecks
{
    public const string TooManyMessage = "Too many passages are hidden already; show one again before hiding another.";

    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId) ? null : Error.NotFound("There is no such vessel.");

    public static Error? CheckChange(IReadOnlyList<HiddenPassage> current, IReadOnlyList<HiddenPassage>? next) =>
        next is not null && next.Count > current.Count && next.Count > HiddenPassages.MaxHidden ? Error.Validation("visible", TooManyMessage) : null;

    // Stored dates are epoch milliseconds (decision #83).
    public static HiddenPassage ToStoredPrecision(HiddenPassage passage) =>
        passage with { Start = Trim(passage.Start), End = Trim(passage.End) };

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
