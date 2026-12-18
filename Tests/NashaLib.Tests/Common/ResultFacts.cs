/*
 * Module Name
 *
 *      ResultFacts.cs
 *
 * Abstract
 *
 *      Result and Result<T>: success, failure, and reading a failed value.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class ResultFacts
{
    [Fact]
    public void SuccessHasNoError()
    {
        Result result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Null(result.Error);
    }

    [Fact]
    public void SuccessOfTCarriesTheValue()
    {
        Result<int> result = 42;

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Theory]
    [InlineData(ErrorKind.Validation)]
    [InlineData(ErrorKind.NotFound)]
    [InlineData(ErrorKind.Forbidden)]
    [InlineData(ErrorKind.BoatOffline)]
    public void FailureCarriesKindAndMessage(ErrorKind kind)
    {
        Result<string> result = new Error(kind, "because");

        Assert.True(result.IsFailure);
        Assert.Equal(kind, result.Error!.Kind);
        Assert.Equal("because", result.Error.Message);
    }

    [Fact]
    public void ErrorFactoriesSetTheKind()
    {
        Assert.Equal(ErrorKind.Validation, Error.Validation("x").Kind);
        Assert.Equal(ErrorKind.NotFound, Error.NotFound("x").Kind);
        Assert.Equal(ErrorKind.Forbidden, Error.Forbidden("x").Kind);
        Assert.Equal(ErrorKind.BoatOffline, Error.BoatOffline("x").Kind);
    }

    [Fact]
    public void ReadingTheValueOfAFailureThrows()
    {
        Result<int> result = Result.Failure<int>(
            Error.BoatOffline("no check-in for 2h")
        );

        InvalidOperationException exception =
            Assert.Throws<InvalidOperationException>(() => result.Value);
        Assert.Contains("BoatOffline", exception.Message);
    }

    [Fact]
    public void FailureRequiresAnError()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Failure(null!));
        Assert.Throws<ArgumentNullException>(() => Result<int>.Failure(null!));
    }

    [Fact]
    public void GenericResultIsAResult()
    {
        Result result = Result.Failure<int>(Error.NotFound("gone"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }
}
