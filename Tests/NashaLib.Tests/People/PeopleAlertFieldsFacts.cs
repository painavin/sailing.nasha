/*
 * Module Name
 *
 *      PeopleAlertFieldsFacts.cs
 *
 *      A person's alarm channels live on their record and a sign-in must never
 *      erase them: every write path that is not an alert change carries the
 *      Pushover key, its date, the alert email and the open attempt over, in
 *      the in-memory store and in the document store alike.
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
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
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class PeopleAlertFieldsFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly Guid _id = new(
        "cccccccc-0000-4000-8000-000000000001"
    );

    private static readonly DateTimeOffset _start = new(
        2026,
        12,
        11,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly PendingPushoverAttempt _pending = new(
        "hashhashhashhashhashhashhashhashhashhashhas",
        _start.AddMinutes(15),
        PendingPushoverKind.Subscribe
    );

    private static PersonSignIn SignIn(
        string name = "Alex Crew",
        string email = "alex@example.com",
        params string[] roles
    ) =>
        new(
            _id.ToString("D"),
            name,
            email,
            roles.Length == 0 ? ["crew"] : roles
        );

    // Both stores behind the same two interfaces; the document store runs on
    // the fake container the other people facts use.
    public sealed record Rig(
        IPeopleRecorder Recorder,
        IPeopleAlertStore Alerts,
        FakeTimeProvider Time,
        Func<int> Writes
    );

    public static TheoryData<string> Stores() => ["memory", "documents"];

    private static Rig Build(string store)
    {
        FakeTimeProvider time = new(_start);
        if (store == "memory")
        {
            InMemoryPeopleStore memory = new(time);
            return new Rig(memory, memory, time, () => memory.Writes);
        }

        FakeLogbookDocuments documents = new();
        CosmosPeopleStore cosmos = new(documents, time);
        return new Rig(cosmos, cosmos, time, () => 0);
    }

    private static async Task GiveAlertFieldsAsync(Rig rig)
    {
        Result<PersonRecord> given = await rig.Alerts.UpdateAsync(
            _id.ToString("D"),
            person =>
                person with
                {
                    PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                    PushoverSubscribedAt = _start,
                    AlertEmail = "alex.alerts@example.com",
                    PendingPushover = _pending,
                },
            None
        );
        Assert.True(given.IsSuccess, given.Error?.Message);
    }

    private static void AssertAlertFieldsKept(PersonRecord person)
    {
        Assert.Equal("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", person.PushoverKey);
        Assert.Equal(_start, person.PushoverSubscribedAt);
        Assert.Equal("alex.alerts@example.com", person.AlertEmail);
        Assert.Equal(_pending, person.PendingPushover);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ASignInThatChangesTheNameKeepsEveryAlertField(
        string store
    )
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);
        await GiveAlertFieldsAsync(rig);

        SignInRecording recorded = await rig.Recorder.RecordAsync(
            SignIn(name: "Alexandra Crew"),
            None
        );

        Assert.Equal(SignInRecording.Updated, recorded);
        PersonRecord stored = (
            await rig.Alerts.GetAsync(_id.ToString("D"), None)
        )!;
        Assert.Equal("Alexandra Crew", stored.DisplayName);
        AssertAlertFieldsKept(stored);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ASignInThatChangesTheRolesOrTheEmailKeepsEveryAlertField(
        string store
    )
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);
        await GiveAlertFieldsAsync(rig);

        await rig.Recorder.RecordAsync(
            SignIn(roles: ["crew", "lookout"]),
            None
        );
        await rig.Recorder.RecordAsync(
            SignIn(email: "alex.new@example.com", roles: ["crew", "lookout"]),
            None
        );

        AssertAlertFieldsKept(
            (await rig.Alerts.GetAsync(_id.ToString("D"), None))!
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ADaysRefreshKeepsEveryAlertField(string store)
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);
        await GiveAlertFieldsAsync(rig);
        rig.Time.Advance(PersonRecord.RefreshAfter + TimeSpan.FromMinutes(1));

        SignInRecording recorded = await rig.Recorder.RecordAsync(
            SignIn(),
            None
        );

        Assert.Equal(SignInRecording.Updated, recorded);
        PersonRecord stored = (
            await rig.Alerts.GetAsync(_id.ToString("D"), None)
        )!;
        Assert.Equal(rig.Time.GetUtcNow(), stored.LastSeen);
        AssertAlertFieldsKept(stored);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AnAlertChangeAloneDoesNotMakeTheNextSignInRewriteTheRecord(
        string store
    )
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);
        await GiveAlertFieldsAsync(rig);
        int writesBefore = rig.Writes();

        SignInRecording recorded = await rig.Recorder.RecordAsync(
            SignIn(),
            None
        );

        Assert.Equal(SignInRecording.Unchanged, recorded);
        Assert.Equal(writesBefore, rig.Writes());
    }

    [Fact]
    public void TheWriteRuleIgnoresTheAlertFields()
    {
        PersonRecord signedIn = PersonRecord.From(SignIn(), _start);
        PersonRecord withAlerts = signedIn with
        {
            PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            AlertEmail = "alex.alerts@example.com",
            PendingPushover = _pending,
        };

        Assert.False(withAlerts.NeedsWrite(signedIn));
        Assert.False(signedIn.NeedsWrite(withAlerts));
    }

    [Fact]
    public void ACarriedOverRecordTakesTheStoredAlertFieldsAndNothingElse()
    {
        PersonRecord stored = PersonRecord.From(SignIn(), _start) with
        {
            PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            PushoverSubscribedAt = _start,
            AlertEmail = "alex.alerts@example.com",
            PendingPushover = _pending,
        };
        PersonRecord signedIn = PersonRecord.From(
            SignIn(name: "New Name"),
            _start.AddHours(1)
        );

        PersonRecord carried = signedIn.WithStoredFieldsOf(stored);

        Assert.Equal("New Name", carried.DisplayName);
        Assert.Equal(_start.AddHours(1), carried.LastSeen);
        AssertAlertFieldsKept(carried);
        Assert.Same(signedIn, signedIn.WithStoredFieldsOf(null));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task SigningInAgainAfterADisableKeepsDisabledAtAndTheAlertFields(
        string store
    )
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);
        await GiveAlertFieldsAsync(rig);
        await rig.Alerts.UpdateAsync(
            _id.ToString("D"),
            person => person with { DisabledAt = _start },
            None
        );

        await rig.Recorder.RecordAsync(SignIn(), None);

        PersonRecord stored = (
            await rig.Alerts.GetAsync(_id.ToString("D"), None)
        )!;
        Assert.NotNull(stored.DisabledAt);
        Assert.False(stored.CanBeAlerted);
        AssertAlertFieldsKept(stored);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AFirstSignInCreatesARecordWithNoAlertFields(string store)
    {
        Rig rig = Build(store);

        await rig.Recorder.RecordAsync(SignIn(), None);

        PersonRecord stored = (
            await rig.Alerts.GetAsync(_id.ToString("D"), None)
        )!;
        Assert.Null(stored.PushoverKey);
        Assert.Null(stored.PushoverSubscribedAt);
        Assert.Null(stored.AlertEmail);
        Assert.Null(stored.PendingPushover);
    }

    // ---- the alert store itself

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AnAlertChangeKeepsTheSignInFields(string store)
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);

        await GiveAlertFieldsAsync(rig);

        PersonRecord stored = (
            await rig.Alerts.GetAsync(_id.ToString("D"), None)
        )!;
        Assert.Equal("Alex Crew", stored.DisplayName);
        Assert.Equal("alex@example.com", stored.Email);
        Assert.Equal(["crew"], stored.Roles);
        Assert.Equal(_start, stored.LastSeen);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ChangingSomeoneWhoNeverSignedInIsNotFoundAndAFailedChangeWritesNothing(
        string store
    )
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);

        Result<PersonRecord> unknown = await rig.Alerts.UpdateAsync(
            Guid.NewGuid().ToString("D"),
            person => person,
            None
        );
        Result<PersonRecord> refused = await rig.Alerts.UpdateAsync(
            _id.ToString("D"),
            _ => Error.Validation("No."),
            None
        );

        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
        Assert.Equal("No.", refused.Error!.Message);
        Assert.Null(
            (await rig.Alerts.GetAsync(_id.ToString("D"), None))!.PushoverKey
        );
        Assert.Null(
            await rig.Alerts.GetAsync(Guid.NewGuid().ToString("D"), None)
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task TheRecordsListHoldsEveryoneInAStableOrder(string store)
    {
        Rig rig = Build(store);
        await rig.Recorder.RecordAsync(SignIn(), None);
        await rig.Recorder.RecordAsync(
            new PersonSignIn(
                "cccccccc-0000-4000-8000-000000000002",
                "Sam",
                "sam@example.com",
                ["owner"]
            ),
            None
        );

        IReadOnlyList<PersonRecord> all = await rig.Alerts.ListRecordsAsync(
            None
        );

        Assert.Equal(2, all.Count);
        Assert.Contains(all, person => person.DisplayName == "Sam");
    }

    [Fact]
    public async Task TheDirectoryListNeverCarriesAKeyOrAnAlertEmail()
    {
        InMemoryPeopleStore store = new(new FakeTimeProvider(_start));
        await store.RecordAsync(SignIn(), None);
        await store.UpdateAsync(
            _id.ToString("D"),
            person =>
                person with
                {
                    PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                    AlertEmail = "alex.alerts@example.com",
                },
            None
        );

        IReadOnlyList<PortalPerson> listed = await store.ListAsync(None);

        string text = System.Text.Json.JsonSerializer.Serialize(listed);
        Assert.DoesNotContain("uAAAA", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "alerts@example.com",
            text,
            StringComparison.Ordinal
        );
    }

    // ---- the stored document

    [Fact]
    public void TheDocumentRoundTripsEveryAlertFieldWithTheKindAsWordsAndTheTimesAsEpochMilliseconds()
    {
        PersonRecord person = PersonRecord.From(SignIn(), _start) with
        {
            PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            PushoverSubscribedAt = _start,
            AlertEmail = "alex.alerts@example.com",
            PendingPushover = _pending with
            {
                Kind = PendingPushoverKind.Unsubscribe,
            },
        };

        JsonObject document = CosmosDocumentMapping.ToDocument(person);
        PersonRecord back = CosmosDocumentMapping.ToPerson(document);

        Assert.Equal(
            "Unsubscribe",
            document["pendingPushover"]!["kind"]!.GetValue<string>()
        );
        Assert.Equal(
            _start.ToUnixTimeMilliseconds(),
            document["pushoverSubscribedAt"]!.GetValue<long>()
        );
        Assert.Equal(
            _pending.ExpiresAt.ToUnixTimeMilliseconds(),
            document["pendingPushover"]!["expiresAt"]!.GetValue<long>()
        );
        Assert.Equal(person.PushoverKey, back.PushoverKey);
        Assert.Equal(person.PushoverSubscribedAt, back.PushoverSubscribedAt);
        Assert.Equal(person.AlertEmail, back.AlertEmail);
        Assert.Equal(person.PendingPushover, back.PendingPushover);
    }

    [Fact]
    public void ADocumentWrittenBeforeTheAlertFieldsExistedReadsAsHavingNone()
    {
        JsonObject old = CosmosDocumentMapping.ToDocument(
            PersonRecord.From(SignIn(), _start)
        );
        foreach (
            string name in new[]
            {
                "pushoverKey",
                "pushoverSubscribedAt",
                "alertEmail",
                "pendingPushover",
            }
        )
        {
            old.Remove(name);
        }

        PersonRecord read = CosmosDocumentMapping.ToPerson(old);

        Assert.Null(read.PushoverKey);
        Assert.Null(read.PendingPushover);
        Assert.False(read.HasPushover);
    }

    [Fact]
    public void OnlyAPersonWithAWorkingRoleWhoHasNotLeftCanBeAlerted()
    {
        PersonRecord crew = PersonRecord.From(SignIn(), _start);

        Assert.True(crew.CanBeAlerted);
        Assert.False((crew with { DisabledAt = _start }).CanBeAlerted);
        Assert.False((crew with { Roles = [] }).CanBeAlerted);
        Assert.False((crew with { Roles = ["guest"] }).CanBeAlerted);
        Assert.True((crew with { Roles = ["lookout"] }).CanBeAlerted);
    }
}
