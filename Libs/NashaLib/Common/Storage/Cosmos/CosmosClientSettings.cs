/*
 * Module Name
 *
 *      CosmosClientSettings.cs
 *
 * Abstract
 *
 *      The singleton CosmosClient's explicit timeout and retry limits (decision #70); the values and why are in
 *      docs/architecture/architecture.md (API timeouts), not here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Azure.Cosmos;


using NashaLib.Settings;

namespace NashaLib.Common;

public static class CosmosClientSettings
{
    [FixedLimit(FixedLimitArea.Retries, "Longest wait for one database request")]
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    [FixedLimit(FixedLimitArea.Retries, "Retries of a database request the service throttled", "retries")]
    public const int MaxRetryAttemptsOnRateLimitedRequests = 3;

    [FixedLimit(FixedLimitArea.Retries, "Longest total wait while retrying throttled database requests")]
    public static readonly TimeSpan MaxRetryWaitTimeOnRateLimitedRequests = TimeSpan.FromSeconds(10);

    public static CosmosClientOptions CreateOptions() => new()
    {
        ApplicationName = "svnasha",
        RequestTimeout = RequestTimeout,
        MaxRetryAttemptsOnRateLimitedRequests = MaxRetryAttemptsOnRateLimitedRequests,
        MaxRetryWaitTimeOnRateLimitedRequests = MaxRetryWaitTimeOnRateLimitedRequests,
        // Decision #71: emit the SDK's operation activities (Application Insights dependencies, request charge).
        CosmosClientTelemetryOptions = new CosmosClientTelemetryOptions { DisableDistributedTracing = false },
    };
}
