/*
 * Module Name
 *
 *      LogbookApiFacts.Search.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      LogbookApi search facts: the match rule, what is and is not searched,
 *      Money never matched or returned, the limits and the rate limit (part of
 *      LogbookApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Search ----

    private static async Task<Versioned<Project>> AddProjectAsync(
        F fixture,
        string title,
        Func<Project, Project>? change = null,
        string vesselId = Vessels.Nasha
    )
    {
        Project project = new(
            LogbookIds.NewId(),
            vesselId,
            title,
            null,
            "Plumbing",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            null,
            F.Stamp(F.OwnerId, F.Now.AddDays(-5))
        );
        return (
            await fixture.Store.CreateProjectAsync(
                change?.Invoke(project) ?? project,
                None
            )
        ).Value;
    }

    private static async Task AddTaskAsync(
        F fixture,
        Project project,
        string name,
        string? notes = null
    ) =>
        await fixture.Store.CreateTaskAsync(
            new ProjectTask(
                LogbookIds.NewId(),
                project.VesselId,
                project.Id,
                name,
                ProjectTaskStatus.ToDo,
                null,
                null,
                notes,
                F.Stamp(F.OwnerId, F.Now)
            ),
            None
        );

    private static async Task AddNoteAsync(
        F fixture,
        Project project,
        string text,
        decimal? cost = null,
        params NoteAttachment[] attachments
    ) =>
        await fixture.Store.CreateNoteAsync(
            new ProjectNote(
                LogbookIds.NewId(),
                project.VesselId,
                project.Id,
                text,
                F.Now,
                attachments,
                Role.Owner,
                F.Stamp(F.OwnerId, F.Now)
            )
            {
                Cost = cost,
            },
            None
        );

    private static async Task<LogbookSearchResponse> SearchAsync(
        F fixture,
        string? q,
        LogbookCaller caller = LogbookCaller.Crew,
        string vessel = Vessels.Nasha
    )
    {
        Result<LogbookSearchResponse> result = await fixture.Api.SearchAsync(
            F.As(caller),
            new SearchLogbookQuery(vessel, q),
            None
        );
        return result.Value;
    }

    private static List<string> TitlesOf(LogbookSearchResponse response) =>
        [.. response.Results.Select(result => result.Item.Project.Title)];

    [Fact]
    public async Task EveryWordMustBeFoundButAWordMayBeInADifferentPartOfTheSameProject()
    {
        F fixture = new();
        Versioned<Project> engine = await AddProjectAsync(
            fixture,
            "Engine service"
        );
        await AddTaskAsync(fixture, engine.Value, "Change the oil filter");
        await AddNoteAsync(
            fixture,
            engine.Value,
            "Impeller was worn; ordered a spare from Yanmar."
        );
        Versioned<Project> sails = await AddProjectAsync(
            fixture,
            "Sail repair"
        );
        await AddNoteAsync(fixture, sails.Value, "Genoa oil stain");

        LogbookSearchResponse both = await SearchAsync(
            fixture,
            "engine OIL yanmar"
        );
        LogbookSearchResponse onlyOne = await SearchAsync(fixture, "oil");
        LogbookSearchResponse missing = await SearchAsync(
            fixture,
            "engine genoa"
        );

        LogbookSearchResultResponse found = Assert.Single(both.Results);
        Assert.Equal(engine.Value.Id, found.Item.Project.Id);
        Assert.Equal(
            [
                LogbookSearchSource.Project,
                LogbookSearchSource.Task,
                LogbookSearchSource.Note,
            ],
            found.MatchedIn
        );
        Assert.Equal(2, onlyOne.Total);
        Assert.Empty(missing.Results);
        Assert.False(missing.Truncated);
    }

    [Fact]
    public async Task MatchedInNamesOnlyTheSourcesWhereAWordWasFound()
    {
        F fixture = new();
        Versioned<Project> project = await AddProjectAsync(
            fixture,
            "Rigging check",
            item =>
                item with
                {
                    Description = "Standing rigging",
                    BlockedReason = "Waiting on the rigger",
                }
        );
        await AddTaskAsync(
            fixture,
            project.Value,
            "Order shackles",
            "Two 10 mm"
        );
        await AddNoteAsync(fixture, project.Value, "Rigger came by.");

        Assert.Equal(
            [LogbookSearchSource.Project, LogbookSearchSource.Note],
            (await SearchAsync(fixture, "rigger")).Results[0].MatchedIn
        );
        Assert.Equal(
            [LogbookSearchSource.Task],
            (await SearchAsync(fixture, "shackles 10")).Results[0].MatchedIn
        );
        Assert.Equal(
            [LogbookSearchSource.Project],
            (await SearchAsync(fixture, "standing")).Results[0].MatchedIn
        );
        Assert.Equal(
            [LogbookSearchSource.Project],
            (await SearchAsync(fixture, "plumbing")).Results[0].MatchedIn
        );
        Assert.Contains(
            "\"matchedIn\":[\"Project\",\"Note\"]",
            JsonSerializer.Serialize(
                await SearchAsync(fixture, "rigger"),
                _web
            ),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("ENGINE")]
    [InlineData("gin")]
    [InlineData("  engine   SERVICE ")]
    [InlineData("service\tengine")]
    public async Task TheMatchIsCaseInsensitiveASubstringInAnyOrderAndWhitespaceIsTrimmed(
        string query
    )
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Engine service");

        Assert.Single((await SearchAsync(fixture, query)).Results);
    }

    [Fact]
    public async Task NoAccentFoldingAndNoFuzziness()
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Café table varnish");

        Assert.Empty((await SearchAsync(fixture, "cafe")).Results);
        Assert.Single((await SearchAsync(fixture, "CAFÉ")).Results);
        Assert.Empty((await SearchAsync(fixture, "varnsh")).Results);
    }

    [Fact]
    public async Task CompleteAndCancelledProjectsAreSearchedToo()
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Winch service done", item =>
            item with
            {
                Status = ProjectStatus.Complete,
                CompletedDate = F.Now,
            }
        );
        await AddProjectAsync(fixture, "Winch cover dropped", item =>
            item with
            {
                Status = ProjectStatus.Cancelled,
            }
        );
        await AddProjectAsync(fixture, "Winch handle", item =>
            item with
            {
                Status = ProjectStatus.Active,
            }
        );

        Assert.Equal(3, (await SearchAsync(fixture, "winch")).Total);
    }

    [Fact]
    public async Task ResultsRunLatestUpdateFirstWithTheIdBreakingATie()
    {
        F fixture = new();
        DateTimeOffset tie = F.Now.AddDays(-2);
        Versioned<Project> oldest = await AddProjectAsync(
            fixture,
            "Winch oldest",
            item => item with { Stamp = F.Stamp(F.OwnerId, F.Now.AddDays(-9)) }
        );
        Versioned<Project> tieLow = await AddProjectAsync(
            fixture,
            "Winch tie low",
            item =>
                item with
                {
                    Id = new string('1', 32),
                    Stamp = F.Stamp(F.OwnerId, tie),
                }
        );
        Versioned<Project> tieHigh = await AddProjectAsync(
            fixture,
            "Winch tie high",
            item =>
                item with
                {
                    Id = new string('f', 32),
                    Stamp = F.Stamp(F.OwnerId, tie),
                }
        );
        Versioned<Project> newest = await AddProjectAsync(
            fixture,
            "Winch newest",
            item => item with { Stamp = F.Stamp(F.OwnerId, F.Now) }
        );

        LogbookSearchResponse response = await SearchAsync(fixture, "winch");

        Assert.Equal(
            [
                newest.Value.Id,
                tieHigh.Value.Id,
                tieLow.Value.Id,
                oldest.Value.Id,
            ],
            response.Results.Select(result => result.Item.Project.Id)
        );
    }

    [Fact]
    public async Task EachResultIsTheSameItemTheProjectListDraws()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Crew,
                LogbookCaller.Editor,
            }
        )
        {
            ProjectListItemResponse listed = Assert.Single(
                (
                    await fixture.Api.ListProjectsAsync(
                        F.As(caller),
                        new ListProjectsQuery(Vessels.Nasha),
                        None
                    )
                ).Value.AllItems()
            );
            LogbookSearchResultResponse searched = Assert.Single(
                (await SearchAsync(fixture, "rigging", caller)).Results
            );

            Assert.Equal(
                JsonSerializer.Serialize(listed, _web),
                JsonSerializer.Serialize(searched.Item, _web)
            );
            Assert.Equal(seed.Project.Value.Id, searched.Item.Project.Id);
        }
    }

    // ---- What is not searched ----

    [Fact]
    public async Task MoneyIsNeverSearchedOrReturnedWhateverTheRole()
    {
        F fixture = new();
        await fixture.SeedAsync();
        Versioned<Project> project = await AddProjectAsync(
            fixture,
            "Anchor chain",
            item => item with { Money = new ProjectMoney(98765.43m, "EUR") }
        );
        await AddNoteAsync(
            fixture,
            project.Value,
            "Bought the chain.",
            cost: 4242.42m
        );

        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Crew,
                LogbookCaller.Editor,
                LogbookCaller.Owner,
            }
        )
        {
            foreach (
                string probe in new[]
                {
                    "98765",
                    "4242",
                    "4321",
                    "EUR",
                    "USD",
                    "budget",
                    "cost",
                }
            )
            {
                Assert.Empty(
                    (await SearchAsync(fixture, probe, caller)).Results
                );
            }
        }

        LogbookSearchResponse crew = await SearchAsync(
            fixture,
            "chain",
            LogbookCaller.Crew
        );
        LogbookSearchResponse editor = await SearchAsync(
            fixture,
            "chain",
            LogbookCaller.Editor
        );
        Assert.Equal(
            crew.Results.Select(result => result.Item.Project.Id),
            editor.Results.Select(result => result.Item.Project.Id)
        );
        Assert.Null(Assert.Single(crew.Results).Item.Project.Money);
        Assert.Equal(
            98765.43m,
            Assert.Single(editor.Results).Item.Project.Money?.Budget
        );
        string crewJson = JsonSerializer.Serialize(crew, _web);
        Assert.DoesNotContain("98765.43", crewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("4242.42", crewJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANoteTextIsNeverInTheAnswerAndFilesAndLinkAddressesAreNotSearched()
    {
        F fixture = new();
        Versioned<Project> project = await AddProjectAsync(
            fixture,
            "Rig check"
        );
        await AddNoteAsync(
            fixture,
            project.Value,
            "Secret passphrase zebra",
            null,
            new NoteAttachment(
                "photo-1",
                NoteAttachmentKind.Photo,
                "kangaroo.jpg",
                "image/jpeg",
                10,
                false,
                NoteAttachmentStatus.Ready
            )
            {
                Caption = "wallaby caption",
                Title = "koala",
            },
            new NoteAttachment(
                "receipt-1",
                NoteAttachmentKind.Document,
                "emu-receipt.pdf",
                "application/pdf",
                10,
                true,
                NoteAttachmentStatus.Ready
            ),
            new NoteAttachment(
                "link-1",
                NoteAttachmentKind.Link,
                string.Empty,
                string.Empty,
                0,
                false,
                NoteAttachmentStatus.Ready
            )
            {
                Url = "https://example.com/dingo",
                Title = "Rigging manual",
            }
        );

        LogbookSearchResponse byText = await SearchAsync(fixture, "zebra");
        LogbookSearchResponse byLinkTitle = await SearchAsync(
            fixture,
            "manual"
        );

        Assert.Single(byText.Results);
        Assert.Equal(
            [LogbookSearchSource.Note],
            Assert.Single(byLinkTitle.Results).MatchedIn
        );
        foreach (
            string notSearched in new[]
            {
                "kangaroo",
                "wallaby",
                "koala",
                "emu",
                "dingo",
                "example.com",
                "jpeg",
                "photo-1",
            }
        )
        {
            Assert.Empty((await SearchAsync(fixture, notSearched)).Results);
        }

        Assert.DoesNotContain(
            "passphrase",
            JsonSerializer.Serialize(byText, _web),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task APersonsNameOrKeyIsNotSearched()
    {
        F fixture = new();
        Versioned<Project> project = await AddProjectAsync(
            fixture,
            "Winch",
            item => item with { AssignedTo = F.OwnerId.ToString("D") }
        );
        await AddTaskAsync(fixture, project.Value, "Grease");

        Assert.Empty((await SearchAsync(fixture, "navin")).Results);
        Assert.Empty(
            (await SearchAsync(fixture, F.OwnerId.ToString("D"))).Results
        );
    }

    [Fact]
    public async Task OnlyThisVesselIsSearched()
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Real winch");
        await AddProjectAsync(
            fixture,
            "Simulated winch",
            vesselId: Vessels.Sim
        );

        Assert.Equal(
            ["Real winch"],
            TitlesOf(await SearchAsync(fixture, "winch"))
        );
        Assert.Equal(
            ["Simulated winch"],
            TitlesOf(
                await SearchAsync(
                    fixture,
                    "winch",
                    LogbookCaller.Editor,
                    Vessels.Sim
                )
            )
        );
    }

    // ---- Query rules ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task AnEmptyQueryIsAValidationFailureOnQ(string? query)
    {
        F fixture = new();

        Result<LogbookSearchResponse> result = await fixture.Api.SearchAsync(
            F.Crew,
            new SearchLogbookQuery(Vessels.Nasha, query),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("q", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AQueryOfExactlyTheMostCharactersAndTheMostWordsIsAccepted()
    {
        F fixture = new();
        string hundred = new('a', LogbookSearch.MaxQueryLength);
        string eightWords = string.Join(
            ' ',
            Enumerable
                .Range(1, LogbookSearch.MaxWords)
                .Select(wordIdx => $"w{wordIdx}")
        );

        Assert.True(
            (
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(Vessels.Nasha, hundred),
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(Vessels.Nasha, $"  {hundred}  "),
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(Vessels.Nasha, eightWords),
                    None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task ALongerQueryOrMoreWordsIsAValidationFailureThatDoesNotEchoTheQuery()
    {
        F fixture = new();
        string tooLong =
            "secretlongword" + new string('b', LogbookSearch.MaxQueryLength);
        string nineWords = string.Join(
            ' ',
            Enumerable
                .Range(1, LogbookSearch.MaxWords + 1)
                .Select(wordIdx => $"secret{wordIdx}")
        );

        foreach (string query in new[] { tooLong, nineWords })
        {
            Result<LogbookSearchResponse> result =
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(Vessels.Nasha, query),
                    None
                );

            Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
            Assert.DoesNotContain(
                "secret",
                JsonSerializer.Serialize(result.Error, _web),
                StringComparison.OrdinalIgnoreCase
            );
        }
    }

    [Fact]
    public async Task HundredOneCharactersIsRefusedAndAMiddleWhitespaceRunCountsAsOneSeparator()
    {
        F fixture = new();

        Result<LogbookSearchResponse> over = await fixture.Api.SearchAsync(
            F.Crew,
            new SearchLogbookQuery(
                Vessels.Nasha,
                new string('a', LogbookSearch.MaxQueryLength + 1)
            ),
            None
        );
        Result<LogbookSearchResponse> spaced = await fixture.Api.SearchAsync(
            F.Crew,
            new SearchLogbookQuery(
                Vessels.Nasha,
                "a" + new string(' ', 90) + "b"
            ),
            None
        );

        Assert.Equal(ErrorKind.Validation, over.Error?.Kind);
        Assert.True(spaced.IsSuccess);
    }

    [Fact]
    public async Task EveryResultListsAllMatchesUpToTheCeilingAndThenSaysTruncated()
    {
        F fixture = new();
        for (
            int projectIdx = 0;
            projectIdx < LogbookSearch.MaxResults;
            projectIdx++
        )
        {
            await AddProjectAsync(fixture, $"Winch {projectIdx}");
        }

        LogbookSearchResponse atCeiling = await SearchAsync(fixture, "winch");
        await AddProjectAsync(fixture, "Winch extra");
        LogbookSearchResponse over = await SearchAsync(fixture, "winch");

        Assert.Equal(LogbookSearch.MaxResults, atCeiling.Results.Count);
        Assert.False(atCeiling.Truncated);
        Assert.Equal(LogbookSearch.MaxResults, over.Results.Count);
        Assert.Equal(LogbookSearch.MaxResults + 1, over.Total);
        Assert.True(over.Truncated);
    }

    [Theory]
    [InlineData("'")]
    [InlineData("\"")]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData(";")]
    [InlineData("--")]
    [InlineData("' OR 1=1 --")]
    [InlineData("\"; DROP TABLE documents; --")]
    [InlineData("c.type")]
    [InlineData("@type")]
    [InlineData("{\"a\":1}")]
    [InlineData("\\")]
    [InlineData("😀")]
    [InlineData("Ünï")]
    public async Task QueryTextIsPlainTextNeverQueryLanguage(string query)
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Plain winch");
        Versioned<Project> literal = await AddProjectAsync(
            fixture,
            $"Odd {query} title"
        );

        LogbookSearchResponse response = await SearchAsync(fixture, query);

        Assert.Equal(
            [literal.Value.Id],
            response.Results.Select(result => result.Item.Project.Id)
        );
        Assert.Equal(
            2,
            (await fixture.Store.ListProjectsAsync(Vessels.Nasha, None)).Count
        );
    }

    [Fact]
    public async Task AVeryLongSingleWordIsPlainTextToo()
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Winch");

        LogbookSearchResponse response = await SearchAsync(
            fixture,
            new string('z', LogbookSearch.MaxQueryLength)
        );

        Assert.Empty(response.Results);
        Assert.Equal(0, response.Total);
    }

    [Fact]
    public async Task TheQueryTextIsNeverLogged()
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Winch");

        await SearchAsync(fixture, "uniquesecretprobe winch");
        await fixture.Api.SearchAsync(
            F.Crew,
            new SearchLogbookQuery(Vessels.Nasha, new string('q', 500)),
            None
        );

        List<string> messages =
        [
            .. fixture
                .Logger.Collector.GetSnapshot()
                .Select(record => record.Message),
        ];
        Assert.Contains(messages, message =>
            message.Contains("LogbookSearch", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(messages, message =>
            message.Contains("uniquesecretprobe", StringComparison.Ordinal)
            || message.Contains("qqqq", StringComparison.Ordinal)
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    // ---- Who may search, and the brake ----

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 401)]
    [InlineData(LogbookCaller.Guest, 403)]
    [InlineData(LogbookCaller.Lookout, 403)]
    [InlineData(LogbookCaller.Crew, 200)]
    [InlineData(LogbookCaller.Editor, 200)]
    [InlineData(LogbookCaller.Owner, 200)]
    public async Task OnlyLogbookReadersMaySearchAndARefusedCallerLearnsNothingOfTheQueryRules(
        LogbookCaller caller,
        int status
    )
    {
        F fixture = new();
        await AddProjectAsync(fixture, "Winch");
        NashaPrincipal principal = F.As(caller);

        // An empty query is a 400 only for someone allowed in; the others are
        // refused first.
        Result<LogbookSearchResponse> empty = await fixture.Api.SearchAsync(
            principal,
            new SearchLogbookQuery(Vessels.Nasha, " "),
            None
        );
        Result<LogbookSearchResponse> real = await fixture.Api.SearchAsync(
            principal,
            new SearchLogbookQuery(Vessels.Nasha, "winch"),
            None
        );

        Assert.Equal(
            status == 200 ? 400 : status,
            ApiProblems.StatusCodeFor(empty.Error!, principal.IsAuthenticated)
        );
        Assert.Equal(
            status,
            real.IsSuccess
                ? 200
                : ApiProblems.StatusCodeFor(
                    real.Error!,
                    principal.IsAuthenticated
                )
        );
    }

    [Fact]
    public async Task AnUnknownVesselIs404AndTheSimulatedVesselNeedsAnEditor()
    {
        F fixture = new();

        Assert.Equal(
            ErrorKind.NotFound,
            (
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(F.UnknownVessel, "winch"),
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(Vessels.Sim, "winch"),
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.True(
            (
                await fixture.Api.SearchAsync(
                    F.Editor,
                    new SearchLogbookQuery(Vessels.Sim, "winch"),
                    None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task OnePersonMayRunSearchesPerMinuteUpToTheLimitThenIsRateLimitedAndOthersAreNot()
    {
        F fixture = new();
        for (
            int searchIdx = 0;
            searchIdx < LogbookApi.SearchesPerMinute;
            searchIdx++
        )
        {
            Assert.True(
                (
                    await fixture.Api.SearchAsync(
                        F.Crew,
                        new SearchLogbookQuery(Vessels.Nasha, "winch"),
                        None
                    )
                ).IsSuccess
            );
        }

        Result<LogbookSearchResponse> refused = await fixture.Api.SearchAsync(
            F.Crew,
            new SearchLogbookQuery(Vessels.Nasha, "winch"),
            None
        );
        Result<LogbookSearchResponse> someoneElse =
            await fixture.Api.SearchAsync(
                F.Editor,
                new SearchLogbookQuery(Vessels.Nasha, "winch"),
                None
            );
        fixture.Clock.Advance(TimeSpan.FromSeconds(61));
        Result<LogbookSearchResponse> later = await fixture.Api.SearchAsync(
            F.Crew,
            new SearchLogbookQuery(Vessels.Nasha, "winch"),
            None
        );

        Assert.Equal(ErrorKind.RateLimited, refused.Error?.Kind);
        Assert.DoesNotContain(
            "winch",
            refused.Error!.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.True(someoneElse.IsSuccess);
        Assert.True(later.IsSuccess);
    }

    [Fact]
    public async Task RefusedAndInvalidCallsDoNotUseUpTheSearchLimit()
    {
        F fixture = new();
        for (
            int callIdx = 0;
            callIdx < LogbookApi.SearchesPerMinute + 5;
            callIdx++
        )
        {
            await fixture.Api.SearchAsync(
                F.As(LogbookCaller.Lookout),
                new SearchLogbookQuery(Vessels.Nasha, "winch"),
                None
            );
            await fixture.Api.SearchAsync(
                F.Crew,
                new SearchLogbookQuery(Vessels.Nasha, " "),
                None
            );
        }

        Assert.True(
            (
                await fixture.Api.SearchAsync(
                    F.Crew,
                    new SearchLogbookQuery(Vessels.Nasha, "winch"),
                    None
                )
            ).IsSuccess
        );
    }
}
