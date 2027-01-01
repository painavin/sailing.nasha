/*
 * Module Name
 *
 *      AuditSearchContractFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 2
 *
 * Abstract
 *
 *      What every audit store answers the same way: newest first, each
 *      filter, the cursor across pages, the limits, a bad filter or cursor
 *      refused, and the vessels apart. Run for the in-memory list and for
 *      SQLite.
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
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public abstract class AuditSearchContractFacts
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _day = new(
        2026,
        12,
        8,
        9,
        0,
        0,
        TimeSpan.Zero
    );

    private const string Project = "p1";

    private const string Owner = "aaaaaaaa-0000-4000-8000-000000000001";

    protected abstract (IAuditLog Log, IAuditSearch Search) NewStore();

    private static AuditEntry Entry(
        int minutes,
        string action = AuditActions.ProjectUpdate,
        string targetType = "project",
        string targetId = Project,
        string? parentId = null,
        string actor = Owner,
        string vessel = Vessels.Nasha
    ) =>
        new(
            _day.AddMinutes(minutes),
            actor,
            vessel,
            action,
            targetType,
            targetId,
            ["status"]
        )
        {
            ParentId = parentId,
        };

    private async Task<IAuditSearch> SeededAsync(params AuditEntry[] entries)
    {
        (IAuditLog log, IAuditSearch search) = NewStore();
        foreach (AuditEntry entry in entries)
        {
            await log.AppendAsync(entry, _none);
        }

        return search;
    }

    private static async Task<AuditPage> PageAsync(
        IAuditSearch search,
        AuditQuery query
    )
    {
        Result<AuditPage> page = await search.SearchAsync(query, _none);
        Assert.True(page.IsSuccess, page.Error?.Message);
        return page.Value;
    }

    private static string[] Targets(AuditPage page) =>
        [.. page.Records.Select(record => record.Entry.TargetId)];

    [Fact]
    public async Task EntriesComeNewestFirstWhateverTheOrderTheyWereWritten()
    {
        IAuditSearch search = await SeededAsync(
            Entry(5, targetId: "b"),
            Entry(30, targetId: "d"),
            Entry(1, targetId: "a"),
            Entry(10, targetId: "c")
        );

        AuditPage page = await PageAsync(search, new AuditQuery(Vessels.Nasha));

        Assert.Equal(["d", "c", "b", "a"], Targets(page));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task AnEmptyLogAnswersAnEmptyPageAndNoCursor()
    {
        IAuditSearch search = await SeededAsync();

        AuditPage page = await PageAsync(search, new AuditQuery(Vessels.Nasha));

        Assert.Empty(page.Records);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task AnEntryComesBackWithEveryFieldIncludingItsProject()
    {
        IAuditSearch search = await SeededAsync(
            Entry(
                3,
                AuditActions.NoteCreate,
                "note",
                "n1",
                parentId: Project
            ) with
            {
                ChangedFields = ["text", "cost"],
            }
        );

        AuditRecord record = Assert.Single(
            (await PageAsync(search, new AuditQuery(Vessels.Nasha))).Records
        );

        Assert.False(string.IsNullOrEmpty(record.EntryId));
        Assert.Equal(_day.AddMinutes(3), record.Entry.At);
        Assert.Equal(Owner, record.Entry.Actor);
        Assert.Equal(AuditActions.NoteCreate, record.Entry.Action);
        Assert.Equal("note", record.Entry.TargetType);
        Assert.Equal("n1", record.Entry.TargetId);
        Assert.Equal(Project, record.Entry.ParentId);
        Assert.Equal(["text", "cost"], record.Entry.ChangedFields);
    }

    [Fact]
    public async Task AnEntryWithNoProjectHasANullParent()
    {
        IAuditSearch search = await SeededAsync(Entry(1));

        AuditRecord record = Assert.Single(
            (await PageAsync(search, new AuditQuery(Vessels.Nasha))).Records
        );

        Assert.Null(record.Entry.ParentId);
    }

    [Fact]
    public async Task EachFilterNarrowsTheAnswer()
    {
        IAuditSearch search = await SeededAsync(
            Entry(1, AuditActions.ProjectCreate, targetId: "p1"),
            Entry(2, AuditActions.ProjectUpdate, targetId: "p1"),
            Entry(3, AuditActions.ProjectUpdate, targetId: "p2"),
            Entry(4, AuditActions.NoteCreate, "note", "n1", parentId: "p1"),
            Entry(
                5,
                AuditActions.TaskUpdate,
                "task",
                "t1",
                parentId: "p1",
                actor: "system"
            )
        );
        AuditQuery all = new(Vessels.Nasha);

        Assert.Equal(
            ["p2"],
            Targets(await PageAsync(search, all with { TargetId = "p2" }))
        );
        Assert.Equal(
            ["p1", "p1"],
            Targets(
                await PageAsync(
                    search,
                    all with
                    {
                        TargetType = "project",
                        TargetId = "p1",
                    }
                )
            )
        );
        Assert.Equal(
            ["t1", "n1"],
            Targets(await PageAsync(search, all with { ParentId = "p1" }))
        );
        Assert.Equal(
            ["p1"],
            Targets(
                await PageAsync(
                    search,
                    all with
                    {
                        Action = AuditActions.ProjectCreate,
                    }
                )
            )
        );
        Assert.Equal(
            ["t1"],
            Targets(await PageAsync(search, all with { Actor = "system" }))
        );
        Assert.Equal(
            ["t1"],
            Targets(
                await PageAsync(search, all with { ActionPrefix = "task." })
            )
        );
        Assert.Equal(
            ["n1"],
            Targets(
                await PageAsync(search, all with { ActionPrefix = "note." })
            )
        );
    }

    [Fact]
    public async Task ActionPrefixTakesEveryActionOfAKindAndTreatsWildcardsAsText()
    {
        IAuditSearch search = await SeededAsync(
            Entry(1, AuditActions.NoteCreate, "note", "n1"),
            Entry(2, AuditActions.NoteAttachmentAdd, "note", "n2"),
            Entry(3, AuditActions.TaskCreate, "task", "t1")
        );
        AuditQuery all = new(Vessels.Nasha);

        Assert.Equal(
            ["n2", "n1"],
            Targets(
                await PageAsync(search, all with { ActionPrefix = "note." })
            )
        );
        Assert.Empty(
            (await PageAsync(search, all with { ActionPrefix = "%" })).Records
        );
        Assert.Empty(
            (
                await PageAsync(search, all with { ActionPrefix = "note_" })
            ).Records
        );
    }

    [Fact]
    public async Task RelatedToFindsTheProjectAndItsNotesTasksAndAttachments()
    {
        IAuditSearch search = await SeededAsync(
            Entry(1, AuditActions.ProjectUpdate, targetId: "p1"),
            Entry(2, AuditActions.NoteCreate, "note", "n1", parentId: "p1"),
            Entry(
                3,
                AuditActions.NoteAttachmentAdd,
                "note",
                "n1",
                parentId: "p1"
            ),
            Entry(4, AuditActions.TaskUpdate, "task", "t1", parentId: "p1"),
            Entry(5, AuditActions.ProjectUpdate, targetId: "p2"),
            Entry(6, AuditActions.NoteCreate, "note", "n9", parentId: "p2")
        );

        AuditPage page = await PageAsync(
            search,
            new AuditQuery(Vessels.Nasha) { RelatedTo = "p1" }
        );

        Assert.Equal(["t1", "n1", "n1", "p1"], Targets(page));
    }

    [Fact]
    public async Task TheTimeRangeIncludesBothEnds()
    {
        IAuditSearch search = await SeededAsync(
            Entry(0, targetId: "a"),
            Entry(10, targetId: "b"),
            Entry(20, targetId: "c"),
            Entry(30, targetId: "d")
        );

        AuditPage page = await PageAsync(
            search,
            new AuditQuery(Vessels.Nasha)
            {
                From = _day.AddMinutes(10),
                To = _day.AddMinutes(20),
            }
        );

        Assert.Equal(["c", "b"], Targets(page));
    }

    [Fact]
    public async Task TheTimeRangeIsInUtcWhateverOffsetTheCallerUses()
    {
        IAuditSearch search = await SeededAsync(
            Entry(0, targetId: "a"),
            Entry(60, targetId: "b")
        );

        AuditPage page = await PageAsync(
            search,
            new AuditQuery(Vessels.Nasha)
            {
                From = _day.AddMinutes(30).ToOffset(TimeSpan.FromHours(-5)),
            }
        );

        Assert.Equal(["b"], Targets(page));
    }

    [Fact]
    public async Task EachVesselSeesOnlyItsOwnEntries()
    {
        IAuditSearch search = await SeededAsync(
            Entry(1, targetId: "boat"),
            Entry(2, targetId: "simulated", vessel: Vessels.Sim)
        );

        Assert.Equal(
            ["boat"],
            Targets(await PageAsync(search, new AuditQuery(Vessels.Nasha)))
        );
        Assert.Equal(
            ["simulated"],
            Targets(await PageAsync(search, new AuditQuery(Vessels.Sim)))
        );
    }

    [Fact]
    public async Task PagesFollowOneAnotherWithNothingMissingOrRepeated()
    {
        // Seven entries, three of them in the same millisecond.
        IAuditSearch search = await SeededAsync(
            Entry(1, targetId: "e1"),
            Entry(2, targetId: "e2"),
            Entry(3, targetId: "e3"),
            Entry(3, targetId: "e3b"),
            Entry(3, targetId: "e3c"),
            Entry(4, targetId: "e4"),
            Entry(5, targetId: "e5")
        );
        List<string> seen = [];
        string? cursor = null;
        int pages = 0;

        do
        {
            AuditPage page = await PageAsync(
                search,
                new AuditQuery(Vessels.Nasha) { PageSize = 3, Cursor = cursor }
            );
            seen.AddRange(Targets(page));
            cursor = page.NextCursor;
            pages++;
            Assert.True(pages <= 3, "The cursor never ended.");
        } while (cursor is not null);

        Assert.Equal(3, pages);
        Assert.Equal(7, seen.Count);
        Assert.Equal(7, seen.Distinct().Count());
        Assert.Equal("e5", seen[0]);
        Assert.Equal("e1", seen[^1]);
    }

    [Fact]
    public async Task AFullLastPageHasNoCursor()
    {
        IAuditSearch search = await SeededAsync(Entry(1), Entry(2));

        AuditPage page = await PageAsync(
            search,
            new AuditQuery(Vessels.Nasha) { PageSize = 2 }
        );

        Assert.Equal(2, page.Records.Count);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task TheCursorKeepsTheFiltersAppliedToTheNextPage()
    {
        IAuditSearch search = await SeededAsync(
            Entry(1, targetId: "p1"),
            Entry(2, targetId: "p2"),
            Entry(3, targetId: "p1"),
            Entry(4, targetId: "p1")
        );
        AuditQuery first = new(Vessels.Nasha) { TargetId = "p1", PageSize = 2 };

        AuditPage one = await PageAsync(search, first);
        AuditPage two = await PageAsync(
            search,
            first with
            {
                Cursor = one.NextCursor,
            }
        );

        Assert.Equal(2, one.Records.Count);
        Assert.NotNull(one.NextCursor);
        Assert.Single(two.Records);
        Assert.Null(two.NextCursor);
    }

    [Fact]
    public async Task TheDefaultPageIsAtTheNamedSizeAndTheMostIsRefusedAbove()
    {
        IAuditSearch search = await SeededAsync();

        Assert.Equal(
            AuditLimits.DefaultSearchPageSize,
            new AuditQuery(Vessels.Nasha).PageSize
        );
        Assert.True(
            AuditLimits.DefaultSearchPageSize <= AuditLimits.MaxSearchPageSize
        );
        await PageAsync(
            search,
            new AuditQuery(Vessels.Nasha)
            {
                PageSize = AuditLimits.MaxSearchPageSize,
            }
        );
        await AssertRefusedAsync(
            search,
            new AuditQuery(Vessels.Nasha)
            {
                PageSize = AuditLimits.MaxSearchPageSize + 1,
            },
            "pageSize"
        );
    }

    [Theory]
    [InlineData("not a cursor")]
    [InlineData("AAAA")]
    [InlineData("")]
    public async Task ABadCursorIsRefusedNotIgnored(string cursor)
    {
        IAuditSearch search = await SeededAsync(Entry(1));

        await AssertRefusedAsync(
            search,
            new AuditQuery(Vessels.Nasha) { Cursor = cursor },
            "cursor"
        );
    }

    [Fact]
    public async Task BadFiltersAreRefusedWithTheFieldNamed()
    {
        IAuditSearch search = await SeededAsync(Entry(1));
        AuditQuery all = new(Vessels.Nasha);

        await AssertRefusedAsync(search, all with { PageSize = 0 }, "pageSize");
        await AssertRefusedAsync(
            search,
            all with
            {
                From = _day.AddHours(1),
                To = _day,
            },
            "from"
        );
        await AssertRefusedAsync(
            search,
            all with
            {
                Action = "a",
                ActionPrefix = "b",
            },
            "action"
        );
        await AssertRefusedAsync(
            search,
            all with
            {
                TargetId = string.Empty,
            },
            "targetId"
        );
        await AssertRefusedAsync(
            search,
            all with
            {
                Actor = new string('x', AuditLimits.MaxTargetIdLength + 1),
            },
            "actor"
        );
        await AssertRefusedAsync(
            search,
            new AuditQuery("no-such-vessel"),
            "vessel"
        );
    }

    private static async Task AssertRefusedAsync(
        IAuditSearch search,
        AuditQuery query,
        string field
    )
    {
        Result<AuditPage> page = await search.SearchAsync(query, _none);

        Assert.True(page.IsFailure);
        Assert.Equal(ErrorKind.Validation, page.Error?.Kind);
        Assert.Contains(
            field,
            page.Error!.FieldErrors?.Keys ?? [],
            StringComparer.OrdinalIgnoreCase
        );
    }
}

public sealed class InMemoryAuditSearchFacts : AuditSearchContractFacts
{
    protected override (IAuditLog Log, IAuditSearch Search) NewStore()
    {
        InMemoryAuditLog log = new();
        return (log, log);
    }
}

public sealed class SqliteAuditSearchFacts
    : AuditSearchContractFacts,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    protected override (IAuditLog Log, IAuditSearch Search) NewStore()
    {
        SqliteAuditLog log = new(_file.NewDatabase());
        return (log, log);
    }
}
