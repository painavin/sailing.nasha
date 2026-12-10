/*
 * Module Name
 *
 *      AcsInviteMailer.cs
 *
 * Abstract
 *
 *      The Azure Communication Services mailer for the invitation email (Entra sign-in, never a key).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;

using Azure;
using Azure.Communication.Email;
using Azure.Core;

using NashaLib.Common;

namespace NashaLib.People.Sources.AzureEmail;

public sealed class AcsInviteMailer(Microsoft.Extensions.Options.IOptions<EntraOptions> options, TokenCredential credential) : IInviteMailer
{
    public Result CheckSettings()
    {
        var missing = new System.Collections.Generic.List<string>();
        if (!Uri.TryCreate(options.Value.AcsEndpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps)
        {
            missing.Add($"{EntraOptions.AcsEndpointKey} (https:// plus: az communication show -n svnasha-acs -g svnasha-rg --subscription sub-free --query hostName -o tsv)");
        }

        if (string.IsNullOrWhiteSpace(options.Value.EmailSender))
        {
            missing.Add($"{EntraOptions.EmailSenderKey} (the sender address, e.g. donotreply@sailingnasha.com)");
        }

        return missing.Count == 0
            ? Result.Success()
            : Error.Validation($"To send the invitation set: {string.Join("; ", missing)}. Or pass --no-email and share the link yourself.");
    }

    // One send, plus one retry on a 5xx; the recipient is never named in an error.
    public async Task<Result> SendAsync(InviteEmail email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);

        var settings = CheckSettings();
        if (settings.IsFailure)
        {
            return settings;
        }

        var client = new EmailClient(new Uri(options.Value.AcsEndpoint!), credential);
        var content = new EmailContent(email.Subject) { PlainText = email.PlainText, Html = email.Html };
        var message = new EmailMessage(options.Value.EmailSender!.Trim(), email.To, content);
        for (var attemptIdx = 1; ; attemptIdx++)
        {
            try
            {
                await client.SendAsync(WaitUntil.Started, message, cancellationToken);
                return Result.Success();
            }
            catch (RequestFailedException exception) when (exception.Status >= 500 && attemptIdx < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
            catch (RequestFailedException exception)
            {
                return Error.Conflict(
                    $"Azure Communication Services refused the email (HTTP {exception.Status}, {exception.ErrorCode}). "
                    + "A 401 or 403 usually means your default Azure CLI login lacks the email sender role on svnasha-acs.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not RequestFailedException)
            {
                return Error.Conflict(
                    "Could not get a token for Azure Communication Services from your default Azure CLI login (az login, subscription sub-free).");
            }
        }
    }
}
