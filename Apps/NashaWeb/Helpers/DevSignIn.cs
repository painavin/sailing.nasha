/*
 * Module Name
 *
 *      DevSignIn.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/export/export-and-backups.md section 5.2
 *
 * Abstract
 *
 *      Development-only sign-in for NashaWeb:
 *      /.auth/login/dev?user=owner|editor|crew|lookout|public sets a cookie,
 *      with an optional name= and email= (an object id derived from the
 *      email, to test mapping people), and API requests then carry an x-ms-client-principal header shaped like
 *      Static Web Apps'. Registered only when Nasha:Environment is Local
 *      (design rule 2). The sample users carry their roles the way Entra app
 *      roles arrive, through the real roles function code.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Helpers;

// Fixed, obviously fake identities: the .invalid domain can never receive mail.
internal sealed record DevUser(
    string Name,
    Guid ObjectId,
    string DisplayName,
    Role? Role
)
{
    // Set by the email= parameter; the object id is then derived from it.
    public string? EmailOverride { get; init; }

    public string Email => EmailOverride ?? $"{Name}@dev.invalid";
}

// Serialised as {"typ","val"}, the claim shape Static Web Apps uses.
internal sealed record DevClaim(
    [property: JsonPropertyName("typ")] string Type,
    [property: JsonPropertyName("val")] string Value
);

internal static partial class DevSignIn
{
    public const string LoginPath = "/.auth/login/" + SignInProviders.Dev;

    // The live Static Web Apps sign-in path the site links to; locally it opens
    // the chooser below.
    public const string ChooserPath = "/.auth/login/" + SignInProviders.Entra;

    public const string LogoutPath = "/.auth/logout";

    public const string MePath = "/.auth/me";

    public const string CookieName = "nasha_dev_user";

    public const string NameCookieName = "nasha_dev_name";

    public const string EmailCookieName = "nasha_dev_email";

    public const int MaxNameLength = 60;

    public const int MaxEmailLength = 254;

    public static readonly IReadOnlyList<DevUser> Users =
    [
        new(
            "owner",
            new Guid("00000000-0000-4000-8000-00000000d001"),
            "Dev Owner",
            Role.Owner
        ),
        new(
            "editor",
            new Guid("00000000-0000-4000-8000-00000000d002"),
            "Dev Editor",
            Role.Editor
        ),
        new(
            "crew",
            new Guid("00000000-0000-4000-8000-00000000d003"),
            "Dev Crew",
            Role.Crew
        ),
        new(
            "lookout",
            new Guid("00000000-0000-4000-8000-00000000d004"),
            "Dev Lookout",
            Role.Lookout
        ),
        new(
            "public",
            new Guid("00000000-0000-4000-8000-00000000d005"),
            "Dev Visitor",
            null
        ),
    ];

    public static WebApplication UseDevSignIn(this WebApplication app)
    {
        // Static Web Apps adds the header at its edge; here the cookie stands
        // in for its session.
        app.Use(
            async (context, next) =>
            {
                if (TryGetUser(context.Request, out DevUser? user))
                {
                    context.Request.Headers[ClientPrincipalHeader.Name] =
                        EncodePrincipal(user);
                }

                await next(context);
            }
        );

        app.MapGet(
            ChooserPath,
            (HttpContext context, string? post_login_redirect_uri) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(
                    ChooserHtml(SafeReturnPath(post_login_redirect_uri, "/")),
                    "text/html",
                    Encoding.UTF8
                );
            }
        );

        app.MapGet(
            LoginPath,
            (
                HttpContext context,
                string? user,
                string? name,
                string? email,
                string? post_login_redirect_uri
            ) =>
            {
                if (string.IsNullOrEmpty(user))
                {
                    return Results.Text(
                        "Development sign-in. Choose a user: "
                            + string.Join(
                                ", ",
                                Users.Select(candidate =>
                                    $"{LoginPath}?user={candidate.Name}"
                                )
                            )
                            + "\n"
                    );
                }

                if (Find(user) is null)
                {
                    return Results.BadRequest(
                        $"Unknown development user '{user}'. Use one of: {string.Join(", ", Users.Select(candidate => candidate.Name))}."
                    );
                }

                // Validated, never cleaned up: a bad name is refused rather than
                // turned into a different one.
                if (
                    !TryNormalizeName(
                        name,
                        out string? displayName,
                        out string? nameError
                    )
                )
                {
                    return Results.BadRequest(nameError);
                }

                if (
                    !TryNormalizeEmail(
                        email,
                        out string? normalizedEmail,
                        out string? emailError
                    )
                )
                {
                    return Results.BadRequest(emailError);
                }

                CookieOptions cookieOptions = new()
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                };
                context.Response.Cookies.Append(
                    CookieName,
                    user,
                    cookieOptions
                );
                if (displayName is null)
                {
                    if (context.Request.Cookies.ContainsKey(NameCookieName))
                    {
                        context.Response.Cookies.Delete(
                            NameCookieName,
                            new CookieOptions { Path = "/" }
                        );
                    }
                }
                else
                {
                    context.Response.Cookies.Append(
                        NameCookieName,
                        Uri.EscapeDataString(displayName),
                        cookieOptions
                    );
                }

                if (normalizedEmail is null)
                {
                    if (context.Request.Cookies.ContainsKey(EmailCookieName))
                    {
                        context.Response.Cookies.Delete(
                            EmailCookieName,
                            new CookieOptions { Path = "/" }
                        );
                    }
                }
                else
                {
                    context.Response.Cookies.Append(
                        EmailCookieName,
                        Uri.EscapeDataString(normalizedEmail),
                        cookieOptions
                    );
                }

                return Results.LocalRedirect(
                    SafeReturnPath(post_login_redirect_uri, "/account/")
                );
            }
        );

        app.MapGet(
            LogoutPath,
            (HttpContext context, string? post_logout_redirect_uri) =>
            {
                context.Response.Cookies.Delete(
                    CookieName,
                    new CookieOptions { Path = "/" }
                );
                context.Response.Cookies.Delete(
                    NameCookieName,
                    new CookieOptions { Path = "/" }
                );
                context.Response.Cookies.Delete(
                    EmailCookieName,
                    new CookieOptions { Path = "/" }
                );
                return Results.LocalRedirect(
                    SafeReturnPath(post_logout_redirect_uri, "/")
                );
            }
        );

        // Same shape as Static Web Apps' /.auth/me; the roles come from the
        // real roles function code.
        app.MapGet(
            MePath,
            async (
                HttpRequest request,
                RolesApi rolesApi,
                CancellationToken cancellationToken
            ) =>
            {
                if (!TryGetUser(request, out DevUser? user))
                {
                    return Results.Json(
                        new { clientPrincipal = (object?)null }
                    );
                }

                IReadOnlyList<DevClaim> claims = ClaimsOf(user);
                byte[] signIn = JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        identityProvider = SignInProviders.Dev,
                        userId = UserIdOf(user),
                        userDetails = user.ObjectId.ToString("D"),
                        claims,
                    }
                );
                using MemoryStream body = new(signIn);
                GetRolesResponse roles = await rolesApi.GetRolesAsync(
                    body,
                    cancellationToken
                );

                return Results.Json(
                    new
                    {
                        clientPrincipal = new
                        {
                            identityProvider = SignInProviders.Dev,
                            userId = UserIdOf(user),
                            userDetails = user.ObjectId.ToString("D"),
                            userRoles = new[]
                            {
                                "anonymous",
                                "authenticated",
                            }.Concat(roles.Roles),
                            claims,
                        },
                    }
                );
            }
        );

        return app;
    }

    // Shaped like the ID token claims Static Web Apps passes on, with the app
    // role in a roles claim.
    internal static IReadOnlyList<DevClaim> ClaimsOf(DevUser user)
    {
        List<DevClaim> claims = new()
        {
            new("oid", user.ObjectId.ToString("D")),
            new("name", user.DisplayName),
            new("email", user.Email),
        };
        if (user.Role is { } role)
        {
            claims.Add(new("roles", RoleRules.ToSiteRoleName(role)));
        }

        return claims;
    }

    internal static string EncodePrincipal(DevUser user) =>
        ClientPrincipalHeader.Encode(
            SignInProviders.Dev,
            UserIdOf(user),
            user.ObjectId.ToString("D"),
            user.Role is { } role ? [role] : []
        );

    private static DevUser? Find(string name) =>
        Users.FirstOrDefault(user =>
            string.Equals(user.Name, name, StringComparison.Ordinal)
        );

    private static bool TryGetUser(HttpRequest request, out DevUser user)
    {
        user = null!;
        if (
            !request.Cookies.TryGetValue(CookieName, out string? name)
            || Find(name) is not { } found
        )
        {
            return false;
        }

        // The cookie is the browser's, so the name is checked again; a bad one
        // falls back to the sample name.
        user =
            request.Cookies.TryGetValue(NameCookieName, out string? stored)
            && TryNormalizeName(
                Uri.UnescapeDataString(stored),
                out string? displayName,
                out _
            )
            && displayName is not null
                ? found with
                {
                    DisplayName = displayName,
                }
                : found;
        if (
            request.Cookies.TryGetValue(EmailCookieName, out string? email)
            && TryNormalizeEmail(
                Uri.UnescapeDataString(email),
                out string? normalized,
                out _
            )
            && normalized is not null
        )
        {
            user = user with
            {
                EmailOverride = normalized,
                ObjectId = ObjectIdFromEmail(normalized),
            };
        }

        return true;
    }

    // Null (missing or whitespace only) is fine. A plain address only, in
    // lower case as the people list stores it.
    internal static bool TryNormalizeEmail(
        string? raw,
        out string? email,
        out string? error
    )
    {
        email = null;
        error = null;
        string? trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        if (trimmed.Length > MaxEmailLength || !PlainEmail().IsMatch(trimmed))
        {
            error =
                $"The email must be a plain address of up to {MaxEmailLength} characters.";
            return false;
        }

        email = trimmed.ToLowerInvariant();
        return true;
    }

    // The same email is the same person on every sign-in; no real Entra
    // account has these ids (name-based, version 5 shape).
    internal static Guid ObjectIdFromEmail(string normalizedEmail)
    {
        byte[] hash = SHA256.HashData(
            Encoding.UTF8.GetBytes("nasha-dev-sign-in:" + normalizedEmail)
        );
        byte[] bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    [GeneratedRegex(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z")]
    private static partial Regex PlainEmail();

    // Null name (missing or whitespace only) is fine. Only letters, space,
    // hyphen, apostrophe and full stop pass, so no claim separator, quote,
    // markup or control character can reach the sign-in claims.
    internal static bool TryNormalizeName(
        string? raw,
        out string? name,
        out string? error
    )
    {
        name = null;
        error = null;
        string? trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        if (trimmed.EnumerateRunes().Count() > MaxNameLength)
        {
            error = $"The name must be 1 to {MaxNameLength} characters.";
            return false;
        }

        if (!AllowedName().IsMatch(trimmed))
        {
            error =
                "The name may only contain letters, spaces, hyphens, apostrophes and full stops.";
            return false;
        }

        name = trimmed;
        return true;
    }

    [GeneratedRegex(@"^[\p{L}\p{M} '.\-]+\z")]
    private static partial Regex AllowedName();

    private static string UserIdOf(DevUser user) => user.ObjectId.ToString("N");

    // Same rule as safeReturnPath in site-tabs.ts: one of our own paths with at
    // most a plain query, else the fallback. An open redirect would make the
    // dev sign-in a phishing aid.
    internal static string SafeReturnPath(string? requested, string fallback)
    {
        if (string.IsNullOrEmpty(requested))
        {
            return fallback;
        }

        int queryAt = requested.IndexOf('?', StringComparison.Ordinal);
        string path = queryAt == -1 ? requested : requested[..queryAt];
        string query = queryAt == -1 ? string.Empty : requested[queryAt..];
        if (
            !SafePath().IsMatch(path)
            || (query.Length > 0 && !SafeQuery().IsMatch(query))
        )
        {
            return fallback;
        }

        return query == "?" ? path : path + query;
    }

    [GeneratedRegex(@"^/(?![/\\])[A-Za-z0-9\-._~/]*\z")]
    private static partial Regex SafePath();

    [GeneratedRegex(@"^\?[A-Za-z0-9\-._~=&%+]*\z")]
    private static partial Regex SafeQuery();

    private static string ChooserHtml(string returnTo)
    {
        HtmlEncoder encoder = HtmlEncoder.Default;
        StringBuilder html = new();
        html.Append(
            """
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex">
            <title>Development sign-in</title>
            <style>
            :root { color-scheme: light dark; --bg: #ffffff; --fg: #14202b; --muted: #43525f; --warn-bg: #fff4d6; --warn-fg: #4a3500; --accent: #0b5c63; }
            @media (prefers-color-scheme: dark) { :root { --bg: #10171d; --fg: #e8eef2; --muted: #b3c1cb; --warn-bg: #3a2e08; --warn-fg: #ffe6a3; --accent: #6fd0d8; } }
            body { font-family: system-ui, sans-serif; background: var(--bg); color: var(--fg); max-width: 36rem; margin: 2rem auto; padding: 0 1rem; line-height: 1.5; }
            .notice { background: var(--warn-bg); color: var(--warn-fg); padding: 0.75rem 1rem; border-radius: 0.5rem; }
            fieldset { border: 1px solid var(--muted); border-radius: 0.5rem; margin: 1rem 0; }
            label { display: block; margin: 0.4rem 0; }
            input[type=text] { font: inherit; width: 100%; box-sizing: border-box; padding: 0.4rem; }
            small { color: var(--muted); }
            button { font: inherit; padding: 0.5rem 1.25rem; background: var(--accent); color: var(--bg); border: 0; border-radius: 0.4rem; cursor: pointer; }
            :focus-visible { outline: 3px solid var(--accent); outline-offset: 2px; }
            </style>
            </head>
            <body>
            <main>
            <h1>Development sign-in</h1>
            <p class="notice" role="note"><strong>Local only, not real sign-in.</strong> This page exists only when NashaWeb runs with Nasha__Environment=Local.</p>
            <form method="get" action="
            """.TrimEnd()
        );
        html.Append(encoder.Encode(LoginPath))
            .Append("\">\n<fieldset>\n<legend>Sample user</legend>\n");
        (string Name, string Label)[] labels = new (string Name, string Label)[]
        {
            ("owner", "Owner"),
            ("editor", "Editor"),
            ("crew", "Crew"),
            ("lookout", "Lookout"),
        };
        foreach ((string? name, string? label) in labels)
        {
            string id = "user-" + name;
            html.Append("<label for=\"")
                .Append(encoder.Encode(id))
                .Append("\"><input type=\"radio\" name=\"user\" id=\"")
                .Append(encoder.Encode(id))
                .Append("\" value=\"")
                .Append(encoder.Encode(name))
                .Append('"')
                .Append(name == "owner" ? " checked" : string.Empty)
                .Append("> ")
                .Append(encoder.Encode(label))
                .Append("</label>\n");
        }

        html.Append(
            "</fieldset>\n<p><label for=\"name\">Display name (optional)</label>\n"
        );
        html.Append(
                "<input type=\"text\" id=\"name\" name=\"name\" maxlength=\""
            )
            .Append(MaxNameLength)
            .Append(
                "\" autocomplete=\"off\" aria-describedby=\"name-hint\">\n"
            );
        html.Append("<small id=\"name-hint\">Up to ")
            .Append(MaxNameLength)
            .Append(
                " letters, spaces, hyphens, apostrophes or full stops. Blank keeps the sample name.</small></p>\n"
            );
        html.Append(
                "<p><label for=\"email\">Email (optional, to test mapping people)</label>\n<input type=\"text\" id=\"email\" name=\"email\" maxlength=\""
            )
            .Append(MaxEmailLength)
            .Append(
                "\" autocomplete=\"off\" aria-describedby=\"email-hint\">\n<small id=\"email-hint\">A plain address. The same email is always the same person. Blank keeps the sample user.</small></p>\n"
            );
        html.Append(
                "<input type=\"hidden\" name=\"post_login_redirect_uri\" value=\""
            )
            .Append(encoder.Encode(returnTo))
            .Append("\">\n");
        html.Append(
            "<button type=\"submit\">Sign in</button>\n</form>\n</main>\n</body>\n</html>\n"
        );
        return html.ToString();
    }
}
