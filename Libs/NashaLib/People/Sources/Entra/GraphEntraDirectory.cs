/*
 * Module Name
 *
 *      GraphEntraDirectory.cs
 *
 * Abstract
 *
 *      IEntraDirectory over Microsoft Graph with a plain HttpClient (decision #55): paging, retry on 429 and 503, JSON through
 *      System.Text.Json. Sign-up needs the beta authenticationEventsFlows endpoint, which the v1.0 SDK doesn't have.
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
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.People.Sources.Entra;

// Who the token says is signed in; the display name is read from /me.
public sealed record SignedInAdmin(string TenantId, string ObjectId, string FallbackName);

public sealed class GraphEntraDirectory(
    HttpClient http,
    Func<CancellationToken, Task<string>> getToken,
    SignedInAdmin admin,
    IPause pause,
    TimeProvider timeProvider) : IEntraDirectory
{
    public const string V1 = "https://graph.microsoft.com/v1.0";

    public const string Beta = "https://graph.microsoft.com/beta";

    public const int MaxTries = 4;

    private static readonly TimeSpan _longestRetryWait = TimeSpan.FromSeconds(60);

    public async Task<TenantContext> GetContextAsync(CancellationToken cancellationToken)
    {
        var organization = await GetAsync($"{V1}/organization?$select=id,displayName,verifiedDomains", cancellationToken);
        var org = organization?["value"]?.AsArray().FirstOrDefault() ?? throw new EntraDirectoryException("Graph returned no organization.");
        var domain = org["verifiedDomains"]?.AsArray().FirstOrDefault(entry => entry?["isDefault"]?.GetValue<bool>() == true)?["name"]?.GetValue<string>() ?? string.Empty;
        var me = await GetAsync($"{V1}/me?$select=displayName,mail,userPrincipalName", cancellationToken);
        var name = me?["displayName"]?.GetValue<string>();
        var address = me?["mail"]?.GetValue<string>() is { Length: > 0 } mail ? mail : me?["userPrincipalName"]?.GetValue<string>();
        return new TenantContext(
            org["id"]?.GetValue<string>() ?? string.Empty,
            org["displayName"]?.GetValue<string>() ?? string.Empty,
            domain,
            admin.ObjectId,
            string.IsNullOrWhiteSpace(name) ? admin.FallbackName : name)
        {
            AdminAddress = string.IsNullOrWhiteSpace(address) ? null : address,
        };
    }

    public async Task<SignUpFlow?> FindSignUpFlowAsync(string displayName, CancellationToken cancellationToken)
    {
        var flows = await GetAllAsync($"{Beta}/identity/authenticationEventsFlows", cancellationToken);
        var matches = flows.Where(flow => string.Equals(flow["displayName"]?.GetValue<string>(), displayName, StringComparison.Ordinal)).ToList();
        if (matches.Count > 1)
        {
            throw new EntraDirectoryException($"{matches.Count} user flows are called '{displayName}'; expected one.");
        }

        if (matches.Count == 0)
        {
            return null;
        }

        // The list may leave out the flow's own settings, so read it by id.
        var id = matches[0]["id"]?.GetValue<string>() ?? throw new EntraDirectoryException("A user flow has no id.");
        var flow = await GetAsync($"{Beta}/identity/authenticationEventsFlows/{id}", cancellationToken);
        var allowed = flow?["onInteractiveAuthFlowStart"]?["isSignUpAllowed"]
            ?? throw new EntraDirectoryException($"User flow '{displayName}' does not report isSignUpAllowed.");
        return new SignUpFlow(id, displayName, allowed.GetValue<bool>());
    }

    public Task SetSignUpAllowedAsync(string flowId, bool allowed, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["@odata.type"] = "#microsoft.graph.externalUsersSelfServiceSignUpEventsFlow",
            ["onInteractiveAuthFlowStart"] = new JsonObject
            {
                ["@odata.type"] = "#microsoft.graph.onInteractiveAuthFlowStartExternalUsersSelfServiceSignUp",
                ["isSignUpAllowed"] = allowed,
            },
        };
        return SendAsync(HttpMethod.Patch, $"{Beta}/identity/authenticationEventsFlows/{Uri.EscapeDataString(flowId)}", body, cancellationToken);
    }

    public async Task<IReadOnlyList<DirectoryUser>> ListUsersAsync(CancellationToken cancellationToken)
    {
        var users = await GetAllAsync($"{V1}/users?$select=id,displayName,createdDateTime,userType,mail,identities&$top=999", cancellationToken);
        return users.Select(MapUser).ToList();
    }

    public async Task<DirectoryUser> CreateUserAsync(NewMember member, CancellationToken cancellationToken)
    {
        // The shape of a person who signed up by code: no passwordProfile.
        var body = new JsonObject
        {
            ["accountEnabled"] = true,
            ["displayName"] = member.DisplayName,
            ["userType"] = "Member",
            ["identities"] = new JsonArray(member.Identities
                .Select(identity => (JsonNode)new JsonObject
                {
                    ["signInType"] = identity.SignInType,
                    ["issuer"] = identity.Issuer,
                    ["issuerAssignedId"] = identity.IssuerAssignedId,
                })
                .ToArray()),
        };
        var created = await SendAsync(HttpMethod.Post, $"{V1}/users", body, cancellationToken);
        return MapUser(created ?? throw new EntraDirectoryException("Graph returned no user after creating one."));
    }

    public Task DeleteUserAsync(string userId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"{V1}/users/{Uri.EscapeDataString(userId)}", null, cancellationToken);

    public Task PurgeDeletedUserAsync(string userId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"{V1}/directory/deletedItems/{Uri.EscapeDataString(userId)}", null, cancellationToken);

    public async Task<WebApp?> FindWebAppAsync(string displayName, CancellationToken cancellationToken)
    {
        var filter = Uri.EscapeDataString($"displayName eq '{displayName.Replace("'", "''", StringComparison.Ordinal)}'");
        var principals = await GetAllAsync($"{V1}/servicePrincipals?$filter={filter}&$select=id,displayName,appRoles", cancellationToken);
        if (principals.Count > 1)
        {
            throw new EntraDirectoryException($"{principals.Count} enterprise apps are called '{displayName}'; expected one.");
        }

        if (principals.Count == 0)
        {
            return null;
        }

        var roles = (principals[0]["appRoles"]?.AsArray() ?? [])
            .Where(role => role?["isEnabled"]?.GetValue<bool>() != false && !string.IsNullOrEmpty(role?["value"]?.GetValue<string>()))
            .Select(role => new AppRoleInfo(role!["id"]!.GetValue<string>(), role["value"]!.GetValue<string>()))
            .ToList();
        return new WebApp(principals[0]["id"]!.GetValue<string>(), roles);
    }

    public async Task<IReadOnlyList<RoleAssignment>> ListAssignmentsAsync(string servicePrincipalId, CancellationToken cancellationToken)
    {
        var assigned = await GetAllAsync($"{V1}/servicePrincipals/{Uri.EscapeDataString(servicePrincipalId)}/appRoleAssignedTo?$top=999", cancellationToken);
        return assigned
            .Select(entry => new RoleAssignment(
                entry["id"]!.GetValue<string>(), entry["principalId"]!.GetValue<string>(), entry["appRoleId"]!.GetValue<string>()))
            .ToList();
    }

    public async Task<RoleAssignment> AddAssignmentAsync(string servicePrincipalId, string userId, string appRoleId, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["principalId"] = userId, ["resourceId"] = servicePrincipalId, ["appRoleId"] = appRoleId };
        var created = await SendAsync(HttpMethod.Post, $"{V1}/servicePrincipals/{Uri.EscapeDataString(servicePrincipalId)}/appRoleAssignedTo", body, cancellationToken);
        return new RoleAssignment(
            created?["id"]?.GetValue<string>() ?? throw new EntraDirectoryException("Graph returned no assignment id."), userId, appRoleId);
    }

    public Task RemoveAssignmentAsync(string servicePrincipalId, string assignmentId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"{V1}/servicePrincipals/{Uri.EscapeDataString(servicePrincipalId)}/appRoleAssignedTo/{Uri.EscapeDataString(assignmentId)}", null, cancellationToken);

    private static DirectoryUser MapUser(JsonNode? node)
    {
        var user = node ?? throw new EntraDirectoryException("Graph returned an empty user.");
        var identities = (user["identities"]?.AsArray() ?? [])
            .Select(identity => new DirectoryIdentity(
                identity?["signInType"]?.GetValue<string>() ?? string.Empty,
                identity?["issuer"]?.GetValue<string>() ?? string.Empty,
                identity?["issuerAssignedId"]?.GetValue<string>() ?? string.Empty))
            .ToList();
        DateTimeOffset? created = DateTimeOffset.TryParse(
            user["createdDateTime"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.ToUniversalTime()
            : null;
        return new DirectoryUser(
            user["id"]?.GetValue<string>() ?? throw new EntraDirectoryException("Graph returned a user with no id."),
            user["displayName"]?.GetValue<string>(),
            created,
            user["userType"]?.GetValue<string>(),
            user["mail"]?.GetValue<string>(),
            identities);
    }

    private Task<JsonNode?> GetAsync(string url, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, url, null, cancellationToken);

    // Follows @odata.nextLink until it runs out.
    private async Task<List<JsonNode>> GetAllAsync(string url, CancellationToken cancellationToken)
    {
        var all = new List<JsonNode>();
        string? next = url;
        while (next is not null)
        {
            var page = await GetAsync(next, cancellationToken);
            foreach (var item in page?["value"]?.AsArray() ?? [])
            {
                if (item is not null)
                {
                    all.Add(item);
                }
            }

            next = page?["@odata.nextLink"]?.GetValue<string>();
        }

        return all;
    }

    private async Task<JsonNode?> SendAsync(HttpMethod method, string url, JsonNode? body, CancellationToken cancellationToken)
    {
        for (var attemptIdx = 1; ; attemptIdx++)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await getToken(cancellationToken));
            if (body is not null)
            {
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }

            using var response = await http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && attemptIdx < MaxTries)
            {
                await pause.PauseAsync(RetryWait(response, attemptIdx), cancellationToken);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new EntraDirectoryException(DescribeFailure(response.StatusCode, text), (int)response.StatusCode);
            }

            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
    }

    // Retry-After wins (capped); otherwise 1, 2, 4 seconds.
    private TimeSpan RetryWait(HttpResponseMessage response, int attemptIdx)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta
            ?? (header?.Date is { } date ? date - timeProvider.GetUtcNow() : TimeSpan.FromSeconds(Math.Pow(2, attemptIdx - 1)));
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait > _longestRetryWait ? _longestRetryWait : wait;
    }

    private static string DescribeFailure(HttpStatusCode status, string text)
    {
        string? code = null;
        string? message = null;
        try
        {
            var error = JsonNode.Parse(text)?["error"];
            code = error?["code"]?.GetValue<string>();
            message = error?["message"]?.GetValue<string>();
        }
        catch (System.Text.Json.JsonException)
        {
            // Not JSON: the status alone will do.
        }

        var detail = string.Join(": ", new[] { code, message }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (detail.Length > 300)
        {
            detail = detail[..300];
        }

        return $"Microsoft Graph answered {(int)status} {status}" + (detail.Length > 0 ? $" ({detail})" : string.Empty) + ".";
    }
}
