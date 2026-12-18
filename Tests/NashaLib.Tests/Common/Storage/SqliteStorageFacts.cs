/*
 * Module Name
 *
 *      SqliteStorageFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      Local's SQLite store: the shared store contract over it, two connections
 *      writing at once, data that outlives the object that wrote it, the people
 *      list, and the audit log with BlobAuditLog's limits.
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
using Microsoft.Data.Sqlite;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class SqliteLogbookStoreContractFacts
    : LogbookStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    protected override ILogbookStore CreateStore() =>
        new CosmosLogbookStore(
            new SqliteLogbookDocuments(
                _file.NewDatabase(),
                TimeProvider.System
            ),
            TimeProvider.System
        );

    public void Dispose() => _file.Dispose();
}

public sealed class SqliteStoreFacts : IDisposable
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly AuditStamp _stamp = new(
        "actor",
        DateTimeOffset.UnixEpoch,
        "actor",
        DateTimeOffset.UnixEpoch
    );

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    private SqliteLogbookDocuments Documents() =>
        new(_file.NewDatabase(), TimeProvider.System);

    private static Project NewProject(string id) =>
        new(
            id,
            Vessels.Nasha,
            "Watermaker install",
            null,
            "Plumbing",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            null,
            _stamp
        );

    [Fact]
    public async Task WhatOneStoreWroteANewOneReadsBack()
    {
        CosmosLogbookStore writer = new(Documents(), TimeProvider.System);
        Result<Versioned<Project>> created = await writer.CreateProjectAsync(
            NewProject("p1"),
            _none
        );
        Assert.True(created.IsSuccess);

        CosmosLogbookStore reader = new(Documents(), TimeProvider.System);
        Result<Versioned<Project>> read = await reader.GetProjectAsync(
            Vessels.Nasha,
            "p1",
            _none
        );

        Assert.Equal("Watermaker install", read.Value.Value.Title);
        Assert.Equal(created.Value.ETag, read.Value.ETag);
    }

    [Fact]
    public async Task TheFileIsInWriteAheadLogMode()
    {
        await Documents()
            .CreateAsync(
                Vessels.Nasha,
                new System.Text.Json.Nodes.JsonObject
                {
                    ["id"] = "project:p1",
                    ["type"] = "project",
                },
                _none
            );

        await using SqliteConnection connection = await _file
            .NewDatabase()
            .OpenAsync(_none);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", (string?)await command.ExecuteScalarAsync(_none));
    }

    [Fact]
    public async Task TwoConnectionsWritingAtOnceLoseNothing()
    {
        // Two databases on one file, as NashaWeb and NashaApp are.
        SqliteLogbookDocuments first = Documents();
        SqliteLogbookDocuments second = Documents();

        static async Task WriteAsync(
            SqliteLogbookDocuments documents,
            string prefix
        )
        {
            for (int writeIdx = 0; writeIdx < 40; writeIdx++)
            {
                DocumentWrite written = await documents.CreateAsync(
                    Vessels.Nasha,
                    new System.Text.Json.Nodes.JsonObject
                    {
                        ["id"] = $"task:p1:{prefix}{writeIdx}",
                        ["type"] = "task",
                        ["projectId"] = "p1",
                    },
                    _none
                );
                Assert.Equal(DocumentStatus.Ok, written.Status);
            }
        }

        await Task.WhenAll(
            Task.Run(() => WriteAsync(first, "a")),
            Task.Run(() => WriteAsync(second, "b"))
        );

        Assert.Equal(
            80,
            await Documents()
                .CountAsync(
                    Vessels.Nasha,
                    new LogbookQuery(LogbookQueryKind.Tasks, "p1"),
                    _none
                )
        );
    }

    [Fact]
    public async Task TwoConnectionsCreatingTheSameIdGetOneWinnerAndOneConflict()
    {
        DocumentWrite[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 2)
                .Select(_ =>
                    Task.Run(() =>
                        Documents()
                            .CreateAsync(
                                Vessels.Nasha,
                                new System.Text.Json.Nodes.JsonObject
                                {
                                    ["id"] = "project:p1",
                                    ["type"] = "project",
                                },
                                _none
                            )
                    )
                )
        );

        Assert.Equal(
            [DocumentStatus.Ok, DocumentStatus.AlreadyExists],
            results.Select(write => write.Status).Order()
        );
    }

    [Fact]
    public async Task TwoConnectionsReplacingWithTheSameETagGetOneWinnerAndOneFailedPrecondition()
    {
        DocumentWrite created = await Documents()
            .CreateAsync(
                Vessels.Nasha,
                new System.Text.Json.Nodes.JsonObject
                {
                    ["id"] = "project:p1",
                    ["type"] = "project",
                },
                _none
            );

        DocumentWrite[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 2)
                .Select(_ =>
                    Task.Run(() =>
                        Documents()
                            .ReplaceAsync(
                                Vessels.Nasha,
                                new System.Text.Json.Nodes.JsonObject
                                {
                                    ["id"] = "project:p1",
                                    ["type"] = "project",
                                },
                                created.ETag!,
                                _none
                            )
                    )
                )
        );

        Assert.Equal(
            [DocumentStatus.Ok, DocumentStatus.PreconditionFailed],
            results.Select(write => write.Status).Order()
        );
    }

    [Fact]
    public async Task OnlyProjectsTasksAndNotesAreCounted()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Documents()
                .CountAsync(
                    Vessels.Nasha,
                    new LogbookQuery(LogbookQueryKind.People),
                    _none
                )
        );
    }

    [Fact]
    public async Task APeopleStoreOnTheFileRecordsListsAndKeepsPeopleAcrossInstances()
    {
        FixedTimeProvider clock = new(
            new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)
        );
        const string Id = "cccccccc-0000-4000-8000-000000000001";
        PersonSignIn signIn = new(Id, "Sam", "Sam@Example.invalid", ["crew"]);
        CosmosPeopleStore writer = new(Documents(), clock);

        Assert.Equal(
            SignInRecording.Created,
            await writer.RecordAsync(signIn, _none)
        );
        Assert.Equal(
            SignInRecording.Unchanged,
            await writer.RecordAsync(signIn, _none)
        );
        Assert.Equal(
            SignInRecording.Updated,
            await writer.RecordAsync(
                signIn with
                {
                    DisplayName = "Sam R",
                },
                _none
            )
        );

        PortalPerson person = Assert.Single(
            await new CosmosPeopleStore(Documents(), clock).ListAsync(_none)
        );
        Assert.Equal(
            (Id, "Sam R", "sam@example.invalid"),
            (person.ObjectId, person.DisplayName, person.Email)
        );
    }
}

public sealed class SqliteAuditLogFacts : IDisposable
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly AuditEntry _entry = new(
        new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.Zero),
        "aaaaaaaa-0000-4000-8000-000000000001",
        Vessels.Nasha,
        AuditActions.ProjectUpdate,
        "project",
        "p1",
        ["status", "blockedReason"]
    );

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    private SqliteAuditLog Log() => new(_file.NewDatabase());

    [Fact]
    public async Task EntriesAreKeptInOrderWithAllTheirFieldsAndAnIdEach()
    {
        SqliteAuditLog log = Log();
        await log.AppendAsync(_entry, _none);
        await log.AppendAsync(
            _entry with
            {
                Action = AuditActions.TaskCreate,
                At = _entry.At.ToOffset(TimeSpan.FromHours(-5)),
            },
            _none
        );

        IReadOnlyList<(string EntryId, AuditEntry Entry)> entries = await Log()
            .ReadAllAsync(_none);

        Assert.Equal(2, entries.Count);
        Assert.Equal(_entry.Action, entries[0].Entry.Action);
        Assert.Equal(
            ["status", "blockedReason"],
            entries[0].Entry.ChangedFields
        );
        Assert.Equal(AuditActions.TaskCreate, entries[1].Entry.Action);
        // Stored in UTC whatever the offset it arrived with.
        Assert.Equal(_entry.At, entries[1].Entry.At);
        Assert.Equal(TimeSpan.Zero, entries[1].Entry.At.Offset);
        Assert.NotEqual(entries[0].EntryId, entries[1].EntryId);
        Assert.Equal(
            (_entry.Actor, _entry.VesselId, _entry.TargetType, _entry.TargetId),
            (
                entries[0].Entry.Actor,
                entries[0].Entry.VesselId,
                entries[0].Entry.TargetType,
                entries[0].Entry.TargetId
            )
        );
    }

    [Fact]
    public async Task TheSameEntryAppendedTwiceIsTwoRowsWithTwoIds()
    {
        SqliteAuditLog log = Log();
        await log.AppendAsync(_entry, _none);
        await log.AppendAsync(_entry, _none);

        IReadOnlyList<(string EntryId, AuditEntry Entry)> entries =
            await log.ReadAllAsync(_none);

        Assert.Equal(2, entries.Select(row => row.EntryId).Distinct().Count());
    }

    [Fact]
    public async Task AnUnknownVesselIsABug()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Log().AppendAsync(_entry with { VesselId = "elsewhere" }, _none)
        );
        Assert.Empty(await Log().ReadAllAsync(_none));
    }

    [Theory]
    [InlineData(AuditLimits.MaxTargetIdLength + 1, 1, 1)]
    [InlineData(1, AuditLimits.MaxChangedFields + 1, 1)]
    [InlineData(1, 1, AuditLimits.MaxFieldNameLength + 1)]
    [InlineData(1, 1, 0)]
    public async Task EntriesOverTheLimitsAreBugsAndAreNotWritten(
        int targetIdLength,
        int fieldCount,
        int fieldNameLength
    )
    {
        AuditEntry entry = _entry with
        {
            TargetId = new string('t', targetIdLength),
            ChangedFields =
            [
                .. Enumerable
                    .Range(0, fieldCount)
                    .Select(_ => new string('f', fieldNameLength)),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Log().AppendAsync(entry, _none)
        );
        Assert.Empty(await Log().ReadAllAsync(_none));
    }

    [Fact]
    public async Task EntriesAtTheLimitsAreKept()
    {
        AuditEntry entry = _entry with
        {
            TargetId = new string('t', AuditLimits.MaxTargetIdLength),
            ChangedFields =
            [
                .. Enumerable
                    .Range(0, AuditLimits.MaxChangedFields)
                    .Select(_ => new string(
                        'f',
                        AuditLimits.MaxFieldNameLength
                    )),
            ],
        };

        await Log().AppendAsync(entry, _none);

        (string EntryId, AuditEntry Entry) kept = Assert.Single(
            await Log().ReadAllAsync(_none)
        );
        Assert.Equal(
            AuditLimits.MaxChangedFields,
            kept.Entry.ChangedFields.Count
        );
    }

    [Fact]
    public async Task AppendsFromTwoConnectionsAreAllKept()
    {
        SqliteAuditLog first = Log();
        SqliteAuditLog second = Log();

        static async Task AppendAsync(SqliteAuditLog log, string target)
        {
            for (int entryIdx = 0; entryIdx < 40; entryIdx++)
            {
                await log.AppendAsync(
                    _entry with
                    {
                        TargetId = $"{target}{entryIdx}",
                    },
                    _none
                );
            }
        }

        await Task.WhenAll(
            Task.Run(() => AppendAsync(first, "a")),
            Task.Run(() => AppendAsync(second, "b"))
        );

        IReadOnlyList<(string EntryId, AuditEntry Entry)> entries = await Log()
            .ReadAllAsync(_none);
        Assert.Equal(80, entries.Count);
        Assert.Equal(80, entries.Select(row => row.EntryId).Distinct().Count());
        // Each connection's own entries are in the order it appended them.
        Assert.Equal(
            Enumerable.Range(0, 40).Select(entryIdx => $"a{entryIdx}"),
            entries
                .Select(row => row.Entry.TargetId)
                .Where(target => target.StartsWith('a'))
        );
    }

    [Fact]
    public async Task ACancelledAppendThrowsAndWritesNothing()
    {
        using CancellationTokenSource cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Log().AppendAsync(_entry, cancelled.Token)
        );
        Assert.Empty(await Log().ReadAllAsync(_none));
    }
}
