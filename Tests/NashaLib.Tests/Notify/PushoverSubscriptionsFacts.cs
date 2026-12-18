/*
 * Module Name
 *
 *      PushoverSubscriptionsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      Subscribing to and leaving Pushover alarms (open item 40): the address
 *      the person is sent to, and every way a return can be refused (forged,
 *      someone else's, replayed, expired, the wrong kind, a bad key, a key
 *      Pushover rejects) with no change at all.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class PushoverSubscriptionsFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly Guid _crew = LogbookApiFixture.CrewId;

    private static readonly Guid _owner = LogbookApiFixture.OwnerId;

    private static async Task<AlertFixture> SeededAsync(bool withAddress = true)
    {
        AlertFixture fixture = new();
        await fixture.SeedAsync(withAddress);
        return fixture;
    }

    private static PushoverReturn Back(
        string rand,
        string? key = AlertFixture.FakeKey,
        bool unsubscribed = false,
        bool declined = false
    ) => new(rand, key, unsubscribed, declined);

    // The person pressed the button: the answer's random value.
    private static async Task<string> StartedAsync(
        AlertFixture fixture,
        Guid person,
        PendingPushoverKind kind = PendingPushoverKind.Subscribe
    )
    {
        Result<string> answer = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(person),
            kind,
            None
        );
        Assert.True(answer.IsSuccess, answer.Error?.Message);
        return AlertFixture.RandOf(answer.Value);
    }

    private static async Task AssertNothingChangedAsync(
        AlertFixture fixture,
        Guid person,
        PersonRecord before
    )
    {
        PersonRecord after = await fixture.RecordOfAsync(person);
        Assert.Equal(before, after);
        Assert.Empty(fixture.Audit.Entries);
    }

    // ---- the address

    [Fact]
    public async Task TheAnswerIsTheSubscriptionAddressWithBothReturnLinksStartingAtTheSitesBaseAddress()
    {
        AlertFixture fixture = await SeededAsync();

        Result<string> answer = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(_crew),
            PendingPushoverKind.Subscribe,
            None
        );

        Assert.True(answer.IsSuccess);
        string rand = AlertFixture.RandOf(answer.Value);
        string back =
            "https://www.sailingnasha.com/alerts/subscribed/?rand=" + rand;
        Assert.Equal(
            AlertFixture.Address
                + "?success="
                + Uri.EscapeDataString(back)
                + "&failure="
                + Uri.EscapeDataString(back + "&declined=1"),
            answer.Value
        );
        System.Collections.Specialized.NameValueCollection query =
            System.Web.HttpUtility.ParseQueryString(
                new Uri(answer.Value).Query
            );
        Assert.StartsWith(
            "https://www.sailingnasha.com/",
            query["success"],
            StringComparison.Ordinal
        );
        Assert.StartsWith(
            "https://www.sailingnasha.com/",
            query["failure"],
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "&declined=1",
            query["failure"],
            StringComparison.Ordinal
        );
        // The ?, = and & of the return link are encoded once, so Pushover reads
        // success and failure whole.
        Assert.DoesNotContain(
            "?rand",
            answer.Value[(AlertFixture.Address.Length + 1)..],
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheReturnLinksAreBuiltFromTheConfiguredPublicAddressNotALiteral()
    {
        AlertFixture fixture = await SeededAsync();
        fixture.Site.CurrentValue.PublicUrl = new Uri(
            "https://staging.example.org/"
        );

        Result<string> answer = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(_crew),
            PendingPushoverKind.Subscribe,
            None
        );

        string success = System.Web.HttpUtility.ParseQueryString(
            new Uri(answer.Value).Query
        )["success"]!;
        Assert.StartsWith(
            "https://staging.example.org/alerts/subscribed/?rand=",
            success,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task OnlyAHashOfTheRandIsStoredWithAFifteenMinuteExpiryAndTheRandIsInNoAuditEntry()
    {
        AlertFixture fixture = await SeededAsync();

        string rand = await StartedAsync(fixture, _crew);

        PendingPushoverAttempt pending = (
            await fixture.RecordOfAsync(_crew)
        ).PendingPushover!;
        Assert.Equal(PushoverAttempts.HashOf(rand), pending.RandHash);
        Assert.Equal(
            fixture.Time.GetUtcNow().AddMinutes(15),
            pending.ExpiresAt
        );
        Assert.Equal(PendingPushoverKind.Subscribe, pending.Kind);
        Assert.DoesNotContain(
            rand,
            JsonSerializer.Serialize(await fixture.RecordOfAsync(_crew)),
            StringComparison.Ordinal
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task OnlyTheCallersOwnRecordGetsAnAttempt()
    {
        AlertFixture fixture = await SeededAsync();

        await StartedAsync(fixture, _crew);

        Assert.NotNull((await fixture.RecordOfAsync(_crew)).PendingPushover);
        Assert.Null((await fixture.RecordOfAsync(_owner)).PendingPushover);
    }

    [Fact]
    public async Task APressAfterAnotherReplacesTheFirstSoOnlyOneAttemptIsEverOpen()
    {
        AlertFixture fixture = await SeededAsync();
        string first = await StartedAsync(fixture, _crew);
        string second = await StartedAsync(fixture, _crew);

        Result<PushoverReturnOutcome> late =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(first),
                None
            );
        Result<PushoverReturnOutcome> current =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(second),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            late.Error!.Message
        );
        Assert.Equal(PushoverReturnOutcome.Subscribed, current.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://pushover.net/subscribe/SVNasha-test123")]
    [InlineData("https://pushover.net.evil.example/subscribe/SVNasha-test123")]
    [InlineData("https://pushover.net/subscribe/short")]
    [InlineData("https://pushover.net/subscribe/SVNasha-test123?x=1")]
    public async Task AnUnsetOrMalformedAddressIsRefusedWithTheOwnerMustSetItMessage(
        string address
    )
    {
        AlertFixture fixture = await SeededAsync(withAddress: false);
        await fixture.SetSettingAsync(
            SettingKeys.AlertPushoverSubscriptionUrl,
            System.Text.Json.Nodes.JsonValue.Create(address)
        );
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<string> answer = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(_crew),
            PendingPushoverKind.Subscribe,
            None
        );

        Assert.Equal(ErrorKind.Validation, answer.Error!.Kind);
        Assert.Equal(
            "The Owner must set the Pushover subscription address first.",
            answer.Error.Message
        );
        await AssertNothingChangedAsync(fixture, _crew, before);
    }

    [Theory]
    [InlineData("https://pushover.net/subscribe/SVNasha-test123\n")]
    [InlineData(" https://pushover.net/subscribe/SVNasha-test123")]
    [InlineData("https://pushover.net/subscribe/SVNasha test123")]
    public void AnAddressWithWhitespaceIsNotASubscriptionAddress(
        string address
    ) => Assert.False(PushoverSubscriptions.IsSubscriptionAddress(address));

    [Fact]
    public async Task APersonWhoCannotBeAlertedGetsNoAttempt()
    {
        AlertFixture fixture = await SeededAsync();

        Result<string> guest = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(LogbookApiFixture.NoRoleId),
            PendingPushoverKind.Subscribe,
            None
        );
        Result<string> left = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(AlertFixture.LeftId),
            PendingPushoverKind.Subscribe,
            None
        );
        Result<string> unknown = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(Guid.NewGuid()),
            PendingPushoverKind.Subscribe,
            None
        );

        Assert.Equal(ErrorKind.Forbidden, guest.Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, left.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
    }

    [Fact]
    public async Task LeavingIsOnlyOfferedToSomeoneWhoIsSubscribed()
    {
        AlertFixture fixture = await SeededAsync();

        Result<string> notSubscribed = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(_crew),
            PendingPushoverKind.Unsubscribe,
            None
        );
        await fixture.SubscribeAsync(_crew);
        Result<string> subscribed = await fixture.Subscriptions.BeginAsync(
            AlertFixture.Id(_crew),
            PendingPushoverKind.Unsubscribe,
            None
        );

        Assert.Equal(ErrorKind.Validation, notSubscribed.Error!.Kind);
        Assert.True(subscribed.IsSuccess);
        Assert.Equal(
            PendingPushoverKind.Unsubscribe,
            (await fixture.RecordOfAsync(_crew)).PendingPushover!.Kind
        );
    }

    // ---- a good return

    [Fact]
    public async Task ASubscriptionStoresTheKeyAndTheTimeClearsTheAttemptAndAuditsTheNameOnly()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        fixture.Time.Advance(TimeSpan.FromMinutes(3));

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.Equal(PushoverReturnOutcome.Subscribed, done.Value);
        PersonRecord stored = await fixture.RecordOfAsync(_crew);
        Assert.Equal(AlertFixture.FakeKey, stored.PushoverKey);
        Assert.Equal(fixture.Time.GetUtcNow(), stored.PushoverSubscribedAt);
        Assert.Null(stored.PendingPushover);
        Assert.Equal([AlertFixture.FakeKey], fixture.Pushover.Validated);
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.AlertPushoverSubscribed, entry.Action);
        Assert.Equal(AlertFixture.Id(_crew), entry.Actor);
        Assert.Equal(["name: Alex Crew"], entry.ChangedFields);
        string everything = JsonSerializer.Serialize(entry);
        Assert.DoesNotContain(
            AlertFixture.FakeKey,
            everything,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(rand, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "crew@example.com",
            everything,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AReturnAtTheLastSecondStillWorks()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        fixture.Time.Advance(
            TimeSpan.FromMinutes(14).Add(TimeSpan.FromSeconds(59))
        );

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.True(done.IsSuccess);
    }

    [Fact]
    public async Task LeavingClearsTheKeyAndTheDateAndAuditsIt()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(_crew);
        string rand = await StartedAsync(
            fixture,
            _crew,
            PendingPushoverKind.Unsubscribe
        );

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, key: string.Empty, unsubscribed: true),
                None
            );

        Assert.Equal(PushoverReturnOutcome.Unsubscribed, done.Value);
        PersonRecord stored = await fixture.RecordOfAsync(_crew);
        Assert.Null(stored.PushoverKey);
        Assert.Null(stored.PushoverSubscribedAt);
        Assert.Null(stored.PendingPushover);
        Assert.Equal(
            AuditActions.AlertPushoverUnsubscribed,
            Assert.Single(fixture.Audit.Entries).Action
        );
        Assert.Empty(fixture.Pushover.Validated);
    }

    [Fact]
    public async Task ALeavingWithoutThePushoverUnsubscribedFlagStillClearsTheKeyForAnUnsubscribeAttempt()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(_crew);
        string rand = await StartedAsync(
            fixture,
            _crew,
            PendingPushoverKind.Unsubscribe
        );

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, key: null),
                None
            );

        Assert.Equal(PushoverReturnOutcome.Unsubscribed, done.Value);
        Assert.Null((await fixture.RecordOfAsync(_crew)).PushoverKey);
    }

    [Fact]
    public async Task APersonAlreadySubscribedWhoLeavesFromTheSubscribePageIsUnsubscribedBecausePushoverSaidSo()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(_crew);
        string rand = await StartedAsync(
            fixture,
            _crew,
            PendingPushoverKind.Subscribe
        );

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, key: string.Empty, unsubscribed: true),
                None
            );

        Assert.Equal(PushoverReturnOutcome.Unsubscribed, done.Value);
        Assert.Null((await fixture.RecordOfAsync(_crew)).PushoverKey);
    }

    [Fact]
    public async Task SubscribingAgainReplacesTheOldKeyWithTheNewOne()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(_crew, AlertFixture.FakeKey);
        string rand = await StartedAsync(fixture, _crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, AlertFixture.OtherKey),
                None
            );

        Assert.True(done.IsSuccess, done.Error?.Message);
        Assert.Equal(
            AlertFixture.OtherKey,
            (await fixture.RecordOfAsync(_crew)).PushoverKey
        );
    }

    [Fact]
    public async Task DecliningChangesNothingButClearsTheAttemptAndAuditsNothing()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(_crew);
        string rand = await StartedAsync(fixture, _crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, key: string.Empty, declined: true),
                None
            );

        Assert.Equal(PushoverReturnOutcome.Declined, done.Value);
        PersonRecord stored = await fixture.RecordOfAsync(_crew);
        Assert.Equal(AlertFixture.FakeKey, stored.PushoverKey);
        Assert.Null(stored.PendingPushover);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ADeclineThatCarriesAKeyStillStoresNoKey()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);

        await fixture.Subscriptions.CompleteAsync(
            AlertFixture.Id(_crew),
            Back(rand, AlertFixture.FakeKey, declined: true),
            None
        );

        Assert.Null((await fixture.RecordOfAsync(_crew)).PushoverKey);
        Assert.Empty(fixture.Pushover.Validated);
    }

    // ---- every refusal changes nothing and says the same words

    [Fact]
    public async Task AReturnWithNoAttemptStartedIsRefused()
    {
        AlertFixture fixture = await SeededAsync();
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back("AAAAAAAAAAAAAAAAAAAAAA"),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        await AssertNothingChangedAsync(fixture, _crew, before);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("not a rand!")]
    public async Task AForgedOrMissingRandIsRefusedAndTheOpenAttemptIsKept(
        string? forged
    )
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                new PushoverReturn(forged, AlertFixture.FakeKey, false, false),
                None
            );
        Result<PushoverReturnOutcome> still =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        Assert.NotNull(before.PendingPushover);
        Assert.True(still.IsSuccess);
        Assert.DoesNotContain(fixture.Pushover.Validated, key =>
            key != AlertFixture.FakeKey
        );
    }

    [Fact]
    public async Task AnotherPersonsRandCannotBeUsedByTheSignedInPerson()
    {
        AlertFixture fixture = await SeededAsync();
        string ownersRand = await StartedAsync(fixture, _owner);
        await StartedAsync(fixture, _crew);
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(ownersRand, AlertFixture.OtherKey),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        Assert.Equal(before, await fixture.RecordOfAsync(_crew));
        Assert.Null((await fixture.RecordOfAsync(_owner)).PushoverKey);
        Assert.Empty(fixture.Pushover.Validated);
    }

    [Fact]
    public async Task ARandCanOnlyBeUsedOnceSoAReplayIsRefused()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        await fixture.Subscriptions.CompleteAsync(
            AlertFixture.Id(_crew),
            Back(rand),
            None
        );

        Result<PushoverReturnOutcome> replay =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, AlertFixture.OtherKey),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            replay.Error!.Message
        );
        Assert.Equal(
            AlertFixture.FakeKey,
            (await fixture.RecordOfAsync(_crew)).PushoverKey
        );
        Assert.Single(fixture.Audit.Entries);
    }

    [Theory]
    [InlineData(15, 0)]
    [InlineData(15, 1)]
    [InlineData(60, 0)]
    public async Task AnExpiredAttemptIsRefusedFromTheMomentItExpires(
        int minutes,
        int seconds
    )
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        fixture.Time.Advance(
            TimeSpan.FromMinutes(minutes).Add(TimeSpan.FromSeconds(seconds))
        );

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        Assert.Null((await fixture.RecordOfAsync(_crew)).PushoverKey);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AKeyReturnedForAnUnsubscribeAttemptIsRefusedAndTheStoredKeyIsKept()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(_crew);
        string rand = await StartedAsync(
            fixture,
            _crew,
            PendingPushoverKind.Unsubscribe
        );
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, AlertFixture.OtherKey),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        await AssertNothingChangedAsync(fixture, _crew, before);
        Assert.Empty(fixture.Pushover.Validated);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ABlankKeyForASubscribeAttemptIsRefused(string? blank)
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, blank),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        await AssertNothingChangedAsync(fixture, _crew, before);
    }

    [Theory]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAA-")]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAA<>")]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\nA")]
    public async Task AMalformedKeyIsRefusedBeforePushoverIsAsked(string key)
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, key),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        await AssertNothingChangedAsync(fixture, _crew, before);
        Assert.Empty(fixture.Pushover.Validated);
    }

    [Fact]
    public async Task AKeyThatAlsoSaysUnsubscribedIsRefused()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        PersonRecord before = await fixture.RecordOfAsync(_crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand, AlertFixture.FakeKey, unsubscribed: true),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        await AssertNothingChangedAsync(fixture, _crew, before);
    }

    [Fact]
    public async Task AKeyPushoverDoesNotAcceptIsRefusedLoudlyAndNeverStored()
    {
        AlertFixture fixture = await SeededAsync();
        fixture.Pushover.KeysAreValid = false;
        string rand = await StartedAsync(fixture, _crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.Equal(ErrorKind.Validation, done.Error!.Kind);
        Assert.DoesNotContain(
            AlertFixture.FakeKey,
            done.Error.Message,
            StringComparison.Ordinal
        );
        PersonRecord stored = await fixture.RecordOfAsync(_crew);
        Assert.Null(stored.PushoverKey);
        Assert.NotNull(stored.PendingPushover);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task WhenPushoverCannotBeAskedTheFailureComesBackAndNothingIsStored()
    {
        AlertFixture fixture = await SeededAsync();
        fixture.Pushover.Failure = Error.BoatOffline(
            "Pushover did not answer."
        );
        string rand = await StartedAsync(fixture, _crew);

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.Equal("Pushover did not answer.", done.Error!.Message);
        Assert.Null((await fixture.RecordOfAsync(_crew)).PushoverKey);
    }

    [Fact]
    public async Task APersonWhoLeftTheSiteAfterStartingCannotComplete()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);
        await fixture.People.UpdateAsync(
            AlertFixture.Id(_crew),
            person => person with { LeftAt = fixture.Time.GetUtcNow() },
            None
        );

        Result<PushoverReturnOutcome> done =
            await fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            done.Error!.Message
        );
        Assert.Null((await fixture.RecordOfAsync(_crew)).PushoverKey);
    }

    [Fact]
    public async Task TwoReturnsAtOnceApplyTheAttemptOnlyOnce()
    {
        AlertFixture fixture = await SeededAsync();
        string rand = await StartedAsync(fixture, _crew);

        Result<PushoverReturnOutcome>[] both = await Task.WhenAll(
            fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            ),
            fixture.Subscriptions.CompleteAsync(
                AlertFixture.Id(_crew),
                Back(rand),
                None
            )
        );

        Assert.Equal(1, both.Count(result => result.IsSuccess));
        Assert.Single(fixture.Audit.Entries);
    }

    // ---- status

    [Fact]
    public async Task TheStatusSaysWhetherAndSinceWhenAndNothingMore()
    {
        AlertFixture fixture = await SeededAsync();

        PushoverStatus before = await fixture.Subscriptions.StatusAsync(
            AlertFixture.Id(_crew),
            None
        );
        await fixture.SubscribeAsync(_crew);
        PushoverStatus after = await fixture.Subscriptions.StatusAsync(
            AlertFixture.Id(_crew),
            None
        );

        Assert.Equal(new PushoverStatus(false, null), before);
        Assert.Equal(new PushoverStatus(true, fixture.Time.GetUtcNow()), after);
        Assert.DoesNotContain(
            AlertFixture.FakeKey,
            JsonSerializer.Serialize(after),
            StringComparison.Ordinal
        );
    }
}
