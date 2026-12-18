/*
 * Module Name
 *
 *      StorageFailure.cs
 *
 * Abstract
 *
 *      Describes a failed storage call with the fields that are safe to log: a
 *      Cosmos status code, never the exception's message, which can carry the
 *      whole document.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Net;
using System.Threading;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Common;

public enum StorageFailureKind
{
    Other,
    Cosmos,
    Cancelled,
}

// Status fields are set for Cosmos only; RetryAfterMs only for 429 (Too Many
// Requests).
public sealed record StorageFailure(
    string ExceptionType,
    StorageFailureKind Kind
)
{
    public int? StatusCode { get; init; }

    public int? SubStatusCode { get; init; }

    public int? RetryAfterMs { get; init; }

    // Looks through wrapping exceptions, so an Aggregate or a rethrown inner
    // one is still described.
    public static StorageFailure Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        for (
            Exception? cursor = exception;
            cursor is not null;
            cursor = cursor.InnerException
        )
        {
            if (cursor is CosmosException cosmos)
            {
                return new StorageFailure(
                    cosmos.GetType().Name,
                    StorageFailureKind.Cosmos
                )
                {
                    StatusCode = (int)cosmos.StatusCode,
                    SubStatusCode = cosmos.SubStatusCode,
                    RetryAfterMs =
                        cosmos.StatusCode == HttpStatusCode.TooManyRequests
                        && cosmos.RetryAfter is { } retryAfter
                            ? (int)retryAfter.TotalMilliseconds
                            : null,
                };
            }
        }

        for (
            Exception? cursor = exception;
            cursor is not null;
            cursor = cursor.InnerException
        )
        {
            if (cursor is OperationCanceledException)
            {
                return new StorageFailure(
                    cursor.GetType().Name,
                    StorageFailureKind.Cancelled
                );
            }
        }

        return new StorageFailure(
            exception.GetType().Name,
            StorageFailureKind.Other
        );
    }
}
