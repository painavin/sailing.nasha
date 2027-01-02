/*
 * Module Name
 *
 *      AlertFixture.cs
 *
 *      Shared set-up for the alarm channel facts: the people, the settings,
 *      the clock, the audit log and a fake Pushover and secret store. Made-up
 *      people, a made-up key and a made-up token only.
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
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

internal sealed class FakePushoverClient : IPushoverClient
{
    // What ValidateAsync answers for any key; a test sets Failure to make
    // Pushover itself fail.
    public bool KeysAreValid { get; set; } = true;

    public Error? Failure { get; set; }

    public List<string> Validated { get; } = [];

    // What CheckTokenAsync answers: Pushover's limits call. Tokens it was asked
    // about are kept for the "never logged" checks.
    public Error? TokenCheckFailure { get; set; }

    public List<string> TokensChecked { get; } = [];

    public Task<Result<PushoverAppLimits>> CheckTokenAsync(
        string token,
        CancellationToken cancellationToken
    )
    {
        TokensChecked.Add(token);
        return Task.FromResult(
            TokenCheckFailure is { } failure
                ? Result.Failure<PushoverAppLimits>(failure)
                : Result.Success(new PushoverAppLimits(10000, 9990))
        );
    }

    public Task<Result<PushoverSent>> SendAsync(
        PushoverMessage message,
        CancellationToken cancellationToken
    ) =>
        throw new NotSupportedException("The alarm channel routes never send.");

    public Task<Result<PushoverReceipt>> GetReceiptAsync(
        string receipt,
        CancellationToken cancellationToken
    ) =>
        throw new NotSupportedException(
            "The alarm channel routes never read a receipt."
        );

    public Task<Result> CancelAsync(
        string receipt,
        CancellationToken cancellationToken
    ) =>
        throw new NotSupportedException(
            "The alarm channel routes never cancel."
        );

    public Task<Result> CancelByTagAsync(
        string tag,
        CancellationToken cancellationToken
    ) =>
        throw new NotSupportedException(
            "The alarm channel routes never cancel."
        );

    public Task<Result<PushoverUserCheck>> ValidateAsync(
        string userKey,
        CancellationToken cancellationToken
    )
    {
        Validated.Add(userKey);
        return Task.FromResult(
            Failure is { } failure
                ? Result.Failure<PushoverUserCheck>(failure)
                : Result.Success(new PushoverUserCheck(KeysAreValid, ["phone"]))
        );
    }
}

internal sealed class FakeSecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(
        StringComparer.Ordinal
    );

    public Error? SetFailure { get; set; }

    public IReadOnlyDictionary<string, string> Values => _values;

    public Task<Result<string?>> GetAsync(
        string name,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            Result.Success<string?>(_values.GetValueOrDefault(name))
        );

    public Task<Result> SetAsync(
        string name,
        string value,
        CancellationToken cancellationToken
    )
    {
        if (SetFailure is { } failure)
        {
            return Task.FromResult<Result>(failure);
        }

        _values[name] = value;
        return Task.FromResult(Result.Success());
    }
}

internal sealed class AlertFixture
{
    public const string Address =
        "https://pushover.net/subscribe/SVNasha-test123";

    public const string FakeKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    public const string OtherKey = "uBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

    public const string FakeToken = "aTTTTTTTTTTTTTTTTTTTTTTTTTTTTT";

    public static readonly Guid LeftId = new(
        "bbbbbbbb-0000-4000-8000-000000000007"
    );

    public static readonly Guid SilentId = new(
        "bbbbbbbb-0000-4000-8000-000000000008"
    );

    public AlertFixture()
    {
        Time = new FakeTimeProvider(
            new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero)
        );
        People = new InMemoryPeopleStore(Time);
        SettingsStore = new InMemorySettingsStore();
        Reader = new SettingsReader(SettingsStore, Time);
        Site = new TestOptionsMonitor<SiteOptions>(new SiteOptions());
        Subscriptions = new PushoverSubscriptions(
            People,
            Reader,
            Site,
            Pushover,
            Audit,
            Time
        );
        Recipients = new AlertRecipients(People, Reader, Audit, Time);
        Admin = new AlertPeopleAdmin(
            People,
            Reader,
            SettingsStore,
            Secrets,
            Pushover,
            Recipients,
            Audit,
            Time
        );
        Check = new AlertRecipientsCheck(People, Reader);
        Api = new AlertsApi(Subscriptions, Admin, new RoleGuard());
    }

    public FakeTimeProvider Time { get; }

    public InMemoryPeopleStore People { get; }

    public InMemorySettingsStore SettingsStore { get; }

    public SettingsReader Reader { get; }

    public TestOptionsMonitor<SiteOptions> Site { get; }

    public InMemoryAuditLog Audit { get; } = new();

    public FakePushoverClient Pushover { get; } = new();

    public FakeSecretStore Secrets { get; } = new();

    public PushoverSubscriptions Subscriptions { get; }

    public AlertRecipients Recipients { get; }

    public AlertPeopleAdmin Admin { get; }

    public AlertRecipientsCheck Check { get; }

    public AlertsApi Api { get; }

    public static string Id(Guid objectId) => objectId.ToString("D");

    // The owner, an editor, a crew member, a lookout and a guest (no app role),
    // as the logbook fixtures name them.
    public async Task SeedAsync(bool withAddress = true)
    {
        DateTimeOffset seen = Time.GetUtcNow();
        People.Put(
            new PersonRecord(
                Id(LogbookApiFixture.OwnerId),
                "Navin Owner",
                "owner@example.com",
                ["owner"],
                seen
            )
        );
        People.Put(
            new PersonRecord(
                Id(LogbookApiFixture.EditorId),
                "Shannon Editor",
                "editor@example.com",
                ["editor"],
                seen
            )
        );
        People.Put(
            new PersonRecord(
                Id(LogbookApiFixture.CrewId),
                "Alex Crew",
                "crew@example.com",
                ["crew"],
                seen
            )
        );
        People.Put(
            new PersonRecord(
                Id(LogbookApiFixture.ShoreId),
                "Sam Lookout",
                "lookout@example.com",
                ["lookout"],
                seen
            )
        );
        People.Put(
            new PersonRecord(
                Id(LogbookApiFixture.NoRoleId),
                "Guest Visitor",
                "guest@example.com",
                [],
                seen
            )
        );
        People.Put(
            new PersonRecord(
                Id(LeftId),
                "Disabled Crew",
                "disabled@example.com",
                ["crew"],
                seen,
                DisabledAt: seen.AddDays(-30)
            )
        );
        if (withAddress)
        {
            await SetSettingAsync(
                SettingKeys.AlertPushoverSubscriptionUrl,
                JsonValue.Create(Address)
            );
        }
    }

    public Task SubscribeAsync(Guid objectId, string key = FakeKey) =>
        People.UpdateAsync(
            Id(objectId),
            person =>
                person with
                {
                    PushoverKey = key,
                    PushoverSubscribedAt = Time.GetUtcNow(),
                },
            CancellationToken.None
        );

    public async Task SetSettingAsync(string key, JsonNode? value)
    {
        string area = SettingDocuments.IdOf(
            SettingsCatalog.All.Single(setting => setting.Key == key).Area
        );
        Result written = await SettingsStore.UpdateAsync(
            Vessels.Nasha,
            area,
            body =>
            {
                JsonObject values =
                    body["values"] as JsonObject ?? new JsonObject();
                values[key] = value;
                body["values"] = values;
                return Result.Success();
            },
            CancellationToken.None
        );
        Assert.True(written.IsSuccess);
        await Reader.RefreshAsync(CancellationToken.None);
    }

    public Task SetRecipientsAsync(params Guid[] objectIds) =>
        SetSettingAsync(
            SettingKeys.AlertRecipients,
            new JsonArray([
                .. objectIds.Select(id => (JsonNode?)JsonValue.Create(Id(id))),
            ])
        );

    public async Task<PersonRecord> RecordOfAsync(Guid objectId) =>
        (await People.GetAsync(Id(objectId), CancellationToken.None))!;

    public static NashaPrincipal Principal(LogbookCaller caller) =>
        LogbookApiFixture.As(caller);

    // The random value out of an answer: it sits in the success link,
    // URL-encoded once.
    public static string RandOf(string answer)
    {
        Uri uri = new(answer);
        string success = System.Web.HttpUtility.ParseQueryString(uri.Query)[
            "success"
        ]!;
        return System.Web.HttpUtility.ParseQueryString(new Uri(success).Query)[
            "rand"
        ]!;
    }
}
