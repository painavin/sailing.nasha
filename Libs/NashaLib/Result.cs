/*
 * Module Name
 *
 *      Result.cs
 *
 * Abstract
 *
 *      Result and Result<T> carry expected failures (validation, not found,
 *      forbidden, boat offline). Exceptions stay for bugs and infrastructure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics.CodeAnalysis;

namespace NashaLib;

public enum ErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    BoatOffline,

    // The record changed since the caller read it (an ETag mismatch); they must reload and retry.
    Conflict,
}

public sealed record Error(ErrorKind Kind, string Message)
{
    public static Error Validation(string message) => new(ErrorKind.Validation, message);

    public static Error NotFound(string message) => new(ErrorKind.NotFound, message);

    public static Error Forbidden(string message) => new(ErrorKind.Forbidden, message);

    public static Error BoatOffline(string message) => new(ErrorKind.BoatOffline, message);

    public static Error Conflict(string message) => new(ErrorKind.Conflict, message);
}

// A class rather than a struct, so default(Result) can't masquerade as a success.
public class Result
{
    private static readonly Result _success = new(null);

    protected Result(Error? error)
    {
        Error = error;
    }

    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    public static Result Success() => _success;

    public static Result Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));

    public static Result<T> Success<T>(T value) => Result<T>.Success(value);

    public static Result<T> Failure<T>(Error error) => Result<T>.Failure(error);

    public static implicit operator Result(Error error) => Failure(error);

    public override string ToString() => IsSuccess ? "Success" : $"{Error.Kind}: {Error.Message}";
}

public sealed class Result<T> : Result
{
    private readonly T _value;

    private Result(T value)
        : base(null)
    {
        _value = value;
    }

    private Result(Error error)
        : base(error)
    {
        _value = default!;
    }

    // Reading the value of a failure is a bug, so it throws rather than returning default.
    public T Value => IsSuccess
        ? _value
        : throw new InvalidOperationException($"Result has no value: {Error.Kind}: {Error.Message}");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
