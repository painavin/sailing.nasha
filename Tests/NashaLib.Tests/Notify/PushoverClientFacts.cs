/*
 * Module Name
 *
 *      PushoverClientFacts.cs
 *
 * Abstract
 *
 *      The Pushover client against a fake HttpMessageHandler, with answers
 *      shaped like the ones measured on Navin's application (2026-12-11):
 *      success, status 0 with errors, 429, 5xx, a dead user key, a bad token, a
 *      timeout, an over-long message, an emergency without retry or expire, and
 *      the token and key never appearing in any error or log line.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaLib.Common;
using NashaLib.Notify;
using Xunit;

namespace NashaLib.Tests;

internal sealed class StubHandler(
    Func<
        HttpRequestMessage,
        string,
        (HttpStatusCode Status, string Body)
    > respond
) : HttpMessageHandler
{
    public List<(
        HttpMethod Method,
        string Url,
        string Body
    )> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        string body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.ToString(), body));
        (HttpStatusCode status, string answer) = respond(request, body);
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(answer),
        };
    }
}

public sealed class PushoverClientFacts
{
    private const string Good = "{\"status\":1,\"request\":\"req-1\"}";

    private static (
        PushoverClient Client,
        StubHandler Handler,
        InMemorySecretStore Secrets,
        FakeLogger<PushoverClient> Log
    ) Make(
        Func<HttpRequestMessage, string, (HttpStatusCode, string)> respond,
        bool withToken = true
    )
    {
        StubHandler handler = new(respond);
        InMemorySecretStore secrets = new();
        if (withToken)
        {
            secrets
                .SetAsync(
                    SecretNames.PushoverToken,
                    FakeKeys.Token,
                    CancellationToken.None
                )
                .GetAwaiter()
                .GetResult();
        }

        FakeLogger<PushoverClient> log = new();
        PushoverClient client = new(
            new HttpClient(handler)
            {
                BaseAddress = new Uri(PushoverOptions.DefaultBaseAddress),
            },
            secrets,
            log
        );
        return (client, handler, secrets, log);
    }

    private static PushoverMessage Emergency(string body = "Test alarm") =>
        new(FakeKeys.Navin, body)
        {
            Title = "SV Nasha test alarm",
            Priority = PushoverPriority.Emergency,
            Retry = TimeSpan.FromSeconds(60),
            Expire = TimeSpan.FromMinutes(10),
            Tag = "test-1",
        };

    [Fact]
    public async Task AnEmergencySendPostsTheFormAndReturnsTheRequestIdAndTheReceipt()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.OK,
                    "{\"status\":1,\"request\":\"req-1\",\"receipt\":\"rAAAAreceipt\"}"
                )
        );

        Result<PushoverSent> sent = await client.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.True(sent.IsSuccess, sent.Error?.Message);
        Assert.Equal(
            ("req-1", "rAAAAreceipt"),
            (sent.Value.RequestId, sent.Value.Receipt)
        );
        (HttpMethod method, string url, string body) = Assert.Single(
            handler.Requests
        );
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("https://api.pushover.net/1/messages.json", url);
        Assert.Contains("priority=2", body, StringComparison.Ordinal);
        Assert.Contains("retry=60", body, StringComparison.Ordinal);
        Assert.Contains("expire=600", body, StringComparison.Ordinal);
        Assert.Contains("tags=test-1", body, StringComparison.Ordinal);
        Assert.Contains(
            "token=" + FakeKeys.Token,
            body,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task CheckingATokenAsksTheLimitsCallWithoutAUserKeyAndSendsNothing()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.OK,
                    "{\"limit\":10000,\"remaining\":9990,\"reset\":1700000000,\"status\":1,\"request\":\"r\"}"
                ),
            withToken: false
        );

        Result<PushoverAppLimits> limits = await client.CheckTokenAsync(
            FakeKeys.Token,
            CancellationToken.None
        );

        Assert.True(limits.IsSuccess, limits.Error?.Message);
        Assert.Equal(new PushoverAppLimits(10000, 9990), limits.Value);
        (HttpMethod method, string url, string body) = Assert.Single(
            handler.Requests
        );
        Assert.Equal(HttpMethod.Get, method);
        Assert.Equal(
            "https://api.pushover.net/1/apps/limits.json?token="
                + FakeKeys.Token,
            url
        );
        Assert.Equal(string.Empty, body);
    }

    [Fact]
    public async Task AnInvalidTokenOnTheLimitsCallIsInvalidTokenAndNeverEchoesTheToken()
    {
        (PushoverClient client, _, _, FakeLogger<PushoverClient> log) = Make(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"token\":\"invalid\",\"errors\":[\"application token is invalid, see https://pushover.net/api\"],\"status\":0}"
                ),
            withToken: false
        );

        Result<PushoverAppLimits> limits = await client.CheckTokenAsync(
            FakeKeys.Token,
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidToken,
            PushoverErrors.KindOf(limits.Error)
        );
        Assert.DoesNotContain(
            FakeKeys.Token,
            limits.Error!.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(log.Collector.GetSnapshot(), record =>
            record.Message.Contains(FakeKeys.Token, StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task AnOutageOnTheLimitsCallIsUnavailableNotAValidToken()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) => (HttpStatusCode.ServiceUnavailable, "down"),
            withToken: false
        );

        Result<PushoverAppLimits> limits = await client.CheckTokenAsync(
            FakeKeys.Token,
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(limits.Error)
        );
        Assert.DoesNotContain(
            FakeKeys.Token,
            limits.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ANormalSendNeedsNoReceiptAndSendsNoRetryOrExpire()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );

        Result<PushoverSent> sent = await client.SendAsync(
            new PushoverMessage(FakeKeys.Navin, "Hello"),
            CancellationToken.None
        );

        Assert.True(sent.IsSuccess);
        Assert.Null(sent.Value.Receipt);
        Assert.DoesNotContain(
            "retry=",
            handler.Requests.Single().Body,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnEmergencyAnswerWithNoReceiptIsAFailureNotASilentSend()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );

        Result<PushoverSent> sent = await client.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.True(sent.IsFailure);
        Assert.Equal(
            PushoverFailureKind.Rejected,
            PushoverErrors.KindOf(sent.Error)
        );
    }

    [Fact]
    public async Task Status0WithErrorsIsAFailureCarryingPushoversOwnText()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"errors\":[\"message cannot be blank\"],\"status\":0}"
                )
        );

        Result<PushoverSent> sent = await client.SendAsync(
            new PushoverMessage(FakeKeys.Navin, "x"),
            CancellationToken.None
        );

        Assert.True(sent.IsFailure);
        Assert.Equal(
            PushoverFailureKind.Rejected,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Contains(
            "message cannot be blank",
            sent.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ADeadUserKeyIsAnInvalidUserKeyFailureNamingNeitherTheKeyNorTheToken()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"user\":\"invalid\",\"errors\":[\"user key is invalid\"],\"status\":0}"
                )
        );

        Result<PushoverSent> sent = await client.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidUserKey,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Equal(ErrorKind.Validation, sent.Error!.Kind);
        Assert.Contains(
            "user key is invalid",
            sent.Error!.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            FakeKeys.Navin,
            sent.Error!.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            FakeKeys.Token,
            sent.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ABadApplicationTokenIsAnInvalidTokenFailureDistinctFromAnInvalidKey()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"token\":\"invalid\",\"errors\":[\"application token is invalid\"],\"status\":0}"
                )
        );

        Result<PushoverSent> sent = await client.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidToken,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Contains(
            "application token is invalid",
            sent.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task A429IsALimitReachedFailure()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.TooManyRequests,
                    "{\"errors\":[\"monthly limit reached\"],\"status\":0}"
                )
        );

        Result<PushoverSent> sent = await client.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.LimitReached,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Equal(ErrorKind.RateLimited, sent.Error!.Kind);
        Assert.Contains("429", sent.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A5xxAndAnUnreadableAnswerAreUnavailableFailures()
    {
        (PushoverClient down, _, _, _) = Make(
            (_, _) => (HttpStatusCode.ServiceUnavailable, "<html>oops</html>")
        );
        (PushoverClient odd, _, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, "not json")
        );

        Result<PushoverSent> first = await down.SendAsync(
            Emergency(),
            CancellationToken.None
        );
        Result<PushoverSent> second = await odd.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(first.Error)
        );
        Assert.Contains("503", first.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(second.Error)
        );
    }

    [Fact]
    public async Task ATimeoutAndANetworkFailureAreUnavailableFailuresAndACallerCancelStaysACancel()
    {
        (PushoverClient timeout, _, _, _) = Make(
            (_, _) => throw new TaskCanceledException("timed out")
        );
        (PushoverClient network, _, _, _) = Make(
            (_, _) => throw new HttpRequestException("name not resolved")
        );
        (PushoverClient caller, _, _, _) = Make(
            (_, _) => throw new TaskCanceledException("caller")
        );
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        Result<PushoverSent> first = await timeout.SendAsync(
            Emergency(),
            CancellationToken.None
        );
        Result<PushoverSent> second = await network.SendAsync(
            Emergency(),
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(first.Error)
        );
        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(second.Error)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            caller.SendAsync(Emergency(), cancelled.Token)
        );
    }

    [Fact]
    public async Task AnOverLongMessageOrTitleIsRefusedBeforeAnythingIsSent()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );

        Result<PushoverSent> body = await client.SendAsync(
            new PushoverMessage(
                FakeKeys.Navin,
                new string('x', PushoverLimits.MaxBodyLength + 1)
            ),
            CancellationToken.None
        );
        Result<PushoverSent> title = await client.SendAsync(
            new PushoverMessage(FakeKeys.Navin, "x")
            {
                Title = new string('t', PushoverLimits.MaxTitleLength + 1),
            },
            CancellationToken.None
        );
        Result<PushoverSent> atLimit = await client.SendAsync(
            new PushoverMessage(
                FakeKeys.Navin,
                new string('x', PushoverLimits.MaxBodyLength)
            ),
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidMessage,
            PushoverErrors.KindOf(body.Error)
        );
        Assert.Equal(
            PushoverFailureKind.InvalidMessage,
            PushoverErrors.KindOf(title.Error)
        );
        Assert.True(atLimit.IsSuccess);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(null, 600)]
    [InlineData(60, null)]
    [InlineData(29, 600)]
    [InlineData(60, 10_801)]
    [InlineData(30, 3000)]
    public async Task AnEmergencyWithoutAValidRetryAndExpireIsRefusedBeforeAnythingIsSent(
        int? retrySeconds,
        int? expireSeconds
    )
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );
        PushoverMessage message = new(FakeKeys.Navin, "x")
        {
            Priority = PushoverPriority.Emergency,
            Retry = retrySeconds is { } retry
                ? TimeSpan.FromSeconds(retry)
                : null,
            Expire = expireSeconds is { } expire
                ? TimeSpan.FromSeconds(expire)
                : null,
        };

        Result<PushoverSent> sent = await client.SendAsync(
            message,
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidMessage,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task AnEmergencyExactlyOnTheLimitsIsAccepted()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.OK,
                    "{\"status\":1,\"request\":\"r\",\"receipt\":\"rAAAAx\"}"
                )
        );
        PushoverMessage message = new(FakeKeys.Navin, "x")
        {
            Priority = PushoverPriority.Emergency,
            Retry = TimeSpan.FromSeconds(30),
            Expire = TimeSpan.FromSeconds(1500),
        };

        Result<PushoverSent> sent = await client.SendAsync(
            message,
            CancellationToken.None
        );

        Assert.True(sent.IsSuccess, sent.Error?.Message);
    }

    [Fact]
    public async Task AMissingOrUnreadableTokenIsALoudFailureAndNothingIsSent()
    {
        (PushoverClient missing, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good),
            withToken: false
        );
        StubHandler other = new((_, _) => (HttpStatusCode.OK, Good));
        PushoverClient broken = new(
            new HttpClient(other)
            {
                BaseAddress = new Uri(PushoverOptions.DefaultBaseAddress),
            },
            new BrokenSecrets(),
            new FakeLogger<PushoverClient>()
        );

        Result<PushoverSent> first = await missing.SendAsync(
            Emergency(),
            CancellationToken.None
        );
        Result<PushoverSent> second = await broken.SendAsync(
            Emergency(),
            CancellationToken.None
        );
        Result<PushoverUserCheck> third = await missing.ValidateAsync(
            FakeKeys.Navin,
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.TokenMissing,
            PushoverErrors.KindOf(first.Error)
        );
        Assert.Equal(
            PushoverFailureKind.TokenMissing,
            PushoverErrors.KindOf(second.Error)
        );
        Assert.Equal(
            PushoverFailureKind.TokenMissing,
            PushoverErrors.KindOf(third.Error)
        );
        Assert.Empty(handler.Requests);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public async Task TheTokenIsReadOnEveryCallSoANewTokenIsUsedAtOnce()
    {
        (
            PushoverClient client,
            StubHandler handler,
            InMemorySecretStore secrets,
            _
        ) = Make((_, _) => (HttpStatusCode.OK, Good));
        await client.SendAsync(
            new PushoverMessage(FakeKeys.Navin, "one"),
            CancellationToken.None
        );
        await secrets.SetAsync(
            SecretNames.PushoverToken,
            "aNEWTOKENNEWTOKENNEWTOKENNEWTOKEN",
            CancellationToken.None
        );

        await client.SendAsync(
            new PushoverMessage(FakeKeys.Navin, "two"),
            CancellationToken.None
        );

        Assert.Contains(
            "token=" + FakeKeys.Token,
            handler.Requests[0].Body,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "token=aNEWTOKEN",
            handler.Requests[1].Body,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task NeitherTheTokenNorTheKeyAppearsInAnyErrorOrLogLineEvenWhenPushoverEchoesThem()
    {
        (PushoverClient echo, _, _, FakeLogger<PushoverClient> echoLog) = Make(
            (_, body) =>
                (
                    HttpStatusCode.BadRequest,
                    $"{{\"errors\":[\"bad {FakeKeys.Token} for {FakeKeys.Navin}\"],\"status\":0}}"
                )
        );
        (PushoverClient timeout, _, _, FakeLogger<PushoverClient> timeoutLog) =
            Make(
                (_, _) =>
                    throw new HttpRequestException(
                        $"failed for {FakeKeys.Token} {FakeKeys.Navin}"
                    )
            );

        Result<PushoverSent> first = await echo.SendAsync(
            Emergency(),
            CancellationToken.None
        );
        Result<PushoverSent> second = await timeout.SendAsync(
            Emergency(),
            CancellationToken.None
        );
        Result<PushoverReceipt> third = await timeout.GetReceiptAsync(
            "rAAAAreceipt",
            CancellationToken.None
        );

        string everything = string.Join(
            '\n',
            new[]
            {
                first.Error!.Message,
                second.Error!.Message,
                third.Error!.Message,
            }
                .Concat(
                    echoLog
                        .Collector.GetSnapshot()
                        .Select(record => record.Message)
                )
                .Concat(
                    timeoutLog
                        .Collector.GetSnapshot()
                        .Select(record => record.Message)
                )
        );
        Assert.DoesNotContain(
            FakeKeys.Token,
            everything,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            FakeKeys.Navin,
            everything,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "[removed]",
            first.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AReceiptReadsTheAcknowledgementAndNeverCarriesAcknowledgedBy()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.OK,
                    "{\"status\":1,\"acknowledged\":1,\"acknowledged_at\":1796990400,\"acknowledged_by\":\"uACCOUNTKEYACCOUNTKEYACCOUNTKEY\",\"acknowledged_by_device\":\"phone\",\"last_delivered_at\":1796990390,\"expired\":0,\"expires_at\":1796991000,\"called_back\":0,\"request\":\"r\"}"
                )
        );

        Result<PushoverReceipt> receipt = await client.GetReceiptAsync(
            "rAAAAreceipt",
            CancellationToken.None
        );

        Assert.True(receipt.IsSuccess, receipt.Error?.Message);
        Assert.True(receipt.Value.Acknowledged);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1796990400),
            receipt.Value.AcknowledgedAt
        );
        Assert.False(receipt.Value.Expired);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1796991000),
            receipt.Value.ExpiresAt
        );
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1796990390),
            receipt.Value.LastDeliveredAt
        );
        Assert.StartsWith(
            "https://api.pushover.net/1/receipts/rAAAAreceipt.json?token=",
            handler.Requests.Single().Url,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            typeof(PushoverReceipt).GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            ),
            property => property.Name.Contains("By", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            "uACCOUNTKEY",
            receipt.Value.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnacknowledgedReceiptHasNoAcknowledgementTimeAndAnExpiredOneSaysSo()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.OK,
                    "{\"status\":1,\"acknowledged\":0,\"acknowledged_at\":0,\"expired\":1,\"expires_at\":1796991000,\"called_back\":0}"
                )
        );

        Result<PushoverReceipt> receipt = await client.GetReceiptAsync(
            "rAAAAreceipt",
            CancellationToken.None
        );

        Assert.False(receipt.Value.Acknowledged);
        Assert.Null(receipt.Value.AcknowledgedAt);
        Assert.True(receipt.Value.Expired);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/../b")]
    [InlineData("r AAAA")]
    public async Task ABadReceiptIdIsRefusedBeforeAnythingIsSent(string receipt)
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );

        Result<PushoverReceipt> read = await client.GetReceiptAsync(
            receipt,
            CancellationToken.None
        );
        Result cancelled = await client.CancelAsync(
            receipt,
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidMessage,
            PushoverErrors.KindOf(read.Error)
        );
        Assert.Equal(
            PushoverFailureKind.InvalidMessage,
            PushoverErrors.KindOf(cancelled.Error)
        );
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task CancelPostsTheTokenToTheReceiptsCancelAddress()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );

        Result cancelled = await client.CancelAsync(
            "rAAAAreceipt",
            CancellationToken.None
        );

        Assert.True(cancelled.IsSuccess);
        (HttpMethod method, string url, string body) = Assert.Single(
            handler.Requests
        );
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal(
            "https://api.pushover.net/1/receipts/rAAAAreceipt/cancel.json",
            url
        );
        Assert.Equal("token=" + FakeKeys.Token, body);
    }

    [Fact]
    public async Task ValidatingAGoodKeyListsItsDevicesAndADeadKeyIsAnAnswerNotAFailure()
    {
        (PushoverClient good, StubHandler goodHandler, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.OK,
                    "{\"status\":1,\"group\":0,\"devices\":[\"Dont\",\"Navin\"],\"licenses\":[],\"request\":\"r\"}"
                )
        );
        (PushoverClient dead, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"user\":\"invalid\",\"errors\":[\"user key is invalid\"],\"status\":0}"
                )
        );

        Result<PushoverUserCheck> first = await good.ValidateAsync(
            FakeKeys.Navin,
            CancellationToken.None
        );
        Result<PushoverUserCheck> second = await dead.ValidateAsync(
            FakeKeys.Navin,
            CancellationToken.None
        );

        Assert.True(first.Value.Valid);
        Assert.Equal(["Dont", "Navin"], first.Value.Devices);
        Assert.Equal(
            "https://api.pushover.net/1/users/validate.json",
            goodHandler.Requests.Single().Url
        );
        Assert.True(second.IsSuccess);
        Assert.False(second.Value.Valid);
    }

    [Fact]
    public async Task ValidatingWithABadTokenOrDuringAnOutageIsAFailureNotADeadKey()
    {
        (PushoverClient badToken, _, _, _) = Make(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"token\":\"invalid\",\"errors\":[\"application token is invalid\"],\"status\":0}"
                )
        );
        (PushoverClient down, _, _, _) = Make(
            (_, _) => (HttpStatusCode.BadGateway, string.Empty)
        );

        Result<PushoverUserCheck> first = await badToken.ValidateAsync(
            FakeKeys.Navin,
            CancellationToken.None
        );
        Result<PushoverUserCheck> second = await down.ValidateAsync(
            FakeKeys.Navin,
            CancellationToken.None
        );

        Assert.Equal(
            PushoverFailureKind.InvalidToken,
            PushoverErrors.KindOf(first.Error)
        );
        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(second.Error)
        );
    }

    [Fact]
    public async Task TheRealPipelineNeverRetriesA4xxOrA429AndIsConfiguredWithAFiveSecondRetryDelay()
    {
        StubHandler handler = new(
            (_, _) =>
                (
                    HttpStatusCode.BadRequest,
                    "{\"user\":\"invalid\",\"errors\":[\"user key is invalid\"],\"status\":0}"
                )
        );
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Environment"] = "Local",
                }
            )
            .Build();
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<ISecretStore>(
            provider => new InMemorySecretStore()
        );
        services.AddNashaNotify(configuration);
        services
            .AddHttpClient<IPushoverClient, PushoverClient>()
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await provider
            .GetRequiredService<ISecretStore>()
            .SetAsync(
                SecretNames.PushoverToken,
                FakeKeys.Token,
                CancellationToken.None
            );

        Result<PushoverSent> sent = await provider
            .GetRequiredService<IPushoverClient>()
            .SendAsync(Emergency(), CancellationToken.None);

        Assert.Equal(
            PushoverFailureKind.InvalidUserKey,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Single(handler.Requests);
        Assert.Equal(5, PushoverLimits.RetryDelaySeconds);
    }

    [Fact]
    public async Task CancelByTagPostsTheTokenToTheTagAddressAndASecondCancelIsHarmless()
    {
        (PushoverClient client, StubHandler handler, _, _) = Make(
            (_, _) => (HttpStatusCode.OK, Good)
        );

        Result first = await client.CancelByTagAsync(
            "test-1",
            CancellationToken.None
        );
        Result second = await client.CancelByTagAsync(
            "test-1",
            CancellationToken.None
        );

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.EndsWith(
                "/1/receipts/cancel_by_tag/test-1.json",
                request.Url,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "token=" + FakeKeys.Token,
                request.Body,
                StringComparison.Ordinal
            );
        });
    }

    [Fact]
    public async Task CancelByTagFailureIsAResultThatNeverShowsTheToken()
    {
        (PushoverClient client, _, _, _) = Make(
            (_, _) => (HttpStatusCode.ServiceUnavailable, "{}")
        );

        Result cancelled = await client.CancelByTagAsync(
            "test-1",
            CancellationToken.None
        );

        Assert.True(cancelled.IsFailure);
        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(cancelled.Error)
        );
        Assert.DoesNotContain(
            FakeKeys.Token,
            cancelled.Error.Message,
            StringComparison.Ordinal
        );
        Result blank = await client.CancelByTagAsync(
            " ",
            CancellationToken.None
        );
        Assert.Equal(
            PushoverFailureKind.InvalidMessage,
            PushoverErrors.KindOf(blank.Error)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRealPipelineNeverRetriesASendSoATimeoutThenSuccessCannotRingTwice(
        bool networkError
    )
    {
        int calls = 0;
        StubHandler handler = new(
            (_, _) =>
            {
                if (calls++ > 0)
                {
                    return (
                        HttpStatusCode.OK,
                        "{\"status\":1,\"request\":\"r\",\"receipt\":\"rAAAA\"}"
                    );
                }

                return networkError
                    ? throw new HttpRequestException("fake: connection lost")
                    : (HttpStatusCode.ServiceUnavailable, "{}");
            }
        );
        await using ServiceProvider provider = await RealPipelineAsync(handler);

        Result<PushoverSent> sent = await provider
            .GetRequiredService<IPushoverClient>()
            .SendAsync(Emergency(), CancellationToken.None);

        Assert.True(sent.IsFailure);
        Assert.Equal(
            PushoverFailureKind.Unavailable,
            PushoverErrors.KindOf(sent.Error)
        );
        Assert.Single(handler.Requests);
    }

    private static async Task<ServiceProvider> RealPipelineAsync(
        StubHandler handler
    )
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Environment"] = "Local",
                }
            )
            .Build();
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<ISecretStore>(
            provider => new InMemorySecretStore()
        );
        services.AddNashaNotify(configuration);
        services
            .AddHttpClient<IPushoverClient, PushoverClient>()
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        ServiceProvider provider = services.BuildServiceProvider();
        await provider
            .GetRequiredService<ISecretStore>()
            .SetAsync(
                SecretNames.PushoverToken,
                FakeKeys.Token,
                CancellationToken.None
            );
        return provider;
    }

    private sealed class BrokenSecrets : ISecretStore
    {
        public Task<Result<string?>> GetAsync(
            string name,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Result<string?>>(
                Error.Conflict(
                    "The secret store (Key Vault) could not be read (HTTP 403, Forbidden)."
                )
            );

        public Task<Result> SetAsync(
            string name,
            string value,
            CancellationToken cancellationToken
        ) => Task.FromResult<Result>(Error.Conflict("no"));
    }
}
