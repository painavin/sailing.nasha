/*
 * Module Name
 *
 *      NotifyFakes.cs
 *
 * Abstract
 *
 *      Fakes for the alarm delivery facts: Pushover, the recipients, the
 *      settings reader. Keys, emails and receipts are obviously fake (uAAAA...,
 *      gAAAA..., rAAAA...); nothing here is a real person's data.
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
using Microsoft.Extensions.Primitives;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.Settings;

namespace NashaLib.Tests;

internal static class FakeKeys
{
    public const string Navin = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    public const string Shannon = "uBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

    public const string Third = "uCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";

    public const string Token = "aTOKENTOKENTOKENTOKENTOKENTOKEN";

    public const string NavinEmail = "navin@example.invalid";

    public const string ShannonEmail = "shannon@example.invalid";
}

internal sealed class FakeAlertRecipients : IAlertRecipients
{
    public List<AlertRecipient> People { get; } = new();

    public List<string> Cleared { get; } = new();

    public Error? ListFails { get; set; }

    public Error? ClearFails { get; set; }

    public bool ClearThrows { get; set; }

    public static FakeAlertRecipients Two() =>
        new()
        {
            People =
            {
                new AlertRecipient(
                    "navin",
                    "Navin",
                    FakeKeys.Navin,
                    FakeKeys.NavinEmail
                ),
                new AlertRecipient(
                    "shannon",
                    "Shannon",
                    FakeKeys.Shannon,
                    null
                ),
            },
        };

    public Task<Result<IReadOnlyList<AlertRecipient>>> ListAsync(
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<Result<IReadOnlyList<AlertRecipient>>>(
            ListFails is not null
                ? ListFails
                : Result.Success<IReadOnlyList<AlertRecipient>>([.. People])
        );

    public List<SkippedRecipient> Skipped { get; } = new();

    public Task<Result<AlertRecipientList>> ListWithSkippedAsync(
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<Result<AlertRecipientList>>(
            ListFails is not null
                ? ListFails
                : Result.Success(
                    new AlertRecipientList([.. People], [.. Skipped])
                )
        );

    public Task<Result> ClearPushoverKeyAsync(
        string personId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        if (ClearThrows)
        {
            throw new InvalidOperationException(
                "fake: the people store is down"
            );
        }

        if (ClearFails is not null)
        {
            return Task.FromResult<Result>(ClearFails);
        }

        Cleared.Add(personId);
        int found = People.FindIndex(person => person.PersonId == personId);
        if (found >= 0)
        {
            People[found] = People[found] with { PushoverKey = null };
        }

        return Task.FromResult(Result.Success());
    }
}

// A scripted Pushover: each key can be valid, dead, or fail; each receipt is
// acknowledged by saying so.
internal sealed class FakePushover : IPushoverClient
{
    private int _receipts;

    // Everything it was asked to do, in order, for "validated before anything
    // was sent".
    public List<string> Calls { get; } = new();

    public List<PushoverMessage> Sent { get; } = new();

    public List<string> Cancelled { get; } = new();

    public List<DateTimeOffset> ReceiptReads { get; } = new();

    public HashSet<string> DeadKeys { get; } = new(StringComparer.Ordinal);

    public Error? ValidateFails { get; set; }

    public Error? SendFails { get; set; }

    public Task<Result<PushoverAppLimits>> CheckTokenAsync(
        string token,
        CancellationToken cancellationToken
    ) => Task.FromResult(Result.Success(new PushoverAppLimits(10000, 9990)));

    // A failure or a throw for one person's send only (a credential that stops
    // working part-way through a run).
    public Dictionary<string, Error> SendFailsFor { get; } =
        new(StringComparer.Ordinal);

    public HashSet<string> SendThrowsFor { get; } = new(StringComparer.Ordinal);

    public Error? ReceiptFails { get; set; }

    // Receipts whose cancel fails, and whether a cancel throws instead of
    // answering.
    public HashSet<string> CancelFailsFor { get; } =
        new(StringComparer.Ordinal);

    public bool CancelThrows { get; set; }

    // Cancel by tag: the tags asked for, whether it fails or throws.
    public List<string> TagsCancelled { get; } = new();

    public bool CancelByTagFails { get; set; }

    public bool CancelByTagThrows { get; set; }

    // Keys whose send Pushover accepts (a receipt is open, with its tag) but
    // whose answer is lost: the caller sees an unknown outcome.
    public HashSet<string> SendLostFor { get; } = new(StringComparer.Ordinal);

    // The tag each open receipt carries, and the receipts cancelled by id or
    // by tag. A cancelled receipt reads as expired when polled.
    public Dictionary<string, string> ReceiptTags { get; } =
        new(StringComparer.Ordinal);

    public HashSet<string> CancelledReceipts { get; } =
        new(StringComparer.Ordinal);

    // A send cut off mid-call by the client going away.
    public HashSet<string> SendCancelledFor { get; } =
        new(StringComparer.Ordinal);

    public TimeProvider? Clock { get; set; }

    // Receipts that have been acknowledged, with the time.
    public Dictionary<string, DateTimeOffset> Acknowledged { get; } =
        new(StringComparer.Ordinal);

    public HashSet<string> ExpiredReceipts { get; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, string> ReceiptOwners { get; } =
        new(StringComparer.Ordinal);

    public Task<Result<PushoverSent>> SendAsync(
        PushoverMessage message,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("send:" + message.UserKey);
        if (SendCancelledFor.Contains(message.UserKey))
        {
            throw new OperationCanceledException("fake: the client left");
        }

        if (SendLostFor.Contains(message.UserKey))
        {
            Sent.Add(message);
            string lost =
                "rLOST"
                + (++_receipts).ToString(
                    System.Globalization.CultureInfo.InvariantCulture
                );
            ReceiptOwners[lost] = message.UserKey;
            ReceiptTags[lost] = message.Tag ?? string.Empty;
            return Task.FromResult<Result<PushoverSent>>(
                PushoverErrors.Create(
                    PushoverFailureKind.Unavailable,
                    "Pushover could not be reached (TimeoutRejectedException)."
                )
            );
        }

        if (SendThrowsFor.Contains(message.UserKey))
        {
            throw new Azure.Identity.CredentialUnavailableException(
                "fake: the identity could not sign in"
            );
        }

        if (SendFailsFor.TryGetValue(message.UserKey, out Error? failsFor))
        {
            return Task.FromResult<Result<PushoverSent>>(failsFor);
        }

        if (SendFails is not null)
        {
            return Task.FromResult<Result<PushoverSent>>(SendFails);
        }

        if (DeadKeys.Contains(message.UserKey))
        {
            return Task.FromResult<Result<PushoverSent>>(
                PushoverErrors.Create(
                    PushoverFailureKind.InvalidUserKey,
                    "Pushover says the user key is invalid: user key is invalid"
                )
            );
        }

        Sent.Add(message);
        string receipt =
            "rAAAA"
            + (++_receipts).ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
        ReceiptOwners[receipt] = message.UserKey;
        ReceiptTags[receipt] = message.Tag ?? string.Empty;
        return Task.FromResult(
            Result.Success(
                new PushoverSent(
                    "req"
                        + _receipts.ToString(
                            System.Globalization.CultureInfo.InvariantCulture
                        ),
                    message.Priority == PushoverPriority.Emergency
                        ? receipt
                        : null
                )
            )
        );
    }

    public Task<Result<PushoverReceipt>> GetReceiptAsync(
        string receipt,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("receipt:" + receipt);
        ReceiptReads.Add(Clock?.GetUtcNow() ?? DateTimeOffset.UtcNow);
        if (ReceiptFails is not null)
        {
            return Task.FromResult<Result<PushoverReceipt>>(ReceiptFails);
        }

        bool acknowledged = Acknowledged.TryGetValue(
            receipt,
            out DateTimeOffset at
        );
        return Task.FromResult(
            Result.Success(
                new PushoverReceipt(
                    acknowledged,
                    acknowledged ? at : null,
                    ExpiredReceipts.Contains(receipt)
                        || CancelledReceipts.Contains(receipt),
                    null,
                    null
                )
            )
        );
    }

    public Task<Result> CancelAsync(
        string receipt,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("cancel:" + receipt);
        if (CancelThrows)
        {
            throw new InvalidOperationException("fake: cancel blew up");
        }

        if (CancelFailsFor.Contains(receipt))
        {
            return Task.FromResult<Result>(
                PushoverErrors.Create(
                    PushoverFailureKind.Unavailable,
                    "Pushover is not working (HTTP 503)."
                )
            );
        }

        Cancelled.Add(receipt);
        CancelledReceipts.Add(receipt);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> CancelByTagAsync(
        string tag,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("cancel-tag:" + tag);
        TagsCancelled.Add(tag);
        if (CancelByTagThrows)
        {
            throw new InvalidOperationException("fake: cancel by tag blew up");
        }

        if (!CancelByTagFails)
        {
            foreach (
                string receipt in ReceiptTags.Keys.Where(open =>
                    ReceiptTags[open] == tag
                )
            )
            {
                CancelledReceipts.Add(receipt);
            }
        }

        return Task.FromResult<Result>(
            CancelByTagFails
                ? PushoverErrors.Create(
                    PushoverFailureKind.Unavailable,
                    "Pushover is not working (HTTP 503)."
                )
                : Result.Success()
        );
    }

    public Task<Result<PushoverUserCheck>> ValidateAsync(
        string userKey,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("validate:" + userKey);
        if (ValidateFails is not null)
        {
            return Task.FromResult<Result<PushoverUserCheck>>(ValidateFails);
        }

        return Task.FromResult(
            Result.Success(
                new PushoverUserCheck(
                    !DeadKeys.Contains(userKey),
                    DeadKeys.Contains(userKey) ? [] : ["phone"]
                )
            )
        );
    }

    public string ReceiptOf(string userKey) =>
        ReceiptOwners.First(pair => pair.Value == userKey).Key;
}

// The settings a test alarm reads, without a store. Unset recipients behave
// like the real reader: Effective throws.
internal sealed class FakeSettingsReader : ISettingsReader
{
    public bool RecipientsUnset { get; set; }

    public int EscalateMinutes { get; set; } = 10;

    public SettingsSnapshot Current => Build();

    public Task<SettingsSnapshot> GetAsync(
        CancellationToken cancellationToken
    ) => Task.FromResult(Build());

    public Task<SettingsSnapshot> RefreshAsync(
        CancellationToken cancellationToken
    ) => Task.FromResult(Build());

    public IChangeToken GetChangeToken() =>
        new CancellationChangeToken(CancellationToken.None);

    private SettingsSnapshot Build()
    {
        Dictionary<string, JsonNode?> stored = new(StringComparer.Ordinal)
        {
            [SettingKeys.AlertEscalateMinutes] = JsonValue.Create(
                EscalateMinutes
            ),
        };
        if (!RecipientsUnset)
        {
            stored[SettingKeys.AlertRecipients] = new JsonArray(
                "owner@example.invalid"
            );
        }

        return new SettingsSnapshot(stored);
    }
}
