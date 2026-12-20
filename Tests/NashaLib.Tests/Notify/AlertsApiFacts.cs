/*
 * Module Name
 *
 *      AlertsApiFacts.cs
 *
 *      Who may call each alarm channel route: the four working roles for their
 *      own subscription, the Owner alone for everything else, the role checked
 *      before anything is read, and the person being the signed-in one, never
 *      one named in the request.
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
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class AlertsApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly string _other = AlertFixture.Id(
        LogbookApiFixture.ShoreId
    );

    public static TheoryData<LogbookCaller, bool> SelfCallers() =>
        new()
        {
            { LogbookCaller.Anonymous, false },
            { LogbookCaller.Guest, false },
            { LogbookCaller.Lookout, true },
            { LogbookCaller.Crew, true },
            { LogbookCaller.Editor, true },
            { LogbookCaller.Owner, true },
        };

    public static TheoryData<LogbookCaller> NotTheOwner() =>
        [
            LogbookCaller.Anonymous,
            LogbookCaller.Guest,
            LogbookCaller.Lookout,
            LogbookCaller.Crew,
            LogbookCaller.Editor,
        ];

    private static async Task<AlertFixture> SeededAsync()
    {
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        return fixture;
    }

    [Theory]
    [MemberData(nameof(SelfCallers))]
    public async Task OnlyTheFourWorkingRolesCanStartFinishOrReadTheirOwnSubscription(
        LogbookCaller caller,
        bool allowed
    )
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal principal = AlertFixture.Principal(caller);

        Result<PushoverStatus> status = await fixture.Api.GetStatusAsync(
            principal,
            None
        );
        Result<PushoverRedirectResponse> subscribe =
            await fixture.Api.SubscribeAsync(principal, None);
        Result<PushoverRedirectResponse> unsubscribe =
            await fixture.Api.UnsubscribeAsync(principal, None);
        Result<PushoverReturnResponse> returned = await fixture.Api.ReturnAsync(
            principal,
            new PushoverReturnRequest(
                "AAAAAAAAAAAAAAAAAAAAAA",
                AlertFixture.FakeKey,
                false,
                false
            ),
            None
        );

        Assert.Equal(allowed, status.IsSuccess);
        if (allowed)
        {
            Assert.True(subscribe.IsSuccess, subscribe.Error?.Message);
            // Not subscribed, so leaving is refused as a plain validation
            // message, never as a role problem.
            Assert.Equal(ErrorKind.Validation, unsubscribe.Error!.Kind);
            Assert.Equal(ErrorKind.Validation, returned.Error!.Kind);
        }
        else
        {
            foreach (
                Error error in new[]
                {
                    status.Error!,
                    subscribe.Error!,
                    unsubscribe.Error!,
                    returned.Error!,
                }
            )
            {
                Assert.Equal(ErrorKind.Forbidden, error.Kind);
            }
        }
    }

    [Theory]
    [MemberData(nameof(NotTheOwner))]
    public async Task EveryOwnerRouteRefusesEveryoneElseBeforeReadingAnything(
        LogbookCaller caller
    )
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal principal = AlertFixture.Principal(caller);

        List<Error?> errors =
        [
            (await fixture.Api.ListPeopleAsync(principal, None)).Error,
            (
                await fixture.Api.SetEmailAsync(
                    principal,
                    _other,
                    new AlertEmailRequest("a@example.com"),
                    None
                )
            ).Error,
            (await fixture.Api.ClearEmailAsync(principal, _other, None)).Error,
            (
                await fixture.Api.RemoveSubscriberAsync(principal, _other, None)
            ).Error,
            (await fixture.Api.CheckSubscribersAsync(principal, None)).Error,
            (await fixture.Api.GetTokenAsync(principal, None)).Error,
            (
                await fixture.Api.SetTokenAsync(
                    principal,
                    new PushoverTokenRequest(AlertFixture.FakeToken),
                    None
                )
            ).Error,
        ];

        Assert.All(errors, error =>
            Assert.Equal(ErrorKind.Forbidden, error!.Kind)
        );
        Assert.Empty(fixture.Audit.Entries);
        Assert.Empty(fixture.Secrets.Values);
        Assert.Empty(fixture.Pushover.Validated);
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.ShoreId)).AlertEmail
        );
    }

    [Fact]
    public async Task TheOwnerReachesEveryOwnerRoute()
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal owner = AlertFixture.Principal(LogbookCaller.Owner);

        Assert.True((await fixture.Api.ListPeopleAsync(owner, None)).IsSuccess);
        Assert.True(
            (
                await fixture.Api.SetEmailAsync(
                    owner,
                    _other,
                    new AlertEmailRequest("a@example.com"),
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (await fixture.Api.ClearEmailAsync(owner, _other, None)).IsSuccess
        );
        Assert.True(
            (
                await fixture.Api.RemoveSubscriberAsync(owner, _other, None)
            ).IsSuccess
        );
        Assert.True(
            (await fixture.Api.CheckSubscribersAsync(owner, None)).IsSuccess
        );
        Assert.True((await fixture.Api.GetTokenAsync(owner, None)).IsSuccess);
        Assert.True(
            (
                await fixture.Api.SetTokenAsync(
                    owner,
                    new PushoverTokenRequest(AlertFixture.FakeToken),
                    None
                )
            ).IsSuccess
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("alex@example.com")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task APersonThatIsNotAnObjectIdIsNotFound(string? personId)
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal owner = AlertFixture.Principal(LogbookCaller.Owner);

        Assert.Equal(
            ErrorKind.NotFound,
            (
                await fixture.Api.SetEmailAsync(
                    owner,
                    personId,
                    new AlertEmailRequest("a@example.com"),
                    None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await fixture.Api.ClearEmailAsync(owner, personId, None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await fixture.Api.RemoveSubscriberAsync(owner, personId, None))
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task ARequestWithNoBodyIsAValidationErrorAndChangesNothing()
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal owner = AlertFixture.Principal(LogbookCaller.Owner);

        Assert.Equal(
            ErrorKind.Validation,
            (await fixture.Api.SetEmailAsync(owner, _other, null, None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await fixture.Api.SetTokenAsync(owner, null, None)).Error!.Kind
        );
        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            (
                await fixture.Api.ReturnAsync(
                    AlertFixture.Principal(LogbookCaller.Crew),
                    null,
                    None
                )
            )
                .Error!
                .Message
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task TheSubscriptionIsAlwaysTheSignedInPersonsOwn()
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal crew = AlertFixture.Principal(LogbookCaller.Crew);
        string address = (await fixture.Api.SubscribeAsync(crew, None))
            .Value
            .Url;
        string rand = AlertFixture.RandOf(address);

        // The owner finishing it gets nowhere: their own record holds no
        // attempt.
        Result<PushoverReturnResponse> byOwner = await fixture.Api.ReturnAsync(
            AlertFixture.Principal(LogbookCaller.Owner),
            new PushoverReturnRequest(rand, AlertFixture.FakeKey, false, false),
            None
        );
        Result<PushoverReturnResponse> byCrew = await fixture.Api.ReturnAsync(
            crew,
            new PushoverReturnRequest(rand, AlertFixture.FakeKey, false, false),
            None
        );

        Assert.Equal(
            PushoverSubscriptions.InvalidLinkMessage,
            byOwner.Error!.Message
        );
        Assert.Equal("subscribed", byCrew.Value.Outcome);
        Assert.Equal(
            AlertFixture.FakeKey,
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).PushoverKey
        );
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.OwnerId)).PushoverKey
        );
        Assert.True(
            (await fixture.Api.GetStatusAsync(crew, None)).Value.Subscribed
        );
        Assert.False(
            (
                await fixture.Api.GetStatusAsync(
                    AlertFixture.Principal(LogbookCaller.Owner),
                    None
                )
            )
                .Value
                .Subscribed
        );
    }

    [Fact]
    public async Task TheOutcomeWordsAreSubscribedUnsubscribedAndDeclined()
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal crew = AlertFixture.Principal(LogbookCaller.Crew);

        string first = AlertFixture.RandOf(
            (await fixture.Api.SubscribeAsync(crew, None)).Value.Url
        );
        Result<PushoverReturnResponse> subscribed =
            await fixture.Api.ReturnAsync(
                crew,
                new PushoverReturnRequest(
                    first,
                    AlertFixture.FakeKey,
                    null,
                    null
                ),
                None
            );
        string second = AlertFixture.RandOf(
            (await fixture.Api.UnsubscribeAsync(crew, None)).Value.Url
        );
        Result<PushoverReturnResponse> unsubscribed =
            await fixture.Api.ReturnAsync(
                crew,
                new PushoverReturnRequest(second, string.Empty, true, null),
                None
            );
        string third = AlertFixture.RandOf(
            (await fixture.Api.SubscribeAsync(crew, None)).Value.Url
        );
        Result<PushoverReturnResponse> declined = await fixture.Api.ReturnAsync(
            crew,
            new PushoverReturnRequest(third, null, null, true),
            None
        );

        Assert.Equal("subscribed", subscribed.Value.Outcome);
        Assert.Equal("unsubscribed", unsubscribed.Value.Outcome);
        Assert.Equal("declined", declined.Value.Outcome);
    }

    [Fact]
    public async Task NoAnswerOfTheSelfRoutesHoldsTheKeyTheRandsHashOrTheAddress()
    {
        AlertFixture fixture = await SeededAsync();
        NashaPrincipal crew = AlertFixture.Principal(LogbookCaller.Crew);
        string rand = AlertFixture.RandOf(
            (await fixture.Api.SubscribeAsync(crew, None)).Value.Url
        );
        string hash = PushoverAttempts.HashOf(rand);
        Result<PushoverReturnResponse> returned = await fixture.Api.ReturnAsync(
            crew,
            new PushoverReturnRequest(rand, AlertFixture.FakeKey, false, false),
            None
        );
        Result<PushoverStatus> status = await fixture.Api.GetStatusAsync(
            crew,
            None
        );

        string answers =
            System.Text.Json.JsonSerializer.Serialize(returned)
            + System.Text.Json.JsonSerializer.Serialize(status);

        Assert.DoesNotContain(
            AlertFixture.FakeKey,
            answers,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(hash, answers, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "pushover.net",
            answers,
            StringComparison.Ordinal
        );
    }

    // ---- saving the list in the settings API

    [Fact]
    public void TheRecipientsRuleLivesInTheSettingsServiceNotTheApi()
    {
        System.Reflection.ConstructorInfo service =
            typeof(Settings.SettingsService).GetConstructors()[0];
        System.Reflection.ConstructorInfo api =
            typeof(SettingsApi).GetConstructors()[0];

        Assert.Contains(service.GetParameters(), parameter =>
            parameter.ParameterType == typeof(AlertRecipientsCheck)
            && parameter.HasDefaultValue
        );
        Assert.DoesNotContain(api.GetParameters(), parameter =>
            parameter.ParameterType == typeof(AlertRecipientsCheck)
        );
    }
}
