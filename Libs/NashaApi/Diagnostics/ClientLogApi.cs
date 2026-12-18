/*
 * Module Name
 *
 *      ClientLogApi.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *      docs/architecture/common/observability.md section 8
 *
 * Abstract
 *
 *      POST /api/client-log: the browser reports a failure the server can't see
 *      (a blob write refused, a photo that wouldn't shrink, a network error).
 *      Every field is a fixed word, a bounded number or a short token matched
 *      against a strict pattern; nothing the page typed, no URL query, token,
 *      file name or location is accepted. Signed-in Owner, Editor, Crew and
 *      Lookout only; the answer is 204 and never more.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Extensions.Logging;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaApi.Apis;

// Every property is optional on the wire; Event is the only one that must be
// present.
public sealed record ClientLogRequest
{
    public string? Event { get; init; }

    public string? Step { get; init; }

    // "METHOD /route/with/{id}" as the API client names it; ids never appear.
    public string? Operation { get; init; }

    public int? Status { get; init; }

    // Azure Storage's x-ms-error-code (for example
    // AuthorizationPermissionMismatch).
    public string? ErrorCode { get; init; }

    // A JavaScript error class (TypeError, RestError, AbortError).
    public string? ErrorName { get; init; }

    public int? BlockIndex { get; init; }

    public int? BlockCount { get; init; }

    public long? Bytes { get; init; }

    public int? Attempt { get; init; }

    public int? DurationMs { get; init; }

    // The page path without query or fragment.
    public string? Page { get; init; }

    // The X-Trace-Id of the call that failed, when the server answered.
    public string? Reference { get; init; }

    // Eight hex characters of a hash of the error message, to group repeats
    // without sending the text.
    public string? Fingerprint { get; init; }

    public string? ContentType { get; init; }

    public string? Browser { get; init; }

    public string? Os { get; init; }

    public bool? ServerTiming { get; init; }

    public bool? ColdStart { get; init; }

    public bool? Online { get; init; }
}

public enum ClientLogOutcome
{
    Recorded,
    RateLimited,
}

public sealed partial class ClientLogApi(
    RoleGuard roleGuard,
    TimeProvider timeProvider,
    IRateLimiter limiter,
    ILogger<ClientLogApi> logger
)
{
    public const string Route = "client-log";

    // Far larger than any valid report (a few hundred bytes), small enough that
    // a flood costs nothing.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the client log call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 2048;

    // Per instance and per minute: one caller, then everyone together.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Client log entries accepted from one caller per minute, per server instance",
        "entries"
    )]
    public const int PerCallerLimit = 30;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Client log entries accepted from all callers together per minute, per server instance",
        "entries"
    )]
    public const int TotalLimit = 120;

    public static readonly IReadOnlySet<string> Events = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "upload.failed",
        "upload.link-renew-failed",
        "photo.failed",
        "page.error",
        "api.call-failed",
    };

    public static readonly IReadOnlySet<string> Steps = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "request",
        "put",
        "block",
        "commit",
        "renew",
        "complete",
        "discard",
        "exif",
        "decode",
        "encode",
        "too-large",
        "error",
        "unhandledrejection",
        "network",
        "timeout",
        "aborted",
        "server-error",
        "blocked",
    };

    public static readonly IReadOnlySet<string> ContentTypes =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "image/jpeg",
            "image/webp",
            "application/pdf",
        };

    public static readonly IReadOnlySet<string> Browsers = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "chrome",
        "edge",
        "firefox",
        "safari",
        "other",
    };

    public static readonly IReadOnlySet<string> Systems = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "ios",
        "android",
        "macos",
        "windows",
        "linux",
        "other",
    };

    // Before the body is read: signed in, with any site role.
    public Result CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!principal.IsAuthenticated)
        {
            return Error.Forbidden("Sign in first.");
        }

        IReadOnlySet<Role> roles = roleGuard.GetEffectiveRoles(principal);
        return
            RoleRules.Satisfies(roles, Role.Crew)
            || RoleRules.Satisfies(roles, Role.Lookout)
            ? Result.Success()
            : Error.Forbidden("This needs a site role.");
    }

    public Result<ClientLogOutcome> Record(
        NashaPrincipal principal,
        ClientLogRequest? request
    )
    {
        Result access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        string? invalid = Validate(request);
        if (invalid is not null)
        {
            return Error.Validation(invalid, "The report isn't valid.");
        }

        if (
            !limiter.TryAcquire(
                RateLimitPolicies.ClientLog,
                principal.User?.Value ?? "anonymous",
                PerCallerLimit,
                timeProvider.GetUtcNow()
            )
        )
        {
            return ClientLogOutcome.RateLimited;
        }

        ClientLogRequest report = request!;
        LogClientEvent(
            logger,
            report.Event!,
            report.Step ?? string.Empty,
            report.Operation ?? string.Empty,
            report.Status,
            report.ErrorCode ?? string.Empty,
            report.ErrorName ?? string.Empty,
            report.BlockIndex,
            report.BlockCount,
            report.Bytes,
            report.Attempt,
            report.DurationMs,
            report.Page ?? string.Empty,
            report.Reference ?? string.Empty,
            report.Fingerprint ?? string.Empty,
            report.ContentType ?? string.Empty,
            report.Browser ?? string.Empty,
            report.Os ?? string.Empty,
            report.ServerTiming,
            report.ColdStart,
            report.Online
        );
        return ClientLogOutcome.Recorded;
    }

    // The name of the first field that breaks its rule, or null. Never echoes
    // the value.
    public static string? Validate(ClientLogRequest? request)
    {
        if (request is null)
        {
            return "body";
        }

        return (request.Event is { } name && Events.Contains(name))
            ? FirstBad(request)
            : "event";
    }

    private static string? FirstBad(ClientLogRequest request) =>
        !InSet(request.Step, Steps) ? "step"
        : !Matches(request.Operation, OperationPattern()) ? "operation"
        : !InRange(request.Status, 0, 599) ? "status"
        : !Matches(request.ErrorCode, TokenPattern()) ? "errorCode"
        : !Matches(request.ErrorName, TokenPattern()) ? "errorName"
        : !InRange(request.BlockIndex, 0, 100_000) ? "blockIndex"
        : !InRange(request.BlockCount, 0, 100_000) ? "blockCount"
        : !InRange(request.Bytes, 0, 10_000_000_000) ? "bytes"
        : !InRange(request.Attempt, 0, 100) ? "attempt"
        : !InRange(request.DurationMs, 0, 24 * 3_600_000) ? "durationMs"
        : !Matches(request.Page, PagePattern()) ? "page"
        : !Matches(request.Reference, ReferencePattern()) ? "reference"
        : !Matches(request.Fingerprint, FingerprintPattern()) ? "fingerprint"
        : !InSet(request.ContentType, ContentTypes) ? "contentType"
        : !InSet(request.Browser, Browsers) ? "browser"
        : !InSet(request.Os, Systems) ? "os"
        : null;

    private static bool InSet(string? value, IReadOnlySet<string> allowed) =>
        value is null || allowed.Contains(value);

    private static bool InRange(long? value, long min, long max) =>
        value is null || (value >= min && value <= max);

    private static bool Matches(string? value, Regex pattern) =>
        value is null || pattern.IsMatch(value);

    [GeneratedRegex(
        @"^[A-Z]{3,7} /[A-Za-z0-9/_{}-]{1,100}$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex OperationPattern();

    [GeneratedRegex(
        @"^[A-Za-z0-9]{1,48}$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex TokenPattern();

    [GeneratedRegex(
        @"^/[A-Za-z0-9/_.-]{0,80}$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex PagePattern();

    [GeneratedRegex(
        @"^[0-9a-f]{8,32}$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(
        @"^[0-9a-f]{8}$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex FingerprintPattern();

    // The fixed template the KQL of observability section 8 matches on; the
    // values are all validated above.
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "ClientEvent {Event} step {Step} operation {Operation} status {Status} errorCode {ErrorCode} errorName {ErrorName} block {BlockIndex} of {BlockCount} bytes {Bytes} attempt {Attempt} durationMs {DurationMs} page {Page} reference {Reference} fingerprint {Fingerprint} contentType {ContentType} browser {Browser} os {Os} serverTiming {ServerTiming} coldStart {ColdStart} online {Online}"
    )]
    private static partial void LogClientEvent(
        ILogger logger,
        string @event,
        string step,
        string operation,
        int? status,
        string errorCode,
        string errorName,
        int? blockIndex,
        int? blockCount,
        long? bytes,
        int? attempt,
        int? durationMs,
        string page,
        string reference,
        string fingerprint,
        string contentType,
        string browser,
        string os,
        bool? serverTiming,
        bool? coldStart,
        bool? online
    );
}
