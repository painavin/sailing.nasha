/*
 * Module Name
 *
 *      InviteEmail.cs
 *
 * Abstract
 *
 *      The invitation email `users invite` sends: a pure builder for the text and HTML, the mailer seam, and the Azure
 *      Communication Services mailer (Entra sign-in, never a key).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Azure;
using Azure.Communication.Email;
using Azure.Core;

namespace NashaLib.Users;

public sealed record InviteEmail(string To, string Subject, string PlainText, string Html);

public sealed class InviteEmailRequest(string role, string invitedBy, DateTimeOffset linkWorksUntil, TimeZoneInfo boatTimeZone)
{
    public string Role { get; } = role;

    public string InvitedBy { get; } = invitedBy;

    public DateTimeOffset LinkWorksUntil { get; } = linkWorksUntil;

    public TimeZoneInfo BoatTimeZone { get; } = boatTimeZone;

    public string SignUpUrl { get; init; } = UserRules.SignUpUrl;
}

public interface IInviteMailer
{
    // Names the settings still missing (and how to find them), or success.
    Result CheckSettings();

    Task<Result> SendAsync(InviteEmail email, CancellationToken cancellationToken);
}

public static class InviteEmailBuilder
{
    public const string Subject = "You're invited to SV Nasha";

    // Nothing in the body names the recipient: only the role and the link.
    public static InviteEmail Build(string to, InviteEmailRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var inviter = CleanName(request.InvitedBy);
        var role = RoleInWords(request.Role);
        var until = WhenText(request.LinkWorksUntil, request.BoatTimeZone);
        string[] steps =
        [
            "Open the link above.",
            "Choose to sign up, and use THIS email address (the one this message was sent to).",
            "Enter the code that is emailed to you.",
            "You will then see a message that you have no access yet. That is expected.",
            "Wait for the confirmation from Navin, then sign in again.",
        ];

        var text = new StringBuilder()
            .AppendLine("Hello,")
            .AppendLine()
            .AppendLine($"{inviter} has invited you to SV Nasha, the boat's website and logbook, as {role}.")
            .AppendLine()
            .AppendLine("Sign-up link:")
            .AppendLine(request.SignUpUrl)
            .AppendLine()
            .AppendLine($"This link works until about {until}. After that, ask Navin to invite you again.")
            .AppendLine()
            .AppendLine("What to do:");
        foreach (var (step, stepIdx) in steps.Select((step, stepIdx) => (step, stepIdx)))
        {
            text.AppendLine($"{stepIdx + 1}. {step}");
        }

        text.AppendLine().AppendLine("If you weren't expecting this, you can ignore it.").AppendLine().AppendLine("SV Nasha");

        var html = new StringBuilder()
            .AppendLine("<!doctype html>")
            .AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><title>You're invited to SV Nasha</title></head>")
            .AppendLine("<body style=\"font-family: Arial, Helvetica, sans-serif; font-size: 16px; line-height: 1.5; color: #1a1a1a;\">")
            .AppendLine("<p>Hello,</p>")
            .AppendLine($"<p>{Html(inviter)} has invited you to SV Nasha, the boat's website and logbook, as {Html(role)}.</p>")
            .AppendLine($"<p><a href=\"{Html(request.SignUpUrl)}\">Sign up here</a><br>{Html(request.SignUpUrl)}</p>")
            .AppendLine($"<p>This link works until about {Html(until)}. After that, ask Navin to invite you again.</p>")
            .AppendLine("<p>What to do:</p>")
            .AppendLine("<ol>");
        foreach (var step in steps)
        {
            html.AppendLine($"<li>{Html(step)}</li>");
        }

        html.AppendLine("</ol>")
            .AppendLine("<p>If you weren't expecting this, you can ignore it.</p>")
            .AppendLine("<p>SV Nasha</p>")
            .AppendLine("</body></html>");

        return new InviteEmail(to, Subject, text.ToString(), html.ToString());
    }

    public static string RoleInWords(string role) => role switch
    {
        "owner" => "an Owner (full control of the site)",
        "editor" => "an Editor (can change the logbook and documents)",
        "crew" => "Crew (can read the logbook and crew documents)",
        "shorecontact" => "a Shore contact (sees emergency information and float plans)",
        _ => "a member",
    };

    // The boat's clock with its offset, since .NET has no zone abbreviations (Q3).
    public static string WhenText(DateTimeOffset when, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var local = TimeZoneInfo.ConvertTime(when, zone);
        var offset = local.Offset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{local:HH:mm} boat time ({zone.Id}, UTC{sign}{offset.Duration():hh\\:mm})");
    }

    // An inviter that looks like an address is not shown: the email never carries a personal address.
    public static string CleanName(string? name)
    {
        var cleaned = new string((name ?? string.Empty).Select(character => char.IsControl(character) ? ' ' : character).ToArray()).Trim();
        if (cleaned.Length == 0 || cleaned.Contains('@', StringComparison.Ordinal))
        {
            return "The SV Nasha owner";
        }

        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }

    private static string Html(string value) => WebUtility.HtmlEncode(value);
}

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
