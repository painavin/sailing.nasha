/*
 * Module Name
 *
 *      DependencyTimingListener.cs
 *
 * Abstract
 *
 *      Adds the time of every Cosmos and Blob operation to the running call's
 *      RequestTimer as the "cosmos" and "blob" phases, from the SDKs' own
 *      Activity sources, so no store code needs instrumenting.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics;

namespace NashaApi.Helpers;

public sealed class DependencyTimingListener : IDisposable
{
    // The Cosmos SDK's operation-level source (one activity per SDK call, not
    // per HTTP or TCP request).
    public const string CosmosSource = "Azure.Cosmos.Operation";
    public const string BlobSourcePrefix = "Azure.Storage.Blobs";

    private readonly ActivityListener _listener;

    public DependencyTimingListener()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => PhaseFor(source.Name) is not null,
            // Duration is measured for any created activity; no tags are
            // needed, so no full recording.
            Sample = (ref _) => ActivitySamplingResult.PropagationData,
            ActivityStopped = Record,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public static string? PhaseFor(string sourceName) =>
        sourceName == CosmosSource ? "cosmos"
        : sourceName.StartsWith(BlobSourcePrefix, StringComparison.Ordinal)
            ? "blob"
        : null;

    public void Dispose() => _listener.Dispose();

    private static void Record(Activity activity)
    {
        if (PhaseFor(activity.Source.Name) is { } phase)
        {
            RequestTimer.Current?.AddPhase(phase, activity.Duration);
        }
    }
}
