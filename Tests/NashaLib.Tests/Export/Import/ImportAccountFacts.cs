/*
 * Module Name
 *
 *      ImportAccountFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      The import makes sure an account exists for every person in the
 *      archive before it writes anything: disabled, never deleted, counted in
 *      the audit without emails, and refused for a person with no email.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportAccountFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","projectId":"p1","title":"Winch","assignedTo":"old-1","stamp":{"createdBy":"old-1","updatedBy":"old-2","createdAt":1,"updatedAt":2}}""";

    private const string Anna =
        """{"id":"person:old-1","type":"person","vesselId":"nasha","objectId":"old-1","displayName":"Anna","email":"anna@example.org","roles":["crew"]}""";

    private const string Ben =
        """{"id":"person:old-2","type":"person","vesselId":"nasha","objectId":"old-2","displayName":"Ben","email":"ben@example.org","roles":["editor"]}""";

    private const string NoEmail =
        """{"id":"person:old-3","type":"person","vesselId":"nasha","objectId":"old-3","displayName":"Cy","roles":[]}""";

    private static ImportTestArchive Archive(params string[] people) =>
        ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] = [Project, .. people],
            }
        );

    private static async Task<JsonObject> StoredAsync(
        ImportRig rig,
        string id
    ) =>
        (JsonObject)
            JsonNode.Parse(
                (
                    await rig.Targets["logbook"]
                        .FindAsync("nasha", id, CancellationToken.None)
                )!.Json
            )!;

    [Fact]
    public async Task ADryRunListsTheAccountsItWouldCreateAndCreatesNone()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts);
        using ImportTestArchive archive = Archive(Anna, Ben);

        Result result = await rig.RunAsync(
            archive,
            environment: NashaEnvironment.Prod
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Empty(accounts.Created);
        Assert.Contains("tenant Test tenant", rig.Output);
        Assert.Contains("2 to create (disabled, no invitation)", rig.Output);
        Assert.Contains("create   Anna", rig.Output);
        Assert.Contains("anna@example.org", rig.Output);
        Assert.Contains("Dry run", rig.Output);
        Assert.Null(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:p1", CancellationToken.None)
        );
        Assert.Empty(rig.Audit.Entries);
    }

    [Fact]
    public async Task ApplyCreatesDisabledAccountsMovesWorkAndWritesDisabledPeople()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts, true, "yes", "yes");
        using ImportTestArchive archive = Archive(Anna, Ben);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(
            ["anna@example.org", "ben@example.org"],
            accounts.Created.Select(created => created.Email)
        );
        string annaId = accounts
            .Accounts.Single(account => account.Email == "anna@example.org")
            .ObjectId;
        JsonObject project = await StoredAsync(rig, "project:p1");
        Assert.Equal(annaId, (string?)project["assignedTo"]);
        JsonObject person = await StoredAsync(rig, $"person:{annaId}");
        Assert.Equal(
            ImportTestArchive.Start.AddDays(1).ToUnixTimeMilliseconds(),
            (long?)person["disabledAt"]
        );
        Assert.Empty(person["roles"]!.AsArray());
        Assert.Equal("Anna", (string?)person["displayName"]);
        Assert.Contains("Verify: 0 differences.", rig.Output);
        AuditEntry entry = Assert.Single(rig.Audit.Entries, entry =>
            entry.Action == AuditActions.ImportRun
        );
        Assert.Contains("accounts.created=2", entry.ChangedFields);
        Assert.DoesNotContain(
            "example.org",
            string.Join(' ', entry.ChangedFields) + entry.TargetId + entry.Actor
        );
    }

    [Fact]
    public async Task TheMapCheckAcceptsTheNewIdsWhenADirectoryIsAlsoSupplied()
    {
        FakeImportAccounts accounts = new();
        accounts.Accounts.Add(
            new ImportAccount(
                "eeeeeeee-0000-4000-8000-000000000003",
                "ben@example.org",
                true
            )
        );
        ImportRig rig = new(accounts, new EmptyDirectory(), true, "yes", "yes");
        using ImportTestArchive archive = Archive(Anna, Ben);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Single(accounts.Created);
    }

    private sealed class EmptyDirectory : IPeopleDirectory
    {
        public Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<PortalPerson>>([]);
    }

    [Fact]
    public async Task AnAccountThatExistsIsMatchedByEmailAndNothingIsCreatedForIt()
    {
        FakeImportAccounts accounts = new();
        accounts.Accounts.Add(
            new ImportAccount(
                "eeeeeeee-0000-4000-8000-000000000001",
                "anna@example.org",
                true
            )
        );
        ImportRig rig = new(accounts, true, "yes", "yes");
        using ImportTestArchive archive = Archive(Anna, Ben);

        await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(
            ["ben@example.org"],
            accounts.Created.Select(created => created.Email)
        );
        JsonObject project = await StoredAsync(rig, "project:p1");
        Assert.Equal(
            "eeeeeeee-0000-4000-8000-000000000001",
            (string?)project["assignedTo"]
        );
        JsonObject enabled = await StoredAsync(
            rig,
            "person:eeeeeeee-0000-4000-8000-000000000001"
        );
        Assert.Null(enabled["disabledAt"]);
    }

    [Fact]
    public async Task AMatchedAccountThatIsDisabledWritesADisabledPerson()
    {
        FakeImportAccounts accounts = new();
        accounts.Accounts.Add(
            new ImportAccount(
                "eeeeeeee-0000-4000-8000-000000000002",
                "anna@example.org",
                false
            )
        );
        ImportRig rig = new(accounts, true, "yes");
        using ImportTestArchive archive = Archive(Anna);

        await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Empty(accounts.Created);
        JsonObject person = await StoredAsync(
            rig,
            "person:eeeeeeee-0000-4000-8000-000000000002"
        );
        Assert.NotNull(person["disabledAt"]);
    }

    [Fact]
    public async Task APersonWithNoEmailStopsTheImportBeforeAnythingIsCreatedOrWritten()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts, true, "yes", "yes");
        using ImportTestArchive archive = Archive(Anna, NoEmail);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("Cy", rig.Output);
        Assert.Contains("has no email", rig.Output);
        Assert.Empty(accounts.Created);
        Assert.Null(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:p1", CancellationToken.None)
        );
        Assert.Empty(rig.Audit.Entries);
    }

    [Fact]
    public async Task TwoAccountsWithOneEmailStopTheImport()
    {
        FakeImportAccounts accounts = new();
        accounts.Accounts.Add(
            new ImportAccount("a-1", "anna@example.org", true)
        );
        accounts.Accounts.Add(
            new ImportAccount("a-2", "anna@example.org", true)
        );
        ImportRig rig = new(accounts, true, "yes", "yes");
        using ImportTestArchive archive = Archive(Anna);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("more than one account", rig.Output);
        Assert.Empty(accounts.Created);
    }

    [Fact]
    public async Task AnAnswerOtherThanYesCreatesNothing()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts, true, "yes", "no");
        using ImportTestArchive archive = Archive(Anna);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
        Assert.Empty(accounts.Created);
        Assert.Null(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:p1", CancellationToken.None)
        );
    }

    [Fact]
    public async Task RedirectedInputCreatesNothing()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts, false);
        using ImportTestArchive archive = Archive(Anna);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
        Assert.Empty(accounts.Created);
    }

    [Fact]
    public async Task AFailureHalfWayIsAuditedWithTheCountAndStopsTheImport()
    {
        FakeImportAccounts accounts = new() { FailOnCreate = 2 };
        ImportRig rig = new(accounts, true, "yes", "yes");
        using ImportTestArchive archive = Archive(Anna, Ben);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
        Assert.Contains(
            "1 of 2 account(s) were created",
            result.Error!.Message
        );
        AuditEntry entry = Assert.Single(rig.Audit.Entries);
        Assert.Contains("accounts.created=1", entry.ChangedFields);
        Assert.Contains("failed=true", entry.ChangedFields);
        Assert.Null(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:p1", CancellationToken.None)
        );
    }

    [Fact]
    public async Task ASecondRunCreatesNothingAndWritesNothing()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts, true, "yes", "yes", "yes");
        using ImportTestArchive archive = Archive(Anna, Ben);
        await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );
        int created = accounts.Created.Count;

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(created, accounts.Created.Count);
        Assert.Contains("0 to create", rig.Output);
        Assert.Contains("documents: 0 written", rig.Output);
    }

    [Fact]
    public async Task LocalNeverTouchesTheTenant()
    {
        FakeImportAccounts accounts = new();
        ImportRig rig = new(accounts);
        using ImportTestArchive archive = Archive(Anna, NoEmail);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Local
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Empty(accounts.Created);
        Assert.DoesNotContain("Accounts in tenant", rig.Output);
    }
}
