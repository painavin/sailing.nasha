/*
 * Module Name
 *
 *      DevSignIn.cs
 *
 * Abstract
 *
 *      Development-only sign-in for NashaWeb: /.auth/login/dev?user=owner|editor|crew|shore|public sets a cookie,
 *      and API requests then carry an x-ms-client-principal header shaped like Static Web Apps'. Registered only
 *      when Nasha:Environment is Local (design rule 2). The sample users carry their roles the way Entra app roles
 *      arrive (decision #35), through the real roles function code.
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
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Domain;

namespace NashaWeb.Helpers;

// Fixed, obviously fake identities: the .invalid domain can never receive mail.
internal sealed record DevUser(string Name, Guid ObjectId, string DisplayName, Role? Role)
{
    public string Email => $"{Name}@dev.invalid";
}

// Serialised as {"typ","val"}, the claim shape Static Web Apps uses.
internal sealed record DevClaim([property: JsonPropertyName("typ")] string Type, [property: JsonPropertyName("val")] string Value);

internal static class DevSignIn
{
    public const string LoginPath = "/.auth/login/" + SignInProviders.Dev;

    public const string LogoutPath = "/.auth/logout";

    public const string MePath = "/.auth/me";

    public const string CookieName = "nasha_dev_user";

    public static readonly IReadOnlyList<DevUser> Users =
    [
        new("owner", new Guid("00000000-0000-4000-8000-00000000d001"), "Dev Owner", Role.Owner),
        new("editor", new Guid("00000000-0000-4000-8000-00000000d002"), "Dev Editor", Role.Editor),
        new("crew", new Guid("00000000-0000-4000-8000-00000000d003"), "Dev Crew", Role.Crew),
        new("shore", new Guid("00000000-0000-4000-8000-00000000d004"), "Dev Shore Contact", Role.ShoreContact),
        new("public", new Guid("00000000-0000-4000-8000-00000000d005"), "Dev Visitor", null),
    ];

    public static WebApplication UseDevSignIn(this WebApplication app)
    {
        // Static Web Apps adds the header at its edge; here the cookie stands in for its session.
        app.Use(async (context, next) =>
        {
            if (TryGetUser(context.Request, out var user))
            {
                context.Request.Headers[ClientPrincipalHeader.Name] = EncodePrincipal(user);
            }

            await next(context);
        });

        app.MapGet(LoginPath, (HttpContext context, string? user, string? post_login_redirect_uri) =>
        {
            if (string.IsNullOrEmpty(user))
            {
                return Results.Text(
                    "Development sign-in. Choose a user: " + string.Join(", ", Users.Select(candidate => $"{LoginPath}?user={candidate.Name}")) + "\n");
            }

            if (Find(user) is null)
            {
                return Results.BadRequest($"Unknown development user '{user}'. Use one of: {string.Join(", ", Users.Select(candidate => candidate.Name))}.");
            }

            context.Response.Cookies.Append(CookieName, user, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/" });
            return Results.LocalRedirect(SafeLocalPath(post_login_redirect_uri));
        });

        app.MapGet(LogoutPath, (HttpContext context) =>
        {
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            return Results.Redirect("/");
        });

        // Same shape as Static Web Apps' /.auth/me; the roles come from the real roles function code.
        app.MapGet(MePath, async (HttpRequest request, RolesApi rolesApi, CancellationToken cancellationToken) =>
        {
            if (!TryGetUser(request, out var user))
            {
                return Results.Json(new { clientPrincipal = (object?)null });
            }

            var claims = ClaimsOf(user);
            var signIn = JsonSerializer.SerializeToUtf8Bytes(new
            {
                identityProvider = SignInProviders.Dev,
                userId = UserIdOf(user),
                userDetails = user.ObjectId.ToString("D"),
                claims,
            });
            using var body = new MemoryStream(signIn);
            var roles = await rolesApi.GetRolesAsync(body, cancellationToken);

            return Results.Json(new
            {
                clientPrincipal = new
                {
                    identityProvider = SignInProviders.Dev,
                    userId = UserIdOf(user),
                    userDetails = user.ObjectId.ToString("D"),
                    userRoles = new[] { "anonymous", "authenticated" }.Concat(roles.Roles),
                    claims,
                },
            });
        });

        return app;
    }

    // Shaped like the ID token claims Static Web Apps passes on, with the app role in a roles claim.
    internal static IReadOnlyList<DevClaim> ClaimsOf(DevUser user)
    {
        var claims = new List<DevClaim>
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
            SignInProviders.Dev, UserIdOf(user), user.ObjectId.ToString("D"), user.Role is { } role ? [role] : []);

    private static DevUser? Find(string name) =>
        Users.FirstOrDefault(user => string.Equals(user.Name, name, StringComparison.Ordinal));

    private static bool TryGetUser(HttpRequest request, out DevUser user)
    {
        user = null!;
        if (!request.Cookies.TryGetValue(CookieName, out var name) || Find(name) is not { } found)
        {
            return false;
        }

        user = found;
        return true;
    }

    private static string UserIdOf(DevUser user) => user.ObjectId.ToString("N");

    // ASP.NET Core's own local-URL check (no host, no // or /\, no control characters): an open
    // redirect would make the dev sign-in a phishing aid.
    private static string SafeLocalPath(string? requested) =>
        RedirectHttpResult.IsLocalUrl(requested) ? requested! : "/account/";
}
