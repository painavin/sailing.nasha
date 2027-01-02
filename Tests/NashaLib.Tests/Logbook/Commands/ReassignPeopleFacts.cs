/*
 * Module Name
 *
 *      ReassignPeopleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.4
 *
 * Abstract
 *
 *      "logbook reassign-people": dry run, the map checks, the fields moved
 *      on every vessel, old person records kept, twice is a no-op, and one
 *      audit entry per run with counts only.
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
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReassignPeopleFacts : IDisposable
{
    private const string Old = "aaaaaaaa-0000-4000-8000-000000000001";

    private const string New = "bbbbbbbb-0000-4000-8000-000000000002";

    private const string Gone = "cccccccc-0000-4000-8000-000000000003";

    private static readonly CancellationToken _none = CancellationToken.None;

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private readonly FakeLogbookDocuments _documents = new();

    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (string file in _files)
        {
            File.Delete(file);
        }
    }

    private ReassignPeopleCommand Command() =>
        new(
            _audit,
            _console,
            new FixedTimeProvider(DateTimeOffset.UnixEpoch),
            _documents
        );

    private string Output => _console.OutWriter.ToString();

    private async Task CreateAsync(string vessel, string json)
    {
        DocumentWrite written = await _documents.CreateAsync(
            vessel,
            (JsonObject)JsonNode.Parse(json)!,
            _none
        );
        Assert.Equal(DocumentStatus.Ok, written.Status);
    }

    private Task PersonAsync(string id, string name) =>
        CreateAsync(
            Vessels.Nasha,
            $$"""{"id":"person:{{id}}","type":"person","vesselId":"nasha","objectId":"{{id}}","displayName":"{{name}}"}"""
        );

    private Task TaskAsync(string vessel, string id, string assigned) =>
        CreateAsync(
            vessel,
            new JsonObject
            {
                ["id"] = $"task:p:{id}",
                ["type"] = "task",
                ["vesselId"] = vessel,
                ["projectId"] = "p",
                ["taskId"] = id,
                ["assignedTo"] = assigned,
                ["stamp"] = new JsonObject
                {
                    ["createdBy"] = assigned,
                    ["updatedBy"] = assigned,
                    ["createdAt"] = 1,
                    ["updatedAt"] = 2,
                },
            }.ToJsonString()
        );

    private async Task SeedAsync()
    {
        await PersonAsync(Old, "Anna");
        await PersonAsync(New, "Anna");
        await TaskAsync(Vessels.Nasha, "t1", Old);
        await TaskAsync(Vessels.Sim, "t2", Old);
        await TaskAsync(Vessels.Nasha, "t3", Gone);
    }

    private string MapFile(params PersonMapEntry[] entries)
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"nasha-map-{Guid.NewGuid():N}.json"
        );
        _files.Add(path);
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(
                new PersonMapFile(
                    PersonMapFormat.Format,
                    PersonMapFormat.Version,
                    "nasha",
                    entries
                ),
                ArchiveJson.Options
            )
        );
        return path;
    }

    private static PersonMapEntry Entry(string oldId, string? newId) =>
        new(oldId, newId, "Anna", null, newId is null ? "none" : "email");

    private Task<Result> RunAsync(string map, bool apply = false) =>
        Command()
            .RunAsync(
                new ReassignPeopleOptions { MapFile = map, Apply = apply },
                _none
            );

    private async Task<JsonObject> StoredAsync(string vessel, string id) =>
        (await _documents.ReadAsync(vessel, id, _none))!.Body;

    [Fact]
    public async Task A_dry_run_lists_the_counts_and_writes_nothing()
    {
        await SeedAsync();
        string before = (
            await StoredAsync(Vessels.Nasha, "task:p:t1")
        ).ToJsonString();

        Result result = await RunAsync(MapFile(Entry(Old, New)));

        Assert.True(result.IsSuccess);
        Assert.Contains("2 task", Output);
        Assert.Contains("Dry run: nothing was written", Output);
        Assert.Equal(
            before,
            (await StoredAsync(Vessels.Nasha, "task:p:t1")).ToJsonString()
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task Apply_moves_every_vessel_and_keeps_the_old_record()
    {
        await SeedAsync();

        Result result = await RunAsync(MapFile(Entry(Old, New)), apply: true);

        Assert.True(result.IsSuccess);
        foreach (
            (string vessel, string id) in new[]
            {
                (Vessels.Nasha, "task:p:t1"),
                (Vessels.Sim, "task:p:t2"),
            }
        )
        {
            JsonObject task = await StoredAsync(vessel, id);
            Assert.Equal(New, (string?)task["assignedTo"]);
            Assert.Equal(New, (string?)task["stamp"]!["createdBy"]);
            Assert.Equal(New, (string?)task["stamp"]!["updatedBy"]);
            Assert.Equal(2, (long?)task["stamp"]!["updatedAt"]);
        }

        Assert.Equal(
            Gone,
            (string?)
                (await StoredAsync(Vessels.Nasha, "task:p:t3"))["assignedTo"]
        );
        Assert.NotNull(
            await _documents.ReadAsync(Vessels.Nasha, $"person:{Old}", _none)
        );
    }

    [Fact]
    public async Task Running_it_twice_changes_nothing_the_second_time()
    {
        await SeedAsync();
        string map = MapFile(Entry(Old, New));
        await RunAsync(map, apply: true);
        string after = (
            await StoredAsync(Vessels.Nasha, "task:p:t1")
        ).ToJsonString();

        Result second = await RunAsync(map, apply: true);

        Assert.True(second.IsSuccess);
        Assert.Contains("0 document(s) changed", Output);
        Assert.Equal(
            after,
            (await StoredAsync(Vessels.Nasha, "task:p:t1")).ToJsonString()
        );
    }

    [Fact]
    public async Task One_audit_entry_per_run_carries_counts_only()
    {
        await SeedAsync();

        await RunAsync(MapFile(Entry(Old, New)), apply: true);

        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.PersonReassign, entry.Action);
        Assert.Equal(
            ["people:1", "documents:2", "task:2"],
            entry.ChangedFields
        );
        Assert.DoesNotContain(Old, string.Join(' ', entry.ChangedFields));
    }

    [Fact]
    public async Task An_entry_with_no_new_id_is_skipped_and_listed()
    {
        await SeedAsync();

        Result result = await RunAsync(
            MapFile(Entry(Old, New), Entry(Gone, null)),
            apply: true
        );

        Assert.True(result.IsSuccess);
        Assert.Contains("skipped  cccccccc", Output);
        Assert.Equal(
            Gone,
            (string?)
                (await StoredAsync(Vessels.Nasha, "task:p:t3"))["assignedTo"]
        );
    }

    [Fact]
    public async Task A_new_id_that_is_no_person_here_is_refused_before_any_write()
    {
        await SeedAsync();

        Result result = await RunAsync(
            MapFile(Entry(Old, "dddddddd-0000-4000-8000-000000000004")),
            apply: true
        );

        Assert.True(result.IsFailure);
        Assert.Contains("is no person", Output);
        Assert.Equal(
            Old,
            (string?)
                (await StoredAsync(Vessels.Nasha, "task:p:t1"))["assignedTo"]
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task A_chain_and_a_repeated_old_id_are_refused()
    {
        await SeedAsync();

        Result chain = await RunAsync(
            MapFile(Entry(Old, New), Entry(New, Gone))
        );
        Result twice = await RunAsync(
            MapFile(Entry(Old, New), Entry(Old, New))
        );

        Assert.True(chain.IsFailure);
        Assert.True(twice.IsFailure);
    }

    [Fact]
    public async Task A_missing_file_or_a_map_of_another_format_is_refused()
    {
        string other = Path.Combine(
            Path.GetTempPath(),
            $"nasha-map-{Guid.NewGuid():N}.json"
        );
        _files.Add(other);
        await File.WriteAllTextAsync(
            other,
            """{"format":"other","version":1,"archiveVesselId":"nasha","entries":[]}""",
            _none
        );

        Assert.True((await RunAsync("/nonexistent/map.json")).IsFailure);
        Assert.True((await RunAsync(other)).IsFailure);
    }

    [Fact]
    public async Task Without_stored_documents_it_says_so()
    {
        ReassignPeopleCommand command = new(
            _audit,
            _console,
            TimeProvider.System
        );

        Result result = await command.RunAsync(
            new ReassignPeopleOptions { MapFile = "x" },
            _none
        );

        Assert.True(result.IsFailure);
    }
}
