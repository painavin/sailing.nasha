/*
 * Module Name
 *
 *      PersonMapFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *      docs/architecture/export/sqlite-archive.md section 7.4
 *
 * Abstract
 *
 *      The people map: matching by stored email, and the rewrite of
 *      assignedTo, createdBy, updatedBy and the alert recipients on import.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class PersonMapFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","projectId":"p1","title":"Winch","assignedTo":"old-1","stamp":{"createdBy":"old-1","updatedBy":"old-2","createdAt":1,"updatedAt":2}}""";

    private const string Task =
        """{"id":"task:p1:t1","type":"task","vesselId":"nasha","projectId":"p1","taskId":"t1","assignedTo":"old-2","stamp":{"createdBy":"old-1","updatedBy":"old-1","createdAt":1,"updatedAt":2}}""";

    private const string Note =
        """{"id":"note:p1:n1","type":"note","vesselId":"nasha","projectId":"p1","noteId":"n1","stamp":{"createdBy":"old-1","updatedBy":"old-1","createdAt":1,"updatedAt":2}}""";

    private const string Post =
        """{"id":"post:01ARZ3NDEKTSV4RRFFQ69G5FAV","type":"post","vesselId":"nasha","createdBy":"old-1","updatedBy":"old-3"}""";

    private const string Anna =
        """{"id":"person:old-1","type":"person","vesselId":"nasha","objectId":"old-1","displayName":"Anna","email":"anna@example.org"}""";

    private const string Ben =
        """{"id":"person:old-2","type":"person","vesselId":"nasha","objectId":"old-2","displayName":"Ben","email":"ben@example.org","pushoverKey":"k"}""";

    private static Dictionary<string, string[]> Documents() =>
        new()
        {
            ["logbook"] = [Project, Task, Note, Anna, Ben],
            ["content"] = [Post],
        };

    private static string WriteMap(
        string vessel,
        params PersonMapEntry[] entries
    )
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"nasha-map-{Guid.NewGuid():N}.json"
        );
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(
                new PersonMapFile(
                    PersonMapFormat.Format,
                    PersonMapFormat.Version,
                    vessel,
                    entries
                ),
                ArchiveJson.Options
            )
        );
        return path;
    }

    private static PersonMapEntry Entry(string oldId, string? newId) =>
        new(oldId, newId, "N", null, newId is null ? "none" : "email");

    private static async Task<JsonObject> StoredAsync(
        ImportRig rig,
        string container,
        string id
    ) =>
        (JsonObject)
            JsonNode.Parse(
                (
                    await rig.Targets[container]
                        .FindAsync("nasha", id, CancellationToken.None)
                )!.Json
            )!;

    [Fact]
    public async Task The_map_moves_assignments_and_authors_and_keeps_the_old_person()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        string map = WriteMap(
            "nasha",
            Entry("old-1", "new-1"),
            Entry("old-2", null),
            Entry("old-3", "new-3")
        );
        ImportRig rig = new();
        try
        {
            Result result = await rig.RunAsync(
                archive,
                apply: true,
                personMap: map
            );

            Assert.True(result.IsSuccess);
            JsonObject project = await StoredAsync(
                rig,
                "logbook",
                "project:p1"
            );
            Assert.Equal("new-1", (string?)project["assignedTo"]);
            Assert.Equal("new-1", (string?)project["stamp"]!["createdBy"]);
            Assert.Equal("old-2", (string?)project["stamp"]!["updatedBy"]);
            Assert.Equal(2, (long?)project["stamp"]!["updatedAt"]);
            JsonObject task = await StoredAsync(rig, "logbook", "task:p1:t1");
            Assert.Equal("old-2", (string?)task["assignedTo"]);
            Assert.Equal("new-1", (string?)task["stamp"]!["updatedBy"]);
            JsonObject note = await StoredAsync(rig, "logbook", "note:p1:n1");
            Assert.Equal("new-1", (string?)note["stamp"]!["createdBy"]);
            JsonObject post = await StoredAsync(
                rig,
                "content",
                "post:01ARZ3NDEKTSV4RRFFQ69G5FAV"
            );
            Assert.Equal("new-1", (string?)post["createdBy"]);
            Assert.Equal("new-3", (string?)post["updatedBy"]);
            Assert.NotNull(
                await rig.Targets["logbook"]
                    .FindAsync("nasha", "person:old-1", CancellationToken.None)
            );
            Assert.NotNull(
                await rig.Targets["logbook"]
                    .FindAsync("nasha", "person:old-2", CancellationToken.None)
            );
            Assert.Contains("Verify: 0 differences.", rig.Output);
            JsonObject oldAnna = await StoredAsync(
                rig,
                "logbook",
                "person:old-1"
            );
            Assert.NotNull(oldAnna["disabledAt"]);
            JsonObject newAnna = await StoredAsync(
                rig,
                "logbook",
                "person:new-1"
            );
            Assert.Equal("new-1", (string?)newAnna["objectId"]);
            Assert.Equal("Anna", (string?)newAnna["displayName"]);
            Assert.Empty(newAnna["roles"]!.AsArray());
            JsonObject oldBen = await StoredAsync(
                rig,
                "logbook",
                "person:old-2"
            );
            Assert.Null(oldBen["disabledAt"]);
        }
        finally
        {
            File.Delete(map);
        }
    }

    [Fact]
    public async Task A_run_twice_with_the_map_changes_nothing_the_second_time()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        string map = WriteMap("nasha", Entry("old-1", "new-1"));
        ImportRig rig = new();
        try
        {
            await rig.RunAsync(archive, apply: true, personMap: map);

            Result second = await rig.RunAsync(
                archive,
                apply: true,
                personMap: map
            );

            Assert.True(second.IsSuccess);
            Assert.Contains(
                "documents: 0 written, 7 left as they were.",
                rig.Output
            );
        }
        finally
        {
            File.Delete(map);
        }
    }

    [Fact]
    public async Task Without_a_map_the_old_people_keep_their_old_ids_and_are_noted()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();

        await rig.RunAsync(archive, apply: true);

        JsonObject project = await StoredAsync(rig, "logbook", "project:p1");
        Assert.Equal("old-1", (string?)project["assignedTo"]);
        Assert.NotNull(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "person:old-1", CancellationToken.None)
        );
        Assert.Contains(
            "2 person document(s) come from the old tenant and keep their old ids",
            rig.Output
        );
        Assert.Contains(
            "1 person document(s) hold a Pushover key or an alert email",
            rig.Output
        );
    }

    [Fact]
    public async Task A_mapped_person_keeps_their_own_document_alarm_channel_or_not()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        string map = WriteMap("nasha", Entry("old-2", "new-2"));
        ImportRig rig = new();
        try
        {
            await rig.RunAsync(archive, apply: true, personMap: map);

            Assert.NotNull(
                await rig.Targets["logbook"]
                    .FindAsync("nasha", "person:old-2", CancellationToken.None)
            );
        }
        finally
        {
            File.Delete(map);
        }
    }

    [Fact]
    public async Task A_map_for_another_vessel_or_format_is_refused()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        string other = WriteMap("sim", Entry("old-1", "new-1"));
        string notAMap = Path.GetTempFileName();
        File.WriteAllText(notAMap, """{"format":"other","version":1}""");
        try
        {
            Result wrongVessel = await new ImportRig().RunAsync(
                archive,
                personMap: other
            );
            Result wrongFormat = await new ImportRig().RunAsync(
                archive,
                personMap: notAMap
            );
            Result missing = await new ImportRig().RunAsync(
                archive,
                personMap: "/nowhere/map.json"
            );

            Assert.Contains(
                "is for the vessel \"sim\"",
                wrongVessel.Error!.Message
            );
            Assert.Contains(
                "must be a nasha-person-map",
                wrongFormat.Error!.Message
            );
            Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        }
        finally
        {
            File.Delete(other);
            File.Delete(notAMap);
        }
    }

    [Fact]
    public void Recipients_are_moved_without_duplicates()
    {
        PersonMapRules rules = new(
            new PersonMapFile(
                PersonMapFormat.Format,
                PersonMapFormat.Version,
                "nasha",
                [Entry("old-1", "new-1"), Entry("old-2", null)]
            )
        );

        JsonArray? moved = rules.MapRecipients([
            "old-1",
            "other",
            "new-1",
            "old-2",
        ]);
        JsonArray? untouched = rules.MapRecipients(["other", "old-2"]);

        Assert.Equal("""["new-1","other","old-2"]""", moved!.ToJsonString());
        Assert.Null(untouched);
    }

    [Fact]
    public void A_chain_a_swap_or_a_repeated_id_is_a_problem()
    {
        PersonMapFile chain = new(
            PersonMapFormat.Format,
            PersonMapFormat.Version,
            "nasha",
            [Entry("a", "b"), Entry("b", "c")]
        );
        PersonMapFile swap = chain with
        {
            Entries = [Entry("a", "b"), Entry("b", "a")],
        };
        PersonMapFile twice = chain with
        {
            Entries = [Entry("a", "b"), Entry("a", "c")],
        };

        Assert.Contains(
            "moved away too",
            Assert.Single(PersonMapRules.Problems(chain, null), p =>
                p.StartsWith("a ->", StringComparison.Ordinal)
            )
        );
        Assert.Equal(2, PersonMapRules.Problems(swap, null).Count);
        Assert.Contains(
            "listed more than once",
            PersonMapRules.Problems(twice, null).Single()
        );
    }

    [Fact]
    public void A_new_id_that_is_no_known_person_is_a_problem_and_a_known_one_is_not()
    {
        PersonMapFile map = new(
            PersonMapFormat.Format,
            PersonMapFormat.Version,
            "nasha",
            [Entry("old-1", "typo-1"), Entry("old-2", "new-2")]
        );

        IReadOnlyList<string> problems = PersonMapRules.Problems(
            map,
            new HashSet<string>(["new-2"])
        );

        Assert.Equal(
            "old-1 -> typo-1: typo-1 is no person in the target or the archive.",
            Assert.Single(problems)
        );
    }

    [Fact]
    public async Task The_runner_refuses_a_map_to_a_person_the_target_lacks_before_any_write()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        string map = WriteMap("nasha", Entry("old-1", "typo-1"));
        ImportRig plain = new();
        ArchiveImportRunner runner = new(
            plain.Importers,
            InMemoryArchiveFiles.Shared,
            new ArchiveVerifier(),
            plain.Audit,
            plain.Console,
            TimeProvider.System,
            new FixedDirectory([Here("new-1", null)])
        );
        try
        {
            Result result = await runner.RunAsync(
                new ImportRequest(archive.Path, NashaEnvironment.Local)
                {
                    Apply = true,
                    PersonMapPath = map,
                    Actor = "local:tester",
                },
                CancellationToken.None
            );

            Assert.True(result.IsFailure);
            Assert.Contains("people map was refused", result.Error.Message);
            Assert.Equal(0, plain.Targets["logbook"].Count);
        }
        finally
        {
            File.Delete(map);
        }
    }

    private static PersonMapEntry ArchivePerson(string id, string? email) =>
        new(id, null, "Name " + id, email, PersonMapFormat.NotMatched);

    private sealed class FixedDirectory(IReadOnlyList<PortalPerson> people)
        : IPeopleDirectory
    {
        public Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        ) => System.Threading.Tasks.Task.FromResult(people);
    }

    private static PortalPerson Here(
        string id,
        string? email,
        DateTimeOffset? disabledAt = null
    ) => new(id, "Name", [], email, disabledAt);

    [Fact]
    public void An_old_record_written_by_an_earlier_import_still_matches_a_new_sign_in()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [ArchivePerson("old-1", "anna@example.org")],
            [
                Here("old-1", "anna@example.org"),
                Here("new-1", "anna@example.org"),
            ]
        );

        Assert.Equal("new-1", Assert.Single(map.Entries).NewId);
    }

    [Fact]
    public void An_archive_person_matches_the_one_person_here_with_the_same_email()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [ArchivePerson("old-1", "Anna@Example.org")],
            [
                Here("new-1", "anna@example.org"),
                Here("new-2", "ben@example.org"),
            ]
        );

        PersonMapEntry entry = Assert.Single(map.Entries);
        Assert.Equal("new-1", entry.NewId);
        Assert.Equal("email", entry.MatchedBy);
        Assert.Equal("nasha", map.ArchiveVesselId);
    }

    [Fact]
    public void Two_archive_people_with_one_email_both_map_to_that_person()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [
                ArchivePerson("old-1", "anna@example.org"),
                ArchivePerson("old-9", "anna@example.org"),
            ],
            [Here("new-1", "anna@example.org")]
        );

        Assert.Equal(
            ["new-1", "new-1"],
            map.Entries.Select(entry => entry.NewId)
        );
    }

    [Fact]
    public void A_person_with_no_email_or_no_match_stays_unmatched()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [
                ArchivePerson("old-1", null),
                ArchivePerson("old-2", "  "),
                ArchivePerson("old-3", "x@y.z"),
            ],
            [Here("new-1", "anna@example.org")]
        );

        Assert.All(map.Entries, entry => Assert.Null(entry.NewId));
        Assert.All(map.Entries, entry => Assert.Equal("none", entry.MatchedBy));
    }

    [Fact]
    public void Two_people_here_with_one_email_are_not_guessed()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [ArchivePerson("old-1", "anna@example.org")],
            [
                Here("new-1", "anna@example.org"),
                Here("new-2", "anna@example.org"),
            ]
        );

        Assert.Null(Assert.Single(map.Entries).NewId);
    }

    [Fact]
    public void A_new_id_that_is_another_archive_person_is_not_used_and_a_disabled_account_matches()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [
                ArchivePerson("old-1", "anna@example.org"),
                ArchivePerson("old-2", "ben@example.org"),
            ],
            [
                Here("old-2", "anna@example.org"),
                Here("new-3", "ben@example.org", DateTimeOffset.UnixEpoch),
            ]
        );

        // old-1 may not take an id that is another archive person's; ben's
        // match counts even though that account is disabled.
        Assert.Equal(
            [("old-1", null), ("old-2", "new-3")],
            map.Entries.Select(entry => (entry.OldId, entry.NewId))
        );
    }

    [Fact]
    public async Task The_map_is_built_from_the_directory_with_a_reason_for_each_unmatched_person()
    {
        PersonMapReport report = await PersonMapBuilder.BuildAsync(
            "nasha",
            [
                ArchivePerson("old-1", "anna@example.org"),
                ArchivePerson("old-2", null),
                ArchivePerson("old-3", "ben@example.org"),
                ArchivePerson("old-4", "cy@example.org"),
                ArchivePerson("old-5", "dee@example.org"),
            ],
            new FixedDirectory([
                Here("new-1", "anna@example.org"),
                Here("new-4", "cy@example.org"),
                Here("new-5", "cy@example.org"),
                Here("old-5", "dee@example.org"),
            ]),
            CancellationToken.None
        );

        MappedPerson matched = Assert.Single(report.Matched);
        Assert.Equal("new-1", matched.NewShortId);
        Assert.Equal(
            [
                UnmatchedReason.NoEmail,
                UnmatchedReason.NotSignedInYet,
                UnmatchedReason.Ambiguous,
            ],
            report.Unmatched.Select(person => person.Reason)
        );
        Assert.Equal(1, report.AlreadyHere);
    }

    [Fact]
    public void The_report_text_says_people_must_sign_in_first_and_names_the_reasons()
    {
        PersonMapFile map = PersonMapBuilder.Build(
            "nasha",
            [
                ArchivePerson("old-1", "anna@example.org"),
                ArchivePerson("old-2", null),
            ],
            [Here("new-1", "anna@example.org")]
        );

        string text = string.Join(
            "\n",
            PersonMapReport
                .Create(
                    map,
                    [
                        ArchivePerson("old-1", "anna@example.org"),
                        ArchivePerson("old-2", null),
                    ],
                    [Here("new-1", "anna@example.org")]
                )
                .Lines()
        );

        Assert.Contains("must sign in to the target first", text);
        Assert.Contains("matched  Name old-1 (old-1) -> Name (new-1)", text);
        Assert.Contains("no email in the archive", text);
    }

    [Fact]
    public async Task A_map_is_read_without_an_archive_vessel_for_reassign_people()
    {
        string path = WriteMap("nasha", Entry("old-1", "new-1"));
        try
        {
            Result<PersonMapFile> any = await PersonMapRules.ReadAsync(
                path,
                null,
                CancellationToken.None
            );
            Result<PersonMapFile> other = await PersonMapRules.ReadAsync(
                path,
                "sim",
                CancellationToken.None
            );

            Assert.True(any.IsSuccess);
            Assert.True(other.IsFailure);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Count_lists_the_documents_that_name_each_moved_person_by_type()
    {
        PersonMapRules rules = new(
            new PersonMapFile(
                PersonMapFormat.Format,
                PersonMapFormat.Version,
                "nasha",
                [Entry("old-1", "new-1")]
            )
        );

        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> counts =
            rules.Count(
                new[] { Project, Task, Note, Post, Anna }.Select(json =>
                    (JsonObject)JsonNode.Parse(json)!
                )
            );

        IReadOnlyDictionary<string, int> byType = counts["old-1"];
        Assert.Equal(1, byType["project"]);
        Assert.Equal(1, byType["task"]);
        Assert.Equal(1, byType["note"]);
        Assert.Equal(1, byType["post"]);
        Assert.False(byType.ContainsKey("person"));
    }
}
