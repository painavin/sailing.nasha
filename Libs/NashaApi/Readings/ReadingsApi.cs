/*
 * Module Name
 *
 *      ReadingsApi.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 4
 *      docs/architecture/readings/readings.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The readings operations, independent of the host. One GET whose answer
 *      follows the caller's role (the public answer is cacheable, a signed-in
 *      one is private and no-store), and the writes: Owner makes and removes
 *      series, Crew and above add a reading, Editor and Owner correct the
 *      latest. Every route checks the vessel and the role on the server, and
 *      every write is audited.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Readings;
using NashaLib.Settings;

namespace NashaApi.Apis;

public enum ReadingsAction
{
    // Owner: make, change or remove a series.
    ManageSeries,

    // Editor, Owner: add a manual reading.
    AddReading,

    // Editor, Owner: replace the latest value.
    CorrectLatest,
}

public sealed record ReadingsGetQuery(
    string? Series,
    string? From,
    string? To,
    string? Cursor,
    string? Limit,
    string? CallerAddress
);

// Cacheable is true only for an anonymous caller's answer.
public sealed record ReadingsReadResult(ReadingsResponse Body, bool Cacheable);

public sealed record SaveSeriesCommand(
    string VesselId,
    string SeriesId,
    SeriesRequest? Request
);

public sealed record SeriesWriteResult(SeriesResponse Series, bool Created);

public sealed record AddReadingCommand(
    string VesselId,
    string SeriesId,
    AddReadingRequest? Request
);

public sealed record CorrectLatestCommand(
    string VesselId,
    string SeriesId,
    CorrectLatestRequest? Request
);

public sealed partial class ReadingsApi(
    IReadingsStore store,
    ReadingsRecorder recorder,
    ReadingsFeed feed,
    IReadingsUsage usage,
    IAuditLog auditLog,
    RoleGuard roleGuard,
    IRateLimiter rateLimiter,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    ILogger<ReadingsApi> logger
)
{
    // Hosts refuse a larger body unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body a readings call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 4 * 1024;

    // The public, anonymous answer; the hosts set it on success only. The
    // /api/readings rule in staticwebapp.config.json sets no header, so this
    // one stands.
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long browsers and the edge may keep the public readings answer"
    )]
    public const string PublicCacheControl = "public, max-age=60";

    // A signed-in caller's answer is never kept for anyone else.
    public const string PrivateCacheControl = "private, no-store";

    [FixedLimit(
        FixedLimitArea.Requests,
        "Readings writes one signed-in person may make per minute",
        "writes"
    )]
    public const int WritesPerMinute = 60;

    [FixedLimit(
        FixedLimitArea.Retries,
        "How long a readings audit write may run after the caller disconnects"
    )]
    public static readonly TimeSpan AuditAppendTimeout = TimeSpan.FromSeconds(
        30
    );

    private const string SeriesTarget = "series";

    public static void MarkCache(HttpResponse response, bool cacheable)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = cacheable
            ? PublicCacheControl
            : PrivateCacheControl;
    }

    // The vessel and role check every write starts with, so a host can run it
    // before reading a request body.
    public Result CheckAccess(
        NashaPrincipal principal,
        string vesselId,
        ReadingsAction action
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            action
        );
        return access.IsSuccess ? Result.Success() : access.Error;
    }

    private Result<IReadOnlySet<Role>> Authorize(
        NashaPrincipal principal,
        string vesselId,
        ReadingsAction action
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(
            principal,
            Vessels.ReadRole(vesselId)
        );
        if (vessel.IsFailure)
        {
            return vessel;
        }

        return roleGuard.RequireRole(
            principal,
            action switch
            {
                ReadingsAction.ManageSeries => Role.Owner,
                ReadingsAction.AddReading => Role.Editor,
                ReadingsAction.CorrectLatest => Role.Editor,
                _ => throw new ArgumentOutOfRangeException(nameof(action)),
            }
        );
    }

    public async Task<Result<ReadingsReadResult>> GetAsync(
        NashaPrincipal principal,
        ReadingsGetQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(query);

        IReadOnlySet<Role> roles = roleGuard.GetEffectiveRoles(principal);
        // Crew and above (a Lookout too) read the full answer.
        bool signedInRole =
            principal.IsAuthenticated
            && SeriesAudiences.CanRead(SeriesAudience.Crew, roles);
        bool isOwner =
            principal.IsAuthenticated && RoleRules.Satisfies(roles, Role.Owner);
        DateTimeOffset now = timeProvider.GetUtcNow();

        // The public answer is the one a crowd can ask for, so it is limited
        // per address like the other public routes; people with a role are
        // known and are not.
        if (
            !signedInRole
            && !rateLimiter.TryAcquire(
                RateLimitPolicies.PublicReadings,
                query.CallerAddress,
                site.CurrentValue.PublicRateLimitPerMinute,
                now
            )
        )
        {
            return Error.RateLimited(
                "Too many requests; try again in a minute."
            );
        }

        IReadOnlyList<ReadingSeries> all = await store.ListSeriesAsync(
            Vessels.Nasha,
            cancellationToken
        );
        Dictionary<string, int> runs = await RunsAsync(all, cancellationToken);
        if (!signedInRole)
        {
            return new ReadingsReadResult(
                new ReadingsResponse([
                    .. all.Where(series =>
                            series.Audience == SeriesAudience.Public
                        )
                        .Select(series => ToPublic(series, runs)),
                ]),
                Cacheable: !principal.IsAuthenticated
            );
        }

        // A series above the caller's role is absent, and 404 on its history.
        List<ReadingSeries> visible =
        [
            .. all.Where(series =>
                SeriesAudiences.CanRead(series.Audience, roles)
            ),
        ];
        ReadingsResponse body = new([
            .. visible.Select(series => ToPrivate(series, runs)),
        ])
        {
            SeenPaths = isOwner
                ?
                [
                    .. (
                        await store.GetMetaAsync(
                            Vessels.Nasha,
                            cancellationToken
                        )
                    ).Seen.Select(seen => seen.Path),
                ]
                : null,
        };
        if (query.Series is null)
        {
            return new ReadingsReadResult(body, false);
        }

        ReadingSeries? asked = visible.FirstOrDefault(series =>
            series.Id == query.Series
        );
        if (asked is null)
        {
            return Error.NotFound("The series was not found.");
        }

        Result<ReadingsGetQuery> parsed = ParseHistory(query);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        ReadingPage page = await store.ListReadingsAsync(
            BuildHistoryQuery(asked, parsed.Value),
            cancellationToken
        );
        return new ReadingsReadResult(
            body with
            {
                History = new ReadingHistoryResponse(
                    asked.Id,
                    [
                        .. page.Items.Select(reading => new ReadingResponse(
                            reading.Value,
                            reading.At,
                            reading.Source,
                            reading.Key
                        )
                        {
                            Min = reading.Min,
                            Max = reading.Max,
                        }),
                    ],
                    page.NextCursor
                ),
            },
            false
        );
    }

    public async Task<Result<SeriesWriteResult>> SaveSeriesAsync(
        NashaPrincipal principal,
        SaveSeriesCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            command.VesselId,
            ReadingsAction.ManageSeries
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!ReadingIds.IsSeriesId(command.SeriesId))
        {
            return Error.NotFound("The series was not found.");
        }

        if (command.Request is not { } request)
        {
            return MissingBody();
        }

        if (!TakeWrite(principal))
        {
            return TooManyWrites();
        }

        IReadOnlyList<ReadingSeries> all = await store.ListSeriesAsync(
            command.VesselId,
            cancellationToken
        );
        ReadingSeries? existing = all.FirstOrDefault(series =>
            series.Id == command.SeriesId
        );
        Result<ReadingSeries> built = BuildSeries(
            command,
            request,
            existing,
            all
        );
        if (built.IsFailure)
        {
            return built.Error;
        }

        ReadingSeries wanted = built.Value;
        bool created = existing is null;
        Result<ReadingSeries> saved = created
            ? await store.CreateSeriesAsync(wanted, cancellationToken)
            : await store.UpdateSeriesAsync(
                command.VesselId,
                command.SeriesId,
                current =>
                    current with
                    {
                        Name = wanted.Name,
                        Unit = wanted.Unit,
                        Category = wanted.Category,
                        Audience = wanted.Audience,
                        Feed = wanted.Feed,
                    },
                cancellationToken
            );
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        if (existing?.Feed != saved.Value.Feed)
        {
            // The boat fetches the list again when the version moves.
            await feed.RaiseVersionAsync(command.VesselId, cancellationToken);
        }

        await AppendAuditAsync(
            Entry(
                principal,
                command.VesselId,
                AuditActions.SeriesSave,
                command.SeriesId,
                ChangedFields(existing, saved.Value)
            )
        );
        return new SeriesWriteResult(ToPrivate(saved.Value), created);
    }

    public async Task<Result> DeleteSeriesAsync(
        NashaPrincipal principal,
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            ReadingsAction.ManageSeries
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        ReadingSeries? series = ReadingIds.IsSeriesId(seriesId)
            ? await store.GetSeriesAsync(vesselId, seriesId, cancellationToken)
            : null;
        if (series is null)
        {
            return Error.NotFound("The series was not found.");
        }

        if (!TakeWrite(principal))
        {
            return TooManyWrites();
        }

        int users = await usage.CountUsersAsync(
            vesselId,
            seriesId,
            cancellationToken
        );
        if (users > 0)
        {
            return Error.Busy(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"It is used by {users} maintenance job(s), so it can't be deleted."
                )
            );
        }

        Result deleted = await store.DeleteSeriesAsync(
            vesselId,
            seriesId,
            cancellationToken
        );
        if (deleted.IsFailure)
        {
            return deleted;
        }

        if (series.Feed is not null)
        {
            await feed.RaiseVersionAsync(vesselId, cancellationToken);
        }

        await AppendAuditAsync(
            Entry(principal, vesselId, AuditActions.SeriesRemove, seriesId, [])
        );
        return Result.Success();
    }

    public async Task<Result<SeriesResponse>> AddReadingAsync(
        NashaPrincipal principal,
        AddReadingCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            command.VesselId,
            ReadingsAction.AddReading
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<ReadingSeries> series = await VisibleSeriesAsync(
            command.VesselId,
            command.SeriesId,
            access.Value,
            cancellationToken
        );
        if (series.IsFailure)
        {
            return series.Error;
        }

        if (command.Request is not { } request)
        {
            return MissingBody();
        }

        if (!TakeWrite(principal))
        {
            return TooManyWrites();
        }

        Result<RecordOutcome> recorded = await recorder.AddAsync(
            command.VesselId,
            command.SeriesId,
            new ReadingInput(request.Value, request.At, ReadingSource.Manual)
            {
                AcceptLower = request.AcceptLower,
            },
            cancellationToken
        );
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        List<string> fields = ["value", "at"];
        if (recorded.Value.Decision.LowerThanLatest)
        {
            fields.Add("acceptLower");
        }

        await AppendAuditAsync(
            Entry(
                principal,
                command.VesselId,
                AuditActions.ReadingAdd,
                command.SeriesId,
                fields
            )
        );
        return ToPrivate(recorded.Value.Series);
    }

    public async Task<Result<SeriesResponse>> CorrectLatestAsync(
        NashaPrincipal principal,
        CorrectLatestCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            command.VesselId,
            ReadingsAction.CorrectLatest
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<ReadingSeries> series = await VisibleSeriesAsync(
            command.VesselId,
            command.SeriesId,
            access.Value,
            cancellationToken
        );
        if (series.IsFailure)
        {
            return series.Error;
        }

        if (command.Request is not { } request)
        {
            return MissingBody();
        }

        if (!TakeWrite(principal))
        {
            return TooManyWrites();
        }

        Result<ReadingSeries> corrected = await recorder.CorrectAsync(
            command.VesselId,
            command.SeriesId,
            request.Value,
            RoleRules.Satisfies(access.Value, Role.Owner),
            cancellationToken
        );
        if (corrected.IsFailure)
        {
            return corrected.Error;
        }

        // The old and the new value, as the design asks; readings hold no
        // personal data.
        string was = Format(series.Value.Latest?.Value);
        string now = Format(corrected.Value.Latest?.Value);
        await AppendAuditAsync(
            Entry(
                principal,
                command.VesselId,
                AuditActions.ReadingCorrect,
                command.SeriesId,
                ["value", $"value.old={was}", $"value.new={now}"]
            )
        );
        return ToPrivate(corrected.Value);
    }

    // A series the caller may not read does not exist for them.
    private async Task<Result<ReadingSeries>> VisibleSeriesAsync(
        string vesselId,
        string seriesId,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    )
    {
        ReadingSeries? series = ReadingIds.IsSeriesId(seriesId)
            ? await store.GetSeriesAsync(vesselId, seriesId, cancellationToken)
            : null;
        return
            series is null || !SeriesAudiences.CanRead(series.Audience, roles)
            ? Error.NotFound("The series was not found.")
            : series;
    }

    private Result<ReadingSeries> BuildSeries(
        SaveSeriesCommand command,
        SeriesRequest request,
        ReadingSeries? existing,
        IReadOnlyList<ReadingSeries> all
    )
    {
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        string name = (request.Name ?? string.Empty).Trim();
        string unit = (request.Unit ?? string.Empty).Trim();
        if (name.Length is 0 or > ReadingLimits.MaxNameLength)
        {
            errors["name"] =
            [
                $"The name must be 1 to {ReadingLimits.MaxNameLength} characters.",
            ];
        }
        else if (
            all.Any(series =>
                series.Id != command.SeriesId
                && string.Equals(
                    series.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
        {
            errors["name"] = ["Another series has that name."];
        }

        if (unit.Length is 0 or > ReadingLimits.MaxUnitLength)
        {
            errors["unit"] =
            [
                $"The unit must be 1 to {ReadingLimits.MaxUnitLength} characters.",
            ];
        }

        SeriesKind kind = request.Kind ?? existing?.Kind ?? SeriesKind.Counter;
        if (existing is not null && existing.Kind != kind)
        {
            errors["kind"] = ["The kind of a series can't change."];
        }

        if (request.Kind is { } askedKind && !Enum.IsDefined(askedKind))
        {
            errors["kind"] = ["The kind is not one of the known kinds."];
        }

        if (request.Category is { } category && !Enum.IsDefined(category))
        {
            errors["category"] = ["The category is not one of the known ones."];
        }

        if (request.Audience is { } audience && !Enum.IsDefined(audience))
        {
            errors["audience"] = ["The audience is not one of the known ones."];
        }

        if (existing is null && all.Count >= ReadingLimits.MaxSeries)
        {
            errors["name"] =
            [
                $"A vessel can have at most {ReadingLimits.MaxSeries} series.",
            ];
        }

        SeriesFeed? feed = null;
        if (request.Feed is { } asked)
        {
            string path = (asked.Path ?? string.Empty).Trim();
            if (path.Length is 0 or > ReadingLimits.MaxPathLength)
            {
                errors["feed.path"] =
                [
                    $"The path must be 1 to {ReadingLimits.MaxPathLength} characters.",
                ];
            }
            else if (
                all.Any(series =>
                    series.Id != command.SeriesId && series.Feed?.Path == path
                )
            )
            {
                errors["feed.path"] = ["Another series reads that path."];
            }

            if (
                !double.IsFinite(asked.Scale)
                || asked.Scale == 0
                || !double.IsFinite(asked.Offset)
            )
            {
                errors["feed.scale"] =
                [
                    "The scale must be a number other than 0, and the offset a number.",
                ];
            }

            feed = new SeriesFeed(path, asked.Scale, asked.Offset);
        }

        if (errors.Count > 0)
        {
            return Error.Validation(errors);
        }

        return existing is null
            ? new ReadingSeries(
                command.VesselId,
                command.SeriesId,
                name,
                kind,
                unit,
                timeProvider.GetUtcNow()
            )
            {
                Category = request.Category ?? SeriesCategory.Other,
                Audience = request.Audience ?? SeriesAudience.Crew,
                Feed = feed,
            }
            : existing with
            {
                Name = name,
                Unit = unit,
                Category = request.Category ?? existing.Category,
                Audience = request.Audience ?? existing.Audience,
                Feed = feed,
            };
    }

    private static SeriesResponse ToPublic(
        ReadingSeries series,
        IReadOnlyDictionary<string, int> runs
    ) =>
        new(
            series.Id,
            series.Name,
            series.Kind,
            series.Unit,
            series.Category,
            series.Latest?.Value,
            series.Latest?.At,
            series.Latest?.Source
        )
        {
            RunsLast24Hours = runs.TryGetValue(series.Id, out int count)
                ? count
                : null,
        };

    private static SeriesResponse ToPrivate(
        ReadingSeries series,
        IReadOnlyDictionary<string, int>? runs = null
    ) =>
        ToPublic(series, runs ?? new Dictionary<string, int>()) with
        {
            Audience = series.Audience,
            Key = series.Latest?.Key,
            Feed = series.Feed is { } feed
                ? new FeedResponse(feed.Path, feed.Scale, feed.Offset)
                : null,
        };

    private Result<ReadingsGetQuery> ParseHistory(ReadingsGetQuery query)
    {
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        if (query.From is not null && !TryParseTime(query.From, out _))
        {
            errors[ReadingsRoutes.FromParameter] = ["Use a date and time."];
        }

        if (query.To is not null && !TryParseTime(query.To, out _))
        {
            errors[ReadingsRoutes.ToParameter] = ["Use a date and time."];
        }

        if (
            query.Cursor is not null
            && !ReadingCursor.TryDecode(query.Cursor, out _, out _)
        )
        {
            errors[ReadingsRoutes.CursorParameter] =
            [
                "That cursor is not valid.",
            ];
        }

        if (
            query.Limit is not null
            && !(
                int.TryParse(
                    query.Limit,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int limit
                ) && limit is >= 1 and <= ReadingLimits.MaxHistoryItems
            )
        )
        {
            errors[ReadingsRoutes.LimitParameter] =
            [
                $"The limit is 1 to {ReadingLimits.MaxHistoryItems}.",
            ];
        }

        return errors.Count > 0 ? Error.Validation(errors) : query;
    }

    // How many runs of each event series started in the last 24 hours.
    private async Task<Dictionary<string, int>> RunsAsync(
        IEnumerable<ReadingSeries> all,
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, int> runs = new(StringComparer.Ordinal);
        DateTimeOffset since = timeProvider.GetUtcNow().AddHours(-24);
        foreach (
            ReadingSeries series in all.Where(series =>
                series.Kind == SeriesKind.Event
            )
        )
        {
            runs[series.Id] = (
                await store.ListReadingsAsync(
                    new ReadingsQuery(series.VesselId, series.Id)
                    {
                        From = since,
                    },
                    cancellationToken
                )
            )
                .Items
                .Count;
        }

        return runs;
    }

    private static ReadingsQuery BuildHistoryQuery(
        ReadingSeries series,
        ReadingsGetQuery query
    )
    {
        TryParseTime(query.From, out DateTimeOffset? from);
        TryParseTime(query.To, out DateTimeOffset? to);
        return new ReadingsQuery(Vessels.Nasha, series.Id)
        {
            Points = series.Kind == SeriesKind.Gauge,
            From = from,
            To = to,
            After = query.Cursor,
            Limit = query.Limit is null
                ? ReadingLimits.MaxHistoryItems
                : int.Parse(query.Limit, CultureInfo.InvariantCulture),
        };
    }

    private static bool TryParseTime(string? text, out DateTimeOffset? value)
    {
        value = null;
        if (text is null)
        {
            return true;
        }

        if (
            DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsed
            )
        )
        {
            value = parsed.ToUniversalTime();
            return true;
        }

        return false;
    }

    private bool TakeWrite(NashaPrincipal principal) =>
        rateLimiter.TryAcquire(
            RateLimitPolicies.ReadingsWrite,
            principal.User?.Value,
            WritesPerMinute,
            timeProvider.GetUtcNow()
        );

    private static Error TooManyWrites() =>
        Error.RateLimited("Too many changes; try again in a minute.");

    private static IReadOnlyList<string> ChangedFields(
        ReadingSeries? before,
        ReadingSeries after
    )
    {
        if (before is null)
        {
            return after.Feed is null
                ? ["name", "kind", "unit", "category", "audience"]
                : ["name", "kind", "unit", "category", "audience", "feed"];
        }

        List<string> fields = [];
        if (before.Name != after.Name)
        {
            fields.Add("name");
        }

        if (before.Unit != after.Unit)
        {
            fields.Add("unit");
        }

        if (before.Category != after.Category)
        {
            fields.Add("category");
        }

        if (before.Audience != after.Audience)
        {
            fields.Add("audience");
        }

        if (before.Feed != after.Feed)
        {
            fields.Add("feed");
        }

        return fields;
    }

    private AuditEntry Entry(
        NashaPrincipal principal,
        string vesselId,
        string action,
        string seriesId,
        IReadOnlyList<string> fields
    ) =>
        new(
            timeProvider.GetUtcNow(),
            principal.User?.Value
                ?? throw new InvalidOperationException(
                    "A write reached the store without a signed-in actor."
                ),
            vesselId,
            action,
            SeriesTarget,
            seriesId,
            fields
        );

    // The write has happened, but a change that can't be audited must not look
    // successful, so this rethrows (a 500).
    private async Task AppendAuditAsync(AuditEntry entry)
    {
        using CancellationTokenSource timeout = new(
            AuditAppendTimeout,
            timeProvider
        );
        try
        {
            await auditLog.AppendAsync(entry, timeout.Token);
        }
        catch (Exception exception)
        {
            LogAuditFailed(logger, exception, entry.Action, entry.TargetId);
            throw;
        }
    }

    private static string Format(double? value) =>
        value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "none";

    private static Error MissingBody() =>
        Error.Validation("The request needs a body.");

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Readings: the audit append failed after a successful {Action} of series {SeriesId}"
    )]
    private static partial void LogAuditFailed(
        ILogger logger,
        Exception exception,
        string action,
        string seriesId
    );
}
