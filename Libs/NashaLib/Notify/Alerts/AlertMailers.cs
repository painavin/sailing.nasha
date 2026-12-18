/*
 * Module Name
 *
 *      AlertMailers.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 8
 *
 * Abstract
 *
 *      The informational alarm email: Azure Communication Services in Azure
 *      (Entra sign-in, never a key); memory in Local and in tests. An email
 *      cannot be acknowledged, so it never decides an alarm's outcome and its
 *      failure is reported, never hidden.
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
using Azure;
using Azure.Communication.Email;
using Azure.Core;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Notify;

public sealed class AlertMailOptions
{
    public const string SectionName = NashaOptions.SectionName + ":AlertMail";

    // The ACS resource's https endpoint (az communication show -n svnasha-acs
    // ... --query hostName).
    public string? AcsEndpoint { get; set; }

    // The sender address on the verified domain.
    public string? Sender { get; set; }
}

public sealed class AcsAlertMailer(
    IOptions<AlertMailOptions> options,
    TokenCredential credential
) : IAlertMailer
{
    [FixedLimit(
        FixedLimitArea.Retries,
        "How long to wait before sending an alarm email again after a server error",
        "seconds"
    )]
    public const int RetryDelaySeconds = 2;

    public async Task<Result> SendAsync(
        AlertEmail email,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(email);

        if (
            !Uri.TryCreate(
                options.Value.AcsEndpoint,
                UriKind.Absolute,
                out Uri? endpoint
            )
            || endpoint.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrWhiteSpace(options.Value.Sender)
        )
        {
            return Error.Validation(
                $"The alarm email is not set up: set {AlertMailOptions.SectionName}:{nameof(AlertMailOptions.AcsEndpoint)} and {AlertMailOptions.SectionName}:{nameof(AlertMailOptions.Sender)}."
            );
        }

        EmailClient client = new(endpoint, credential);
        EmailMessage message = new(
            options.Value.Sender.Trim(),
            email.To,
            new EmailContent(email.Subject) { PlainText = email.PlainText }
        );
        for (int attemptIdx = 1; ; attemptIdx++)
        {
            try
            {
                await client.SendAsync(
                    WaitUntil.Started,
                    message,
                    cancellationToken
                );
                return Result.Success();
            }
            catch (RequestFailedException exception)
                when (exception.Status >= 500 && attemptIdx < 2)
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(RetryDelaySeconds),
                    cancellationToken
                );
            }
            catch (RequestFailedException exception)
            {
                // The status and Azure's code only; the recipient is never
                // named.
                return Error.Conflict(
                    $"Azure Communication Services refused the alarm email (HTTP {exception.Status}, {exception.ErrorCode})."
                );
            }
            catch (Exception exception)
                when (exception
                        is not OperationCanceledException
                            and not RequestFailedException
                )
            {
                return Error.Conflict(
                    "Could not get a token for Azure Communication Services to send the alarm email."
                );
            }
        }
    }
}

// What a Local run and the tests use: nothing leaves the machine.
public sealed class InMemoryAlertMailer : IAlertMailer
{
    private readonly object _gate = new();

    private readonly List<AlertEmail> _sent = new();

    // When set, every send fails with this text (a test of the failure path).
    public string? FailWith { get; set; }

    public IReadOnlyList<AlertEmail> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public Task<Result> SendAsync(
        AlertEmail email,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(email);
        cancellationToken.ThrowIfCancellationRequested();

        if (FailWith is not null)
        {
            return Task.FromResult<Result>(Error.Conflict(FailWith));
        }

        lock (_gate)
        {
            _sent.Add(email);
        }

        return Task.FromResult(Result.Success());
    }
}
