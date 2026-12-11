/*
 * Module Name
 *
 *      InviteEmail.cs
 *
 * Abstract
 *
 *      The invitation email `users invite` sends: a pure builder for the text and HTML, and the mailer seam. The
 *      Azure Communication Services mailer is in Sources/AzureEmail/AcsInviteMailer.cs.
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

using NashaLib.Common;

namespace NashaLib.People;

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

        string inviter = CleanName(request.InvitedBy);
        string role = RoleInWords(request.Role);
        string until = WhenText(request.LinkWorksUntil, request.BoatTimeZone);
        string[] steps =
        [
            "Open the link above.",
            "Choose to sign up, and use THIS email address (the one this message was sent to).",
            "Enter the code that is emailed to you.",
            "You will then see a message that you have no access yet. That is expected.",
            "Wait for the confirmation from Navin, then sign in again.",
        ];

        StringBuilder text = new StringBuilder()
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
        foreach ((string? step, int stepIdx) in steps.Select((step, stepIdx) => (step, stepIdx)))
        {
            text.AppendLine($"{stepIdx + 1}. {step}");
        }

        text.AppendLine().AppendLine("If you weren't expecting this, you can ignore it.").AppendLine().AppendLine("SV Nasha");

        StringBuilder html = new StringBuilder()
            .AppendLine("<!doctype html>")
            .AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><title>You're invited to SV Nasha</title></head>")
            .AppendLine("<body style=\"font-family: Arial, Helvetica, sans-serif; font-size: 16px; line-height: 1.5; color: #1a1a1a;\">")
            .AppendLine("<p>Hello,</p>")
            .AppendLine($"<p>{Html(inviter)} has invited you to SV Nasha, the boat's website and logbook, as {Html(role)}.</p>")
            .AppendLine($"<p><a href=\"{Html(request.SignUpUrl)}\">Sign up here</a><br>{Html(request.SignUpUrl)}</p>")
            .AppendLine($"<p>This link works until about {Html(until)}. After that, ask Navin to invite you again.</p>")
            .AppendLine("<p>What to do:</p>")
            .AppendLine("<ol>");
        foreach (string step in steps)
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
        "lookout" => "a Lookout (sees emergency information, float plans and where the boat is)",
        _ => "a member",
    };

    // The boat's clock with its offset, since .NET has no zone abbreviations (Q3).
    public static string WhenText(DateTimeOffset when, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        DateTimeOffset local = TimeZoneInfo.ConvertTime(when, zone);
        TimeSpan offset = local.Offset;
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{local:HH:mm} boat time ({zone.Id}, UTC{sign}{offset.Duration():hh\\:mm})");
    }

    // An inviter that looks like an address is not shown: the email never carries a personal address.
    public static string CleanName(string? name)
    {
        string cleaned = new string((name ?? string.Empty).Select(character => char.IsControl(character) ? ' ' : character).ToArray()).Trim();
        if (cleaned.Length == 0 || cleaned.Contains('@', StringComparison.Ordinal))
        {
            return "The SV Nasha owner";
        }

        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }

    private static string Html(string value) => WebUtility.HtmlEncode(value);
}
