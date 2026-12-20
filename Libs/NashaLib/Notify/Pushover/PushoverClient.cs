/*
 * Module Name
 *
 *      PushoverClient.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 8
 *
 * Abstract
 *
 *      The Pushover API over a plain HttpClient. The application token is read
 *      from the secret store on every call. Every failure is a Result carrying
 *      Pushover's own text with the token and the user key removed; nothing is
 *      swallowed and a 4xx is never retried. The send itself is never retried
 *      (an unknown outcome is cancelled by tag); other calls retry 5xx and
 *      timeouts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NashaLib.Common;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace NashaLib.Notify;

public sealed class PushoverClient(
    HttpClient http,
    ISecretStore secrets,
    ILogger<PushoverClient> logger
) : IPushoverClient
{
    private static readonly JsonSerializerOptions _json = new(
        JsonSerializerDefaults.Web
    )
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    // Set on the send request: the resilience handler must not retry it.
    public static readonly HttpRequestOptionsKey<bool> NoRetry = new(
        "Nasha.Pushover.NoRetry"
    );

    public async Task<Result<PushoverSent>> SendAsync(
        PushoverMessage message,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(message);

        Error? invalid = Check(message);
        if (invalid is not null)
        {
            return invalid;
        }

        Result<string> token = await ReadTokenAsync(cancellationToken);
        if (token.IsFailure)
        {
            return token.Error;
        }

        Dictionary<string, string> form = new(StringComparer.Ordinal)
        {
            ["token"] = token.Value,
            ["user"] = message.UserKey,
            ["message"] = message.Body,
            ["priority"] = ((int)message.Priority).ToString(
                CultureInfo.InvariantCulture
            ),
        };
        if (!string.IsNullOrEmpty(message.Title))
        {
            form["title"] = message.Title;
        }

        if (message.Priority == PushoverPriority.Emergency)
        {
            form["retry"] = Seconds(message.Retry!.Value);
            form["expire"] = Seconds(message.Expire!.Value);
        }

        if (!string.IsNullOrEmpty(message.Tag))
        {
            form["tags"] = message.Tag;
        }

        using HttpRequestMessage request = new(
            HttpMethod.Post,
            "1/messages.json"
        )
        {
            Content = new FormUrlEncodedContent(form),
        };
        // Pushover has no idempotency key, so a retry could ring twice; the
        // caller cancels by tag instead (NotifyServices).
        request.Options.Set(NoRetry, true);
        Result<Answer> answer = await CallAsync(
            "send",
            request,
            token.Value,
            message.UserKey,
            cancellationToken
        );
        if (answer.IsFailure)
        {
            return answer.Error;
        }

        if (
            message.Priority == PushoverPriority.Emergency
            && string.IsNullOrWhiteSpace(answer.Value.Receipt)
        )
        {
            return Failure(
                "send",
                PushoverFailureKind.Rejected,
                "Pushover accepted an emergency message but gave no receipt, so its acknowledgement could not be followed."
            );
        }

        return new PushoverSent(
            answer.Value.Request ?? string.Empty,
            string.IsNullOrWhiteSpace(answer.Value.Receipt)
                ? null
                : answer.Value.Receipt
        );
    }

    public async Task<Result<PushoverReceipt>> GetReceiptAsync(
        string receipt,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = CheckReceipt(receipt);
        if (invalid is not null)
        {
            return invalid;
        }

        Result<string> token = await ReadTokenAsync(cancellationToken);
        if (token.IsFailure)
        {
            return token.Error;
        }

        // Pushover takes the token in the query for this call, so the factory's
        // request logging is switched off (PushoverServices).
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            $"1/receipts/{receipt}.json?token={Uri.EscapeDataString(token.Value)}"
        );
        Result<Answer> answer = await CallAsync(
            "receipt",
            request,
            token.Value,
            null,
            cancellationToken
        );
        if (answer.IsFailure)
        {
            return answer.Error;
        }

        // acknowledged_by is an account key and is not read at all.
        Answer read = answer.Value;
        return new PushoverReceipt(
            read.Acknowledged == 1,
            FromUnix(read.AcknowledgedAt),
            read.Expired == 1,
            FromUnix(read.ExpiresAt),
            FromUnix(read.LastDeliveredAt)
        );
    }

    public async Task<Result> CancelAsync(
        string receipt,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = CheckReceipt(receipt);
        if (invalid is not null)
        {
            return invalid;
        }

        Result<string> token = await ReadTokenAsync(cancellationToken);
        if (token.IsFailure)
        {
            return token.Error;
        }

        using HttpRequestMessage request = new(
            HttpMethod.Post,
            $"1/receipts/{receipt}/cancel.json"
        )
        {
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string> { ["token"] = token.Value }
            ),
        };
        Result<Answer> answer = await CallAsync(
            "cancel",
            request,
            token.Value,
            null,
            cancellationToken
        );
        return answer.IsFailure ? answer.Error : Result.Success();
    }

    public async Task<Result> CancelByTagAsync(
        string tag,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                "A message tag is needed to cancel by tag."
            );
        }

        Result<string> token = await ReadTokenAsync(cancellationToken);
        if (token.IsFailure)
        {
            return token.Error;
        }

        using HttpRequestMessage request = new(
            HttpMethod.Post,
            $"1/receipts/cancel_by_tag/{Uri.EscapeDataString(tag)}.json"
        )
        {
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string> { ["token"] = token.Value }
            ),
        };
        Result<Answer> answer = await CallAsync(
            "cancel by tag",
            request,
            token.Value,
            null,
            cancellationToken
        );
        return answer.IsFailure ? answer.Error : Result.Success();
    }

    public async Task<Result<PushoverAppLimits>> CheckTokenAsync(
        string token,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                "A Pushover application token is needed to check it."
            );
        }

        // GET pushover.net/api#limits: the token goes in the query, which
        // telemetry cuts off (QueryRedactingTelemetryProcessor).
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            $"1/apps/limits.json?token={Uri.EscapeDataString(token.Trim())}"
        );
        Result<Answer> answer = await CallAsync(
            "limits",
            request,
            token.Trim(),
            null,
            cancellationToken
        );
        return answer.IsFailure
            ? answer.Error
            : new PushoverAppLimits(answer.Value.Limit, answer.Value.Remaining);
    }

    public async Task<Result<PushoverUserCheck>> ValidateAsync(
        string userKey,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(userKey))
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                "A Pushover user key is needed to check it."
            );
        }

        Result<string> token = await ReadTokenAsync(cancellationToken);
        if (token.IsFailure)
        {
            return token.Error;
        }

        using HttpRequestMessage request = new(
            HttpMethod.Post,
            "1/users/validate.json"
        )
        {
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["token"] = token.Value,
                    ["user"] = userKey,
                }
            ),
        };
        Result<Answer> answer = await CallAsync(
            "validate",
            request,
            token.Value,
            userKey,
            cancellationToken
        );
        if (answer.IsFailure)
        {
            // A dead key is an answer, not a failure: the caller clears it.
            // Everything else (a bad token, an outage) is loud.
            return
                PushoverErrors.KindOf(answer.Error)
                == PushoverFailureKind.InvalidUserKey
                ? new PushoverUserCheck(false, [])
                : answer.Error;
        }

        return new PushoverUserCheck(true, answer.Value.Devices ?? []);
    }

    private static Error? Check(PushoverMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.UserKey))
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                "The message has no Pushover user key."
            );
        }

        if (
            string.IsNullOrWhiteSpace(message.Body)
            || message.Body.Length > PushoverLimits.MaxBodyLength
        )
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                $"A Pushover message must be 1 to {PushoverLimits.MaxBodyLength} characters; this one was {message.Body.Length}."
            );
        }

        if (message.Title is { Length: > PushoverLimits.MaxTitleLength })
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                $"A Pushover title can be at most {PushoverLimits.MaxTitleLength} characters."
            );
        }

        if (message.Priority != PushoverPriority.Emergency)
        {
            return null;
        }

        if (message.Retry is not { } retry || message.Expire is not { } expire)
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                "An emergency message needs a retry and an expire time."
            );
        }

        if (retry < TimeSpan.FromSeconds(PushoverLimits.MinRetrySeconds))
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                $"An emergency message repeats no faster than every {PushoverLimits.MinRetrySeconds} seconds."
            );
        }

        if (
            expire > TimeSpan.FromSeconds(PushoverLimits.MaxExpireSeconds)
            || expire <= TimeSpan.Zero
        )
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                $"An emergency message can repeat for at most {PushoverLimits.MaxExpireSeconds} seconds."
            );
        }

        // Pushover would cut the repeats short without saying so, which would
        // shorten an alarm silently.
        if (
            expire.TotalSeconds / retry.TotalSeconds
            > PushoverLimits.MaxRepeats
        )
        {
            return PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                $"An emergency message repeats at most {PushoverLimits.MaxRepeats} times; raise the retry or lower the expire time."
            );
        }

        return null;
    }

    private static Error? CheckReceipt(string receipt) =>
        string.IsNullOrWhiteSpace(receipt)
        || !receipt.All(char.IsAsciiLetterOrDigit)
            ? PushoverErrors.Create(
                PushoverFailureKind.InvalidMessage,
                "That is not a Pushover receipt."
            )
            : null;

    private static string Seconds(TimeSpan value) =>
        ((int)Math.Ceiling(value.TotalSeconds)).ToString(
            CultureInfo.InvariantCulture
        );

    private static DateTimeOffset? FromUnix(long seconds) =>
        seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    private async Task<Result<string>> ReadTokenAsync(
        CancellationToken cancellationToken
    )
    {
        Result<string?> read = await secrets.GetAsync(
            SecretNames.PushoverToken,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return Failure(
                "token",
                PushoverFailureKind.TokenMissing,
                $"The Pushover application token could not be read from the secret store: {read.Error.Message}"
            );
        }

        return string.IsNullOrWhiteSpace(read.Value)
            ? Failure(
                "token",
                PushoverFailureKind.TokenMissing,
                "The Pushover application token is not set. Nobody can be alerted until it is saved in the admin settings."
            )
            : read.Value.Trim();
    }

    private Error Failure(
        string operation,
        PushoverFailureKind kind,
        string message,
        params string?[] secretsToHide
    )
    {
        string text = PushoverErrors.Scrub(message, secretsToHide);
        logger.LogWarning(
            "Pushover {Operation} failed ({Kind}).",
            operation,
            kind
        );
        return PushoverErrors.Create(kind, text);
    }

    private async Task<Result<Answer>> CallAsync(
        string operation,
        HttpRequestMessage request,
        string token,
        string? userKey,
        CancellationToken cancellationToken
    )
    {
        try
        {
            using HttpResponseMessage response = await http.SendAsync(
                request,
                cancellationToken
            );
            string text = await response.Content.ReadAsStringAsync(
                cancellationToken
            );
            int code = (int)response.StatusCode;
            Answer? answer = Parse(text);
            string errors = answer?.Errors is { Length: > 0 } list
                ? string.Join("; ", list)
                : string.Empty;

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Failure(
                    operation,
                    PushoverFailureKind.LimitReached,
                    $"Pushover refused the call (HTTP 429): the account's monthly message limit is probably used up. {errors}".Trim(),
                    token,
                    userKey
                );
            }

            if (code >= 500)
            {
                return Failure(
                    operation,
                    PushoverFailureKind.Unavailable,
                    $"Pushover is not working (HTTP {code}). {errors}".Trim(),
                    token,
                    userKey
                );
            }

            if (answer is null)
            {
                return Failure(
                    operation,
                    PushoverFailureKind.Unavailable,
                    $"Pushover answered with something unreadable (HTTP {code}).",
                    token,
                    userKey
                );
            }

            if (answer.Status == 1 && code is >= 200 and < 300)
            {
                return answer;
            }

            if (
                string.Equals(
                    answer.User,
                    "invalid",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return Failure(
                    operation,
                    PushoverFailureKind.InvalidUserKey,
                    $"Pushover says the user key is invalid: {errors}".TrimEnd(
                        ' ',
                        ':'
                    ),
                    token,
                    userKey
                );
            }

            if (
                string.Equals(
                    answer.Token,
                    "invalid",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return Failure(
                    operation,
                    PushoverFailureKind.InvalidToken,
                    $"Pushover says the application token is invalid: {errors}".TrimEnd(
                        ' ',
                        ':'
                    ),
                    token,
                    userKey
                );
            }

            return Failure(
                operation,
                PushoverFailureKind.Rejected,
                $"Pushover refused the call (HTTP {code}): {(errors.Length == 0 ? "no reason given" : errors)}",
                token,
                userKey
            );
        }
        catch (Exception exception)
            when (exception
                    is HttpRequestException
                        or TimeoutRejectedException
                        or BrokenCircuitException
                || (
                    exception is OperationCanceledException
                    && !cancellationToken.IsCancellationRequested
                )
            )
        {
            // A timeout or a network failure: the text names the kind of
            // failure only, never the request.
            return Failure(
                operation,
                PushoverFailureKind.Unavailable,
                $"Pushover could not be reached ({exception.GetType().Name}).",
                token,
                userKey
            );
        }
    }

    private static Answer? Parse(string text)
    {
        try
        {
            return string.IsNullOrWhiteSpace(text)
                ? null
                : JsonSerializer.Deserialize<Answer>(text, _json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // acknowledged_by (an account key) is deliberately not a member, so it can
    // never be read, stored or shown.
    private sealed class Answer
    {
        public int Status { get; set; }

        public string? Request { get; set; }

        public string? Receipt { get; set; }

        public string[]? Errors { get; set; }

        public string? User { get; set; }

        public string? Token { get; set; }

        public string[]? Devices { get; set; }

        public int Limit { get; set; }

        public int Remaining { get; set; }

        public int Acknowledged { get; set; }

        public long AcknowledgedAt { get; set; }

        public long LastDeliveredAt { get; set; }

        public int Expired { get; set; }

        public long ExpiresAt { get; set; }
    }
}
