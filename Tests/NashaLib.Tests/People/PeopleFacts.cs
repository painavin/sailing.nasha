/*
 * Module Name
 *
 *      PeopleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      The people list built from sign-ins: name derivation, when a sign-in is
 *      written, the Cosmos document, recording in the roles function, and that
 *      the stored email never reaches an API response (it may reach logs,
 *      observability section 1).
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
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class PersonNamesFacts
{
    private static readonly IReadOnlySet<Role> _editor = new HashSet<Role>
    {
        Role.Editor,
        Role.Crew,
    };

    private static readonly IReadOnlySet<Role> _none = new HashSet<Role>();

    [Fact]
    public void TheNameClaimWins() =>
        Assert.Equal(
            "Sam Q",
            PersonNames.Derive("  Sam Q ", "other@example.invalid", _editor)
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("Unknown")]
    public void AnEmptyOrUnknownNameFallsBackToTheEmailsLocalPart(
        string? claim
    ) =>
        Assert.Equal(
            "sam.q",
            PersonNames.Derive(claim, "Sam.Q@Example.invalid", _editor)
        );

    [Fact]
    public void ANameThatIsAnAddressBecomesItsLocalPart() =>
        Assert.Equal(
            "sam",
            PersonNames.Derive("sam@example.invalid", null, _editor)
        );

    [Theory]
    [InlineData("no-at-sign")]
    [InlineData("@example.invalid")]
    [InlineData("sam@")]
    [InlineData("a@b@c.invalid")]
    [InlineData("sam @example.invalid")]
    [InlineData("")]
    [InlineData(null)]
    public void AnOddEmailFallsBackToTheRoleName(string? email) =>
        Assert.Equal("Editor", PersonNames.Derive(null, email, _editor));

    [Fact]
    public void WithNothingAtAllTheNameIsUnnamed() =>
        Assert.Equal(
            PersonNames.Unnamed,
            PersonNames.Derive("unknown", "x", _none)
        );

    [Fact]
    public void ALongOrControlLadenNameIsCleaned()
    {
        string name = PersonNames.Derive(
            "A\u0007B" + new string('x', 300),
            null,
            _none
        );

        Assert.StartsWith("ABx", name, StringComparison.Ordinal);
        Assert.Equal(PersonNames.MaxNameLength, name.Length);
    }

    [Theory]
    [InlineData("  Sam@Example.INVALID ", "sam@example.invalid")]
    [InlineData("nope", null)]
    [InlineData("a b@c.invalid", null)]
    public void EmailsAreTrimmedLowerCaseOrDropped(
        string email,
        string? expected
    ) => Assert.Equal(expected, PersonNames.NormalizeEmail(email));
}

public class PeopleStoreFacts
{
    private static readonly DateTimeOffset _start = new(
        2026,
        12,
        8,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private const string Id = "cccccccc-0000-4000-8000-000000000001";

    private static PersonSignIn SignIn(
        string name = "Sam",
        string? email = "Sam@Example.invalid",
        params string[] roles
    ) =>
        new(
            Id.ToUpperInvariant(),
            name,
            email,
            roles.Length == 0 ? ["crew"] : roles
        );

    // Each store behind the same interfaces, with a count of the writes it
    // made.
    private sealed record Store(
        IPeopleDirectory Directory,
        IPeopleRecorder Recorder,
        Func<int> Writes,
        FixedTimeProvider Clock
    );

    public static TheoryData<string> Stores => new() { "memory", "cosmos" };

    private static Store Make(string kind)
    {
        FixedTimeProvider clock = new(_start);
        if (kind == "memory")
        {
            InMemoryPeopleStore memory = new(clock);
            return new Store(memory, memory, () => memory.Writes, clock);
        }

        CountingDocuments documents = new();
        CosmosPeopleStore cosmos = new(documents, clock);
        return new Store(cosmos, cosmos, () => documents.Writes, clock);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AFirstSignInIsStoredAndListed(string kind)
    {
        Store store = Make(kind);

        await store.Recorder.RecordAsync(
            SignIn(roles: ["owner", "crew", "crew"]),
            CancellationToken.None
        );

        PortalPerson person = Assert.Single(
            await store.Directory.ListAsync(CancellationToken.None)
        );
        Assert.Equal(Id, person.ObjectId);
        Assert.Equal("Sam", person.DisplayName);
        Assert.Equal("sam@example.invalid", person.Email);
        Assert.Equal(["crew", "owner"], person.Roles);
        Assert.Equal(1, store.Writes());
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AnUnchangedSignInWithinADayWritesNothing(string kind)
    {
        Store store = Make(kind);
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        store.Clock.Now = _start + PersonRecord.RefreshAfter;
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        Assert.Equal(1, store.Writes());
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ASignInMoreThanADayLaterRefreshesLastSeen(string kind)
    {
        Store store = Make(kind);
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        store.Clock.Now =
            _start + PersonRecord.RefreshAfter + TimeSpan.FromSeconds(1);
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        Assert.Equal(2, store.Writes());
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AClockThatMovedBackWritesNothing(string kind)
    {
        Store store = Make(kind);
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        store.Clock.Now = _start.AddDays(-3);
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        Assert.Equal(1, store.Writes());
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AChangedNameEmailOrRolesIsWritten(string kind)
    {
        Store store = Make(kind);
        await store.Recorder.RecordAsync(SignIn(), CancellationToken.None);

        await store.Recorder.RecordAsync(
            SignIn(name: "Sam R"),
            CancellationToken.None
        );
        await store.Recorder.RecordAsync(
            SignIn(name: "Sam R", email: "new@example.invalid"),
            CancellationToken.None
        );
        await store.Recorder.RecordAsync(
            SignIn(
                name: "Sam R",
                email: "new@example.invalid",
                roles: "editor"
            ),
            CancellationToken.None
        );

        Assert.Equal(4, store.Writes());
        PortalPerson person = Assert.Single(
            await store.Directory.ListAsync(CancellationToken.None)
        );
        Assert.Equal(
            ("Sam R", "new@example.invalid", "editor"),
            (person.DisplayName, person.Email, Assert.Single(person.Roles))
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task RolesInADifferentOrderAreNotAChange(string kind)
    {
        Store store = Make(kind);
        await store.Recorder.RecordAsync(
            SignIn(roles: ["owner", "crew"]),
            CancellationToken.None
        );

        await store.Recorder.RecordAsync(
            SignIn(roles: ["crew", "owner"]),
            CancellationToken.None
        );

        Assert.Equal(1, store.Writes());
    }

    [Fact]
    public async Task TheCosmosDocumentIsPersonColonObjectIdInTheNashaPartition()
    {
        FakeLogbookDocuments documents = new();
        CosmosPeopleStore store = new(documents, new FixedTimeProvider(_start));

        await store.RecordAsync(SignIn(), CancellationToken.None);

        JsonObject? raw = documents.Raw(Vessels.Nasha, $"person:{Id}");
        Assert.NotNull(raw);
        Assert.Equal("person", (string?)raw["type"]);
        Assert.Equal(Vessels.Nasha, (string?)raw["vesselId"]);
        Assert.Equal(Id, (string?)raw["objectId"]);
        Assert.Equal("Sam", (string?)raw["displayName"]);
        Assert.Equal("sam@example.invalid", (string?)raw["email"]);
        Assert.Equal("crew", (string?)raw["roles"]![0]);
        Assert.Equal(
            new DateTimeOffset(
                2026,
                12,
                8,
                12,
                0,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds(),
            (long?)raw["lastSeen"]
        );
    }

    [Fact]
    public void TheMappingRoundTripsAndRefusesAnotherType()
    {
        PersonRecord record = new(Id, "Sam", null, ["crew"], _start);

        JsonObject document = CosmosDocumentMapping.ToDocument(record);

        Assert.Equal(
            record.DisplayName,
            CosmosDocumentMapping.ToPerson(document).DisplayName
        );
        document["type"] = "task";
        Assert.Throws<InvalidDataException>(() =>
            CosmosDocumentMapping.ToPerson(document)
        );
    }

    [Fact]
    public async Task OnlyPeopleHoldingAnAssignableRoleAreAssignableAndTheRestKeepTheirNames()
    {
        Store store = Make("memory");
        string crewId = "cccccccc-0000-4000-8000-0000000000c1";
        string shoreId = "cccccccc-0000-4000-8000-0000000000c2";
        await store.Recorder.RecordAsync(
            new PersonSignIn(crewId, "Alex", null, ["crew"]),
            CancellationToken.None
        );
        await store.Recorder.RecordAsync(
            new PersonSignIn(shoreId, "Sam Shore", null, ["lookout"]),
            CancellationToken.None
        );

        LogbookPeople people = LogbookPeople.From(
            await store.Directory.ListAsync(CancellationToken.None),
            new LogbookOptions()
        );

        Assert.Equal(["Alex"], people.Assignable.Select(person => person.Name));
        Assert.Equal("Sam Shore", people.NameOf(shoreId));
        Assert.Null(people.NameOf("cccccccc-0000-4000-8000-0000000000c3"));
    }

    // Counts creates and replaces, over the same fake the Cosmos store contract
    // facts use.
    private sealed class CountingDocuments : ILogbookDocuments
    {
        private readonly FakeLogbookDocuments _inner = new();

        public int Writes { get; private set; }

        public Task<StoredDocument?> ReadAsync(
            string vesselId,
            string id,
            CancellationToken cancellationToken
        ) => _inner.ReadAsync(vesselId, id, cancellationToken);

        public Task<DocumentWrite> CreateAsync(
            string vesselId,
            System.Text.Json.Nodes.JsonObject document,
            CancellationToken cancellationToken
        )
        {
            Writes++;
            return _inner.CreateAsync(vesselId, document, cancellationToken);
        }

        public Task<DocumentWrite> ReplaceAsync(
            string vesselId,
            System.Text.Json.Nodes.JsonObject document,
            string ifMatch,
            CancellationToken cancellationToken
        )
        {
            Writes++;
            return _inner.ReplaceAsync(
                vesselId,
                document,
                ifMatch,
                cancellationToken
            );
        }

        public Task<DocumentWrite> DeleteAsync(
            string vesselId,
            string id,
            string? ifMatch,
            CancellationToken cancellationToken
        ) => _inner.DeleteAsync(vesselId, id, ifMatch, cancellationToken);

        public Task<BatchWrite> ReplaceAndCreateAsync(
            string vesselId,
            System.Text.Json.Nodes.JsonObject replacement,
            string ifMatch,
            IReadOnlyList<System.Text.Json.Nodes.JsonObject> creations,
            CancellationToken cancellationToken
        ) =>
            _inner.ReplaceAndCreateAsync(
                vesselId,
                replacement,
                ifMatch,
                creations,
                cancellationToken
            );

        public Task<DocumentWrite> DeleteBatchAsync(
            string vesselId,
            IReadOnlyList<string> ids,
            CancellationToken cancellationToken
        ) => _inner.DeleteBatchAsync(vesselId, ids, cancellationToken);

        public Task<IReadOnlyList<StoredDocument>> QueryAsync(
            string vesselId,
            LogbookQuery query,
            CancellationToken cancellationToken
        ) => _inner.QueryAsync(vesselId, query, cancellationToken);

        public Task<int> CountAsync(
            string vesselId,
            LogbookQuery query,
            CancellationToken cancellationToken
        ) => _inner.CountAsync(vesselId, query, cancellationToken);
    }
}

public class RecordingInRolesApiFacts
{
    private const string Address = "private.person@example.invalid";

    private static readonly Guid _objectId = new(
        "dddddddd-0000-4000-8000-000000000001"
    );

    private sealed class ThrowingRecorder : IPeopleRecorder
    {
        public Task<SignInRecording> RecordAsync(
            PersonSignIn signIn,
            CancellationToken cancellationToken
        ) =>
            throw new InvalidOperationException(
                $"Cosmos refused {signIn.Email}"
            );
    }

    private static Stream Body(
        string provider,
        Guid objectId,
        params (string Type, string Value)[] claims
    ) =>
        new MemoryStream(
            Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(
                    new
                    {
                        identityProvider = provider,
                        userId = "x",
                        userDetails = objectId.ToString("D"),
                        claims = new[]
                        {
                            new { typ = "oid", val = objectId.ToString("D") },
                        }
                            .Concat(
                                claims.Select(claim => new
                                {
                                    typ = claim.Type,
                                    val = claim.Value,
                                })
                            )
                            .ToArray(),
                    }
                )
            )
        );

    private static RolesApi Api(
        IPeopleRecorder recorder,
        FakeLogger<RolesApi> logger
    ) =>
        new(
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            ),
            recorder,
            logger
        );

    [Fact]
    public async Task ASignInIsRecordedWithItsDerivedNameAndRoles()
    {
        InMemoryPeopleStore store = new(TimeProvider.System);

        GetRolesResponse result = await Api(store, new())
            .GetRolesAsync(
                Body(
                    "entra",
                    _objectId,
                    ("name", "Pat"),
                    ("email", Address),
                    ("roles", "editor")
                ),
                CancellationToken.None
            );

        Assert.Equal(["editor"], result.Roles);
        PortalPerson person = Assert.Single(
            await store.ListAsync(CancellationToken.None)
        );
        Assert.Equal(
            ("Pat", Address, "editor"),
            (person.DisplayName, person.Email, Assert.Single(person.Roles))
        );
    }

    [Fact]
    public async Task APersonWithNoNameClaimGetsTheEmailsLocalPartAndNoRoleIsStillRecorded()
    {
        InMemoryPeopleStore store = new(TimeProvider.System);

        await Api(store, new())
            .GetRolesAsync(
                Body("entra", _objectId, ("email", Address)),
                CancellationToken.None
            );

        PortalPerson person = Assert.Single(
            await store.ListAsync(CancellationToken.None)
        );
        Assert.Equal("private.person", person.DisplayName);
        Assert.Empty(person.Roles);
    }

    [Fact]
    public async Task AnUnacceptedProviderAnInconsistentIdentityOrJunkRecordsNobody()
    {
        InMemoryPeopleStore store = new(TimeProvider.System);
        RolesApi api = Api(store, new());
        Guid other = Guid.NewGuid();

        await api.GetRolesAsync(
            Body("github", _objectId, ("roles", "owner")),
            CancellationToken.None
        );
        await api.GetRolesAsync(
            Body("dev", _objectId, ("roles", "owner")),
            CancellationToken.None
        );
        await api.GetRolesAsync(
            Body(
                "entra",
                _objectId,
                ("oid", other.ToString("D")),
                ("roles", "owner")
            ),
            CancellationToken.None
        );
        await api.GetRolesAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("not json")),
            CancellationToken.None
        );

        Assert.Empty(await store.ListAsync(CancellationToken.None));
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task AFailureToRecordStillReturnsTheRolesAndLogsAWarningNamingThePersonButNotTheMessage()
    {
        FakeLogger<RolesApi> logger = new();

        GetRolesResponse result = await Api(new ThrowingRecorder(), logger)
            .GetRolesAsync(
                Body(
                    "entra",
                    _objectId,
                    ("name", "Pat"),
                    ("email", Address),
                    ("roles", "owner")
                ),
                CancellationToken.None
            );

        Assert.Equal(["owner"], result.Roles);
        FakeLogRecord warning = Assert.Single(
            logger.Collector.GetSnapshot(),
            record =>
                record.Level == Microsoft.Extensions.Logging.LogLevel.Warning
        );
        Assert.Contains(
            "InvalidOperationException",
            warning.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            Address,
            warning.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains("Pat", warning.Message, StringComparison.Ordinal);
        Assert.Contains(
            _objectId.ToString("D"),
            warning.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(
            "roles=owner",
            warning.Message,
            StringComparison.Ordinal
        );
        Assert.All(logger.Collector.GetSnapshot(), record =>
        {
            // The exception's message (which repeats the address) is never
            // logged, so the address appears once.
            Assert.DoesNotContain(
                "Cosmos refused",
                record.Message,
                StringComparison.Ordinal
            );
            Assert.Null(record.Exception);
        });
    }

    [Fact]
    public async Task ACancelledRecordIsNotSwallowed()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Api(new InMemoryPeopleStore(TimeProvider.System), new())
                .GetRolesAsync(
                    Body("entra", _objectId, ("roles", "owner")),
                    cancelled.Token
                )
        );
    }
}

public class StoredEmailStaysPrivateFacts
{
    private const string Address = "stored.person@example.invalid";

    // Every response an Owner, Editor or Crew caller gets from the settings and
    // the project reads, as the site would see it.
    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.Editor)]
    [InlineData(Role.Crew)]
    public async Task NoResponseCarriesAStoredEmail(Role role)
    {
        LogbookApiFixture fixture = new();
        fixture.Directory.People.Clear();
        fixture.Directory.People.AddRange([
            new PortalPerson(
                LogbookApiFixture.OwnerId.ToString("D"),
                "Navin",
                ["owner"],
                Address
            ),
            new PortalPerson(
                LogbookApiFixture.EditorId.ToString("D"),
                "Shannon",
                ["editor"],
                Address
            ),
            new PortalPerson(
                LogbookApiFixture.CrewId.ToString("D"),
                "Alex",
                ["crew"],
                Address
            ),
        ]);
        NashaPrincipal caller = ApiHarness.SignedIn(
            LogbookApiFixture.OwnerId,
            role
        );

        Result<LogbookSettingsResponse> settings =
            await fixture.Api.GetSettingsAsync(
                caller,
                Vessels.Nasha,
                CancellationToken.None
            );
        Result<DashboardResponse> dashboard =
            await fixture.Api.GetDashboardAsync(
                caller,
                Vessels.Nasha,
                CancellationToken.None
            );
        Result<ProjectListResponse> list = await fixture.Api.ListProjectsAsync(
            caller,
            new ListProjectsQuery(Vessels.Nasha),
            CancellationToken.None
        );

        foreach (
            object? response in new object?[]
            {
                settings.Value,
                dashboard.Value,
                list.Value,
            }
        )
        {
            string json = JsonSerializer.Serialize(
                response,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            );
            Assert.DoesNotContain(
                Address,
                json,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain(
                "email",
                json,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }
}
