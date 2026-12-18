/*
 * Module Name
 *
 *      StorageFailureFacts.cs
 *
 * Abstract
 *
 *      StorageFailure.Describe gives only the loggable fields of a failed
 *      storage call.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class StorageFailureFacts
{
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 1001)]
    [InlineData(HttpStatusCode.Forbidden, 5300)]
    [InlineData(HttpStatusCode.TooManyRequests, 3200)]
    public void ACosmosExceptionGivesItsStatusAndSubStatus(
        HttpStatusCode status,
        int subStatus
    )
    {
        StorageFailure failure = StorageFailure.Describe(
            new CosmosException("message", status, subStatus, "activity", 1)
        );

        Assert.Equal(StorageFailureKind.Cosmos, failure.Kind);
        Assert.Equal((int)status, failure.StatusCode);
        Assert.Equal(subStatus, failure.SubStatusCode);
        Assert.Equal("CosmosException", failure.ExceptionType);
    }

    [Fact]
    public void OnlyA429MayCarryARetryAfter()
    {
        Assert.Null(
            StorageFailure
                .Describe(
                    new CosmosException(
                        "m",
                        HttpStatusCode.BadRequest,
                        0,
                        "a",
                        1
                    )
                )
                .RetryAfterMs
        );
    }

    [Fact]
    public void ACosmosExceptionInsideAnotherIsFound()
    {
        AggregateException wrapped = new(
            new InvalidOperationException(
                "x",
                new CosmosException("m", HttpStatusCode.Conflict, 0, "a", 1)
            )
        );

        Assert.Equal(409, StorageFailure.Describe(wrapped).StatusCode);
    }

    [Theory]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(TaskCanceledException))]
    public void ACancellationIsNamedAsOne(Type type)
    {
        StorageFailure failure = StorageFailure.Describe(
            (Exception)Activator.CreateInstance(type, "message")!
        );

        Assert.Equal(StorageFailureKind.Cancelled, failure.Kind);
        Assert.Equal(type.Name, failure.ExceptionType);
        Assert.Null(failure.StatusCode);
    }

    [Fact]
    public void AnythingElseGivesItsTypeOnly()
    {
        StorageFailure failure = StorageFailure.Describe(
            new InvalidOperationException("message")
        );

        Assert.Equal(
            new StorageFailure(
                "InvalidOperationException",
                StorageFailureKind.Other
            ),
            failure
        );
    }
}
