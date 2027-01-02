/*
 * Module Name
 *
 *      SettingsApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      Facts about SettingsApi: who may call what, the read-only Entra rows,
 *      the conflict body and the host wiring.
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
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsApiFacts
{
    private static readonly Guid _someone = Guid.Parse(
        "11111111-1111-1111-1111-111111111111"
    );

    private readonly InMemoryAuditLog _audit = new();

    private readonly SettingsApi _api;

    public SettingsApiFacts()
    {
        FakeTimeProvider time = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        InMemorySettingsStore store = new();
        SettingsReader reader = new(store, time);
        SettingsService service = new(
            store,
            reader,
            _audit,
            [],
            [
                new FakeTiles(),
                new FakeTiles(SettingsCatalog.GeoNamesChoiceSource),
                new FakeTiles(SettingsCatalog.SeamapChoiceSource),
            ],
            time
        );
        _api = new SettingsApi(
            service,
            new RoleGuard(),
            new FakePeople(),
            new ServiceIdentity("NashaWeb", "1.2.3+abcdef012345"),
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            )
        );
    }

    private static SettingsApi ApiWithRecipientsCheck()
    {
        FakeTimeProvider time = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        InMemorySettingsStore store = new();
        SettingsReader reader = new(store, time);
        SettingsService service = new(
            store,
            reader,
            new InMemoryAuditLog(),
            [],
            [],
            time,
            SettingsServiceFacts.WiredAlarmCatalog,
            SubscribedPeople.CheckOver(reader, time)
        );
        return new SettingsApi(
            service,
            new RoleGuard(),
            new FakePeople(),
            new ServiceIdentity("NashaWeb", "1.2.3+abcdef012345"),
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            )
        );
    }

    [Fact]
    public async Task TheAlertListRuleStillHoldsOnThePutRoute()
    {
        SettingsApi api = ApiWithRecipientsCheck();
        foreach (
            (string id, bool accepted) in new[]
            {
                (SubscribedPeople.NotSubscribed, false),
                ("00000000-0000-4000-8000-0000000000ff", false),
                (SubscribedPeople.First, true),
            }
        )
        {
            Result<SettingView> put = await api.SaveAsync(
                Owner,
                SettingKeys.AlertRecipients,
                new SaveSettingRequest(new JsonArray(id), Confirm: true),
                SettingsCodec.DefaultETag,
                CancellationToken.None
            );

            Assert.Equal(accepted, put.IsSuccess);
            if (!accepted)
            {
                Assert.Equal(ErrorKind.Validation, put.Error!.Kind);
                Assert.Equal(
                    AlertRecipientsCheck.NotSubscribedMessage,
                    put.Error.Message
                );
            }
        }
    }

    private static NashaPrincipal Owner =>
        ApiHarness.SignedIn(_someone, Role.Owner);

    [Fact]
    public async Task AnonymousIsRefusedForEveryCall()
    {
        NashaPrincipal anonymous = NashaPrincipal.Anonymous;
        Assert.Equal(
            ErrorKind.Forbidden,
            (await _api.ListAsync(anonymous, CancellationToken.None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.GetAsync(
                    anonymous,
                    SettingKeys.PublicDelayMinutes,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (await _api.ChangesAsync(anonymous, CancellationToken.None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.SaveAsync(
                    anonymous,
                    SettingKeys.PublicDelayMinutes,
                    new SaveSettingRequest(JsonValue.Create(1)),
                    SettingsCodec.DefaultETag,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.ResetAsync(
                    anonymous,
                    SettingKeys.PublicDelayMinutes,
                    SettingsCodec.DefaultETag,
                    false,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Empty(_audit.Entries);
    }

    [Theory]
    [InlineData(Role.Crew)]
    [InlineData(Role.Lookout)]
    [InlineData(Role.Guest)]
    public async Task CrewLookoutAndGuestSeeNothing(Role role)
    {
        NashaPrincipal principal = ApiHarness.SignedIn(_someone, role);
        Assert.Equal(
            ErrorKind.Forbidden,
            (await _api.ListAsync(principal, CancellationToken.None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.GetAsync(
                    principal,
                    SettingKeys.PublicPrivacyZones,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task AnEditorReadsOnlyTheRowsMarkedForEditorsAndNeverTheZonesOrAlarms()
    {
        NashaPrincipal editor = ApiHarness.SignedIn(_someone, Role.Editor);

        SettingsResponse listed = (
            await _api.ListAsync(editor, CancellationToken.None)
        ).Value;
        Assert.Equal(
            [
                "Nasha:People:Roles",
                "Nasha:People:RoleList",
                "Nasha:People:SignupWindow",
            ],
            listed.Settings.Select(view => view.Key).ToArray()
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.GetAsync(
                    editor,
                    SettingKeys.PublicPrivacyZones,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.GetAsync(
                    editor,
                    SettingKeys.AlertRecipients,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.SaveAsync(
                    editor,
                    SettingKeys.PublicDelayMinutes,
                    new SaveSettingRequest(JsonValue.Create(1)),
                    SettingsCodec.DefaultETag,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.ResetAsync(
                    editor,
                    SettingKeys.PublicDelayMinutes,
                    SettingsCodec.DefaultETag,
                    false,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task TheOwnerGetsTheWholeCatalogWithCategoriesAndNoZoneInTheEditorView()
    {
        SettingsResponse response = (
            await _api.ListAsync(Owner, CancellationToken.None)
        ).Value;
        Assert.Equal(9, response.Categories.Count);
        Assert.True(response.Settings.Count >= 97);
        Assert.Contains(response.Settings, view =>
            view.Key == SettingKeys.PublicPrivacyZones && view.Sensitive
        );
        Assert.Equal(
            "1.2.3",
            response
                .Settings.Single(view => view.Key == "Nasha:About:Version")
                .Value!.GetValue<string>()
        );
        Assert.Equal(
            "abcdef0",
            response
                .Settings.Single(view => view.Key == "Nasha:About:Build")
                .Value!.GetValue<string>()
        );
        Assert.Equal(
            "Local",
            response
                .Settings.Single(view => view.Key == "Nasha:About:Environment")
                .Value!.GetValue<string>()
        );
    }

    [Fact]
    public async Task TheBoatTimeZoneRowIsShownAsInformationWithItsStoredValueAndNoChoices()
    {
        SettingsResponse response = (
            await _api.ListAsync(Owner, CancellationToken.None)
        ).Value;

        SettingView row = Assert.Single(response.Settings, view =>
            view.Key.EndsWith(":BoatTimeZone", StringComparison.Ordinal)
        );
        Assert.Equal("fact", row.Kind);
        Assert.Equal("text", row.Type);
        Assert.Null(row.Choices);
        Assert.Equal("America/New_York", row.Value!.GetValue<string>());
        Assert.DoesNotContain(typeof(SettingView).GetProperties(), property =>
            property.Name == "ChoiceList"
        );
    }

    [Fact]
    public async Task TheBoatTimeZoneCannotBeSavedOrResetByAnOwnerAndNothingIsAudited()
    {
        string key = "Nasha:Logbook:BoatTimeZone";
        SettingView view = (
            await _api.GetAsync(Owner, key, CancellationToken.None)
        ).Value;

        Result<SettingView> saved = await _api.SaveAsync(
            Owner,
            key,
            new SaveSettingRequest(JsonValue.Create("Asia/Kolkata")),
            view.ETag,
            CancellationToken.None
        );
        Result<SettingView> reset = await _api.ResetAsync(
            Owner,
            key,
            view.ETag,
            confirm: true,
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, saved.Error!.Kind);
        Assert.Contains(
            "read-only",
            saved.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(ErrorKind.Validation, reset.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task TheRoleListHoldsTheCountsAndFirstPagesWithNoEmailAndNoDisabledPeople()
    {
        SettingView view = (
            await _api.GetAsync(
                Owner,
                SettingKeys.PeopleRoleList,
                CancellationToken.None
            )
        ).Value;

        JsonObject list = Assert.IsType<JsonObject>(view.Value);
        Assert.Equal(1, list["total"]!.GetValue<int>());
        JsonArray groups = (JsonArray)list["groups"]!;
        JsonObject owners = Assert.IsType<JsonObject>(groups[0]);
        Assert.Equal("owner", owners["role"]!.GetValue<string>());
        Assert.Equal(
            "Test Person",
            Assert.IsType<JsonObject>(
                Assert.Single((JsonArray)owners["people"]!)
            )["name"]!.GetValue<string>()
        );
        Assert.DoesNotContain(
            "example.com",
            view.Value!.ToJsonString(),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Disabled Person",
            view.Value!.ToJsonString(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Entra admin center",
            view.Help,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.Editor)]
    public async Task OwnersAndEditorsMayReadThePeopleListAndNobodyElseMay(
        Role allowed
    )
    {
        Assert.True(
            (
                await _api.PeopleAsync(
                    ApiHarness.SignedIn(_someone, allowed),
                    null,
                    null,
                    null,
                    null,
                    CancellationToken.None
                )
            ).IsSuccess
        );
        foreach (
            NashaPrincipal refused in new[]
            {
                NashaPrincipal.Anonymous,
                ApiHarness.SignedIn(_someone, Role.Crew),
                ApiHarness.SignedIn(_someone, Role.Lookout),
                ApiHarness.SignedIn(_someone),
            }
        )
        {
            Assert.Equal(
                ErrorKind.Forbidden,
                (
                    await _api.PeopleAsync(
                        refused,
                        null,
                        null,
                        null,
                        null,
                        CancellationToken.None
                    )
                )
                    .Error!
                    .Kind
            );
        }
    }

    [Fact]
    public async Task TheRoleIsCheckedBeforeAnyQueryTextIsRead()
    {
        NashaPrincipal crew = ApiHarness.SignedIn(_someone, Role.Crew);

        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await _api.PeopleAsync(
                    crew,
                    "nonsense",
                    "x",
                    "abc",
                    "!!",
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await _api.PeopleAsync(
                    Owner,
                    "nonsense",
                    null,
                    null,
                    null,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await _api.PeopleAsync(
                    Owner,
                    null,
                    null,
                    "abc",
                    null,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await _api.PeopleAsync(
                    Owner,
                    null,
                    null,
                    "-3",
                    null,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await _api.PeopleAsync(
                    Owner,
                    null,
                    null,
                    "51",
                    null,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await _api.PeopleAsync(
                    Owner,
                    null,
                    new string('x', 51),
                    null,
                    null,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task TheQueryNamesTheRoleSearchAndPageSize()
    {
        PeopleList list = (
            await _api.PeopleAsync(
                Owner,
                "owner",
                "TEST",
                "1",
                null,
                CancellationToken.None
            )
        ).Value;

        PeopleGroupPage owners = Assert.Single(list.Groups);
        Assert.Equal("Test Person", Assert.Single(owners.People).Name);
        Assert.Equal(1, list.Matching);
    }

    // Roles and sign-up stay in Entra: no PUT and no DELETE accepts those keys,
    // for any caller.
    [Theory]
    [InlineData("Nasha:People:Roles")]
    [InlineData("Nasha:People:RoleList")]
    [InlineData("Nasha:People:SignupWindow")]
    public async Task NoPutOrDeleteAcceptsTheRoleAndSignUpRows(string key)
    {
        SettingView view = (
            await _api.GetAsync(Owner, key, CancellationToken.None)
        ).Value;
        Assert.False(view.Wired);

        Result<SettingView> put = await _api.SaveAsync(
            Owner,
            key,
            new SaveSettingRequest(JsonValue.Create("closed"), Confirm: true),
            view.ETag,
            CancellationToken.None
        );
        Assert.Equal(ErrorKind.Validation, put.Error!.Kind);
        Assert.Contains(
            "Entra admin center",
            put.Error.Message,
            StringComparison.Ordinal
        );

        Result<SettingView> delete = await _api.ResetAsync(
            Owner,
            key,
            view.ETag,
            confirm: true,
            CancellationToken.None
        );
        Assert.Equal(ErrorKind.Validation, delete.Error!.Kind);
        Assert.Empty(_audit.Entries);
        Assert.True(
            SettingsCatalog.TryGet(key, out SettingDefinition? definition)
        );
        Assert.True(definition.ReadOnly);
        Assert.False(definition.IsEditable);
        Assert.Equal(Role.Editor, definition.ReadRole);
    }

    [Fact]
    public async Task ASaveThenAStaleSaveGivesTheConflictErrorWithTheCurrentView()
    {
        SettingView first = (
            await _api.GetAsync(
                Owner,
                SettingKeys.PublicDelayMinutes,
                CancellationToken.None
            )
        ).Value;
        Result<SettingView> saved = await _api.SaveAsync(
            Owner,
            SettingKeys.PublicDelayMinutes,
            new SaveSettingRequest(JsonValue.Create(1800)),
            first.ETag,
            CancellationToken.None
        );
        Assert.True(saved.IsSuccess, saved.ToString());

        Result<SettingView> stale = await _api.SaveAsync(
            Owner,
            SettingKeys.PublicDelayMinutes,
            new SaveSettingRequest(JsonValue.Create(2880)),
            first.ETag,
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Conflict, stale.Error!.Kind);
        SettingView current = Assert.IsType<SettingView>(stale.Error.Details);
        Assert.Equal(1800, current.Value!.GetValue<int>());
        Assert.Equal(saved.Value.ETag, current.ETag);
        ProblemDetails problem = ApiProblems.ToProblemDetails(
            stale.Error,
            signedIn: true
        );
        Assert.Equal(412, problem.Status);
        Assert.Same(current, problem.Extensions["current"]);
    }

    [Fact]
    public async Task ASaveWithNoBodyIsRefusedAndTheChangesListShowsTheLastSave()
    {
        Assert.Equal(
            ErrorKind.Validation,
            (
                await _api.SaveAsync(
                    Owner,
                    SettingKeys.PublicDelayMinutes,
                    null,
                    SettingsCodec.DefaultETag,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );

        await _api.SaveAsync(
            Owner,
            SettingKeys.PublicDelayMinutes,
            new SaveSettingRequest(JsonValue.Create(1800)),
            SettingsCodec.DefaultETag,
            CancellationToken.None
        );
        IReadOnlyList<SettingChangeView> changes = (
            await _api.ChangesAsync(Owner, CancellationToken.None)
        )
            .Value
            .Changes;
        Assert.Equal(
            "Public delay after departure",
            Assert.Single(changes).Label
        );
    }

    [Fact]
    public void TheApiProjectNeverReferencesTheFunctionsSdk()
    {
        IEnumerable<string> references = typeof(SettingsApi)
            .Assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty);
        Assert.DoesNotContain(references, name =>
            name.StartsWith(
                "Microsoft.Azure.Functions",
                StringComparison.Ordinal
            )
        );
    }

    private sealed class FakeTiles(
        string name = SettingsCatalog.BasemapTilesChoiceSource
    ) : ISettingChoiceSource
    {
        public string Name => name;

        public Task<IReadOnlyList<string>> ListAsync(
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyList<string>>([
                "maptiles-20261209.pmtiles",
            ]);
    }

    private sealed class FakePeople : IPeopleDirectory
    {
        public Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyList<PortalPerson>>([
                new PortalPerson(
                    "p1",
                    "Test Person",
                    ["owner"],
                    "person@example.com"
                ),
                new PortalPerson(
                    "p2",
                    "Disabled Person",
                    ["crew"],
                    "disabled@example.com",
                    DisabledAt: new DateTimeOffset(
                        2026,
                        1,
                        1,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    )
                ),
            ]);
    }
}
