/*
 * Module Name
 *
 *      AuditSearchApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      GET /api/audit: a 404 for every role below Owner and for a caller who
 *      is not signed in, before anything is read; the Owner's filters parsed
 *      and bounded, a bad one a 400; the read itself leaves no audit entry.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class AuditSearchApiFacts
{
    private static readonly DateTimeOffset _day = new(
        2026,
        12,
        8,
        9,
        0,
        0,
        TimeSpan.Zero
    );

    private static NashaPrincipal Caller(Role role) =>
        ApiHarness.SignedIn(Guid.NewGuid(), role);

    private static async Task<InMemoryAuditLog> SeededAsync()
    {
        InMemoryAuditLog log = new();
        AuditEntry project = new(
            _day,
            "aaaaaaaa-0000-4000-8000-000000000001",
            Vessels.Nasha,
            AuditActions.ProjectUpdate,
            "project",
            "p1",
            ["status"]
        );
        await log.AppendAsync(project, default);
        await log.AppendAsync(
            project with
            {
                At = _day.AddMinutes(5),
                Action = AuditActions.NoteCreate,
                TargetType = "note",
                TargetId = "n1",
                ChangedFields = ["text"],
                ParentId = "p1",
            },
            default
        );
        await log.AppendAsync(
            project with
            {
                At = _day.AddMinutes(9),
                Actor = "system",
                TargetId = "p2",
            },
            default
        );
        return log;
    }

    [Theory]
    [InlineData(Role.Guest)]
    [InlineData(Role.Crew)]
    [InlineData(Role.Lookout)]
    [InlineData(Role.Editor)]
    public async Task EveryRoleBelowOwnerGetsANotFoundAndNothingIsRead(
        Role role
    )
    {
        SpySearch spy = new();
        AuditSearchApi api = new(spy, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(role),
            new AuditSearchRequest(),
            default
        );

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
        Assert.Equal(404, ApiProblems.StatusCodeFor(answer.Error!, true));
        Assert.Equal(0, spy.Calls);
    }

    [Fact]
    public async Task ACallerWhoIsNotSignedInGetsANotFoundNotASignInPrompt()
    {
        SpySearch spy = new();
        AuditSearchApi api = new(spy, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            new NashaPrincipal(),
            new AuditSearchRequest(),
            default
        );

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
        Assert.Equal(404, ApiProblems.StatusCodeFor(answer.Error!, false));
        Assert.Equal(0, spy.Calls);
    }

    [Fact]
    public async Task ABadFilterFromANonOwnerIsStillANotFoundNeverA400()
    {
        SpySearch spy = new();
        AuditSearchApi api = new(spy, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(Role.Editor),
            new AuditSearchRequest { PageSize = "abc", From = "nonsense" },
            default
        );

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
    }

    [Fact]
    public async Task TheOwnerGetsNewestFirstWithTheProjectAndTheFieldNames()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest(),
            default
        );

        Assert.True(answer.IsSuccess);
        Assert.Equal(
            ["p2", "n1", "p1"],
            answer.Value.Entries.Select(entry => entry.TargetId)
        );
        AuditEntryResponse note = answer.Value.Entries[1];
        Assert.Equal(AuditActions.NoteCreate, note.Action);
        Assert.Equal("p1", note.ParentId);
        Assert.Equal(["text"], note.ChangedFields);
        Assert.Equal(_day.AddMinutes(5), note.At);
        Assert.Equal("aaaaaaaa-0000-4000-8000-000000000001", note.Actor);
        Assert.Equal("system", answer.Value.Entries[0].Actor);
        Assert.Null(answer.Value.NextCursor);
    }

    [Fact]
    public async Task ReadingTheLogLeavesNoAuditEntry()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());
        int before = log.Entries.Count;

        await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest(),
            default
        );

        Assert.Equal(before, log.Entries.Count);
    }

    [Fact]
    public async Task RelatedToFindsAProjectAndItsChildren()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest { RelatedTo = "p1" },
            default
        );

        Assert.Equal(
            ["n1", "p1"],
            answer.Value.Entries.Select(entry => entry.TargetId)
        );
    }

    [Fact]
    public async Task TimesAreIso8601AndATimeWithNoOffsetIsUtc()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest
            {
                From = "2026-12-08T09:03:00",
                To = "2026-12-08T04:08:00-05:00",
            },
            default
        );

        Assert.Equal(
            ["n1"],
            answer.Value.Entries.Select(entry => entry.TargetId)
        );
    }

    [Fact]
    public async Task APageSizeAndCursorWalkThroughTheLog()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());

        Result<AuditSearchResponse> one = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest { PageSize = "2" },
            default
        );
        Result<AuditSearchResponse> two = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest
            {
                PageSize = "2",
                Cursor = one.Value.NextCursor,
            },
            default
        );

        Assert.Equal(2, one.Value.Entries.Count);
        Assert.NotNull(one.Value.NextCursor);
        Assert.Equal(["p1"], two.Value.Entries.Select(entry => entry.TargetId));
        Assert.Null(two.Value.NextCursor);
    }

    [Fact]
    public async Task AnEmptyQueryValueMeansNotGiven()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest
            {
                Action = "",
                TargetId = "",
                From = "",
                PageSize = "",
                Cursor = "",
            },
            default
        );

        Assert.Equal(3, answer.Value.Entries.Count);
    }

    [Theory]
    [InlineData("pageSize", "abc")]
    [InlineData("pageSize", "-1")]
    [InlineData("pageSize", "0")]
    [InlineData("pageSize", "201")]
    [InlineData("from", "yesterday")]
    [InlineData("to", "2026-13-45")]
    [InlineData("cursor", "garbage")]
    public async Task TheOwnersBadValueIsA400NamingTheField(
        string field,
        string value
    )
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());
        AuditSearchRequest request = field switch
        {
            "pageSize" => new() { PageSize = value },
            "from" => new() { From = value },
            "to" => new() { To = value },
            _ => new() { Cursor = value },
        };

        Result<AuditSearchResponse> answer = await api.SearchAsync(
            Caller(Role.Owner),
            request,
            default
        );

        Assert.Equal(ErrorKind.Validation, answer.Error?.Kind);
        Assert.Equal(400, ApiProblems.StatusCodeFor(answer.Error!, true));
        Assert.Contains(field, answer.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task FromAfterToAndBothActionFormsAreA400()
    {
        InMemoryAuditLog log = await SeededAsync();
        AuditSearchApi api = new(log, new RoleGuard());

        Result<AuditSearchResponse> reversed = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest
            {
                From = "2026-12-09T00:00:00Z",
                To = "2026-12-08T00:00:00Z",
            },
            default
        );
        Result<AuditSearchResponse> both = await api.SearchAsync(
            Caller(Role.Owner),
            new AuditSearchRequest { Action = "a.b", ActionPrefix = "a." },
            default
        );

        Assert.Equal(ErrorKind.Validation, reversed.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, both.Error?.Kind);
    }

    [Fact]
    public void TheOnlyRouteIsAReadOnlyGetAtApiAudit()
    {
        Assert.Equal("audit", AuditRoutes.Search);
        Assert.Equal(
            ["SearchAsync"],
            typeof(AuditSearchApi)
                .GetMethods()
                .Where(method => method.DeclaringType == typeof(AuditSearchApi))
                .Select(method => method.Name)
                .Where(name => name.EndsWith("Async", StringComparison.Ordinal))
        );
    }

    private sealed class SpySearch : IAuditSearch
    {
        public int Calls { get; private set; }

        public Task<Result<AuditPage>> SearchAsync(
            AuditQuery query,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return Task.FromResult<Result<AuditPage>>(new AuditPage([], null));
        }
    }
}
