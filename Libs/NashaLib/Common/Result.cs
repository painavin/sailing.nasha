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
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace NashaLib.Common;

public enum ErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    BoatOffline,

    // The record changed since the caller read it (an ETag mismatch); they must
    // reload and retry.
    Conflict,

    // Too many requests from one caller; try again later.
    RateLimited,

    // Someone else is already doing the same job (a processing run holds the
    // lock); try again shortly.
    Busy,
}

public sealed record Error(ErrorKind Kind, string Message)
{
    // Validation only: request field name (as on the wire) to its messages, the
    // shape of RFC 9457's "errors" extension.
    public IReadOnlyDictionary<string, string[]>? FieldErrors { get; init; }

    // Conflict only: what is stored now, for the caller to show. The API turns
    // it into a response body; it is never logged.
    public object? Details { get; init; }

    public static Error Validation(string message) =>
        new(ErrorKind.Validation, message);

    public static Error Validation(string field, string message) =>
        new(ErrorKind.Validation, message)
        {
            FieldErrors = new Dictionary<string, string[]>(
                StringComparer.Ordinal
            )
            {
                [field] = [message],
            },
        };

    // Message is the first problem, for callers that show only one.
    public static Error Validation(
        IReadOnlyDictionary<string, string[]> fieldErrors
    )
    {
        ArgumentNullException.ThrowIfNull(fieldErrors);

        string first = fieldErrors
            .Values.SelectMany(messages => messages)
            .FirstOrDefault()
            ?? throw new ArgumentException(
                "A validation error needs at least one message.",
                nameof(fieldErrors)
            );
        return new(ErrorKind.Validation, first) { FieldErrors = fieldErrors };
    }

    public static Error NotFound(string message) =>
        new(ErrorKind.NotFound, message);

    public static Error Forbidden(string message) =>
        new(ErrorKind.Forbidden, message);

    public static Error BoatOffline(string message) =>
        new(ErrorKind.BoatOffline, message);

    public static Error Conflict(string message) =>
        new(ErrorKind.Conflict, message);

    public static Error RateLimited(string message) =>
        new(ErrorKind.RateLimited, message);

    public static Error Busy(string message) => new(ErrorKind.Busy, message);
}

// A class rather than a struct, so default(Result) can't masquerade as a
// success.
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

    public static Result Failure(Error error) =>
        new(error ?? throw new ArgumentNullException(nameof(error)));

    public static Result<T> Success<T>(T value) => Result<T>.Success(value);

    public static Result<T> Failure<T>(Error error) => Result<T>.Failure(error);

    public static implicit operator Result(Error error) => Failure(error);

    public override string ToString() =>
        IsSuccess ? "Success" : $"{Error.Kind}: {Error.Message}";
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

    // Reading the value of a failure is a bug, so it throws rather than
    // returning default.
    public T Value =>
        IsSuccess
            ? _value
            : throw new InvalidOperationException(
                $"Result has no value: {Error.Kind}: {Error.Message}"
            );

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error error) =>
        new(error ?? throw new ArgumentNullException(nameof(error)));

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
