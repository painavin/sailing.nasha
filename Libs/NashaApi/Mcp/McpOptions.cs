/*
 * Module Name
 *
 *      McpOptions.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 3
 *
 * Abstract
 *
 *      The "Nasha:Mcp" section: the Entra tenant and the server registration
 *      a connector token must name, and its startup validation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaApi.Mcp;

public sealed class McpOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Mcp";

    // Empty means the connector is off: every call is refused.
    public string? TenantId { get; set; }

    // The server registration's client ID: a v2 access token's `aud`.
    public string? Audience { get; set; }

    // The origin clients use (https://www.svnasha.com): the proxy hides
    // it from the function, so the resource address cannot come from the
    // request.
    public string? PublicBaseUrl { get; set; }

    public string Instance { get; set; } = "https://login.microsoftonline.com/";

    // The host clients sign in on, when it differs from the one in the
    // token's `iss` (svnasha.ciamlogin.com against the tenant-id host).
    public string? AuthorizationInstance { get; set; }

    // Comma separated client ids; when set, the token's `azp` must be one.
    public string? AllowedClients { get; set; }

    public IReadOnlyList<string> AllowedClientIds =>
        (AllowedClients ?? "").Split(
            [',', ' ', ';'],
            StringSplitOptions.RemoveEmptyEntries
                | StringSplitOptions.TrimEntries
        );

    public bool IsConfigured => !string.IsNullOrWhiteSpace(TenantId);

    public string Issuer => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";

    // Entra's OAuth 2.1 profile, which accepts the address as `resource`.
    public string AuthorizationServer =>
        $"{(AuthorizationInstance ?? Instance).TrimEnd('/')}/{TenantId}/oauth21/2026-08";

    public string MetadataAddress =>
        $"{Issuer}/.well-known/openid-configuration";
}

public sealed class McpOptionsValidator : IValidateOptions<McpOptions>
{
    public ValidateOptionsResult Validate(string? name, McpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        bool hasAudience = !string.IsNullOrWhiteSpace(options.Audience);
        if (!options.IsConfigured)
        {
            return hasAudience
                ? ValidateOptionsResult.Fail(
                    $"{McpOptions.SectionName} is partly set: {nameof(options.TenantId)} is empty but {nameof(options.Audience)} is set. Set both or neither."
                )
                : ValidateOptionsResult.Success;
        }

        List<string> failures = [];
        if (!Guid.TryParse(options.TenantId, out _))
        {
            failures.Add(
                $"{McpOptions.SectionName}:{nameof(options.TenantId)} must be a tenant GUID."
            );
        }

        if (!Guid.TryParse(options.Audience, out _))
        {
            failures.Add(
                $"{McpOptions.SectionName}:{nameof(options.Audience)} must be the server registration's client ID (a GUID)."
            );
        }

        if (
            !Uri.TryCreate(
                options.Instance,
                UriKind.Absolute,
                out Uri? instance
            )
            || instance.Scheme != Uri.UriSchemeHttps
        )
        {
            failures.Add(
                $"{McpOptions.SectionName}:{nameof(options.Instance)} must be an https URL."
            );
        }

        if (
            !string.IsNullOrWhiteSpace(options.AuthorizationInstance)
            && (
                !Uri.TryCreate(
                    options.AuthorizationInstance,
                    UriKind.Absolute,
                    out Uri? authorization
                )
                || authorization.Scheme != Uri.UriSchemeHttps
            )
        )
        {
            failures.Add(
                $"{McpOptions.SectionName}:{nameof(options.AuthorizationInstance)} must be an https URL."
            );
        }

        foreach (string client in options.AllowedClientIds)
        {
            if (!Guid.TryParse(client, out _))
            {
                failures.Add(
                    $"{McpOptions.SectionName}:{nameof(options.AllowedClients)} must be comma separated client ids (GUIDs)."
                );
                break;
            }
        }

        if (
            !Uri.TryCreate(
                options.PublicBaseUrl,
                UriKind.Absolute,
                out Uri? publicUri
            )
            || publicUri.Scheme != Uri.UriSchemeHttps
            || options.PublicBaseUrl!.EndsWith('/')
            || publicUri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(publicUri.Query)
            || !string.IsNullOrEmpty(publicUri.Fragment)
        )
        {
            failures.Add(
                $"{McpOptions.SectionName}:{nameof(options.PublicBaseUrl)} must be an https origin with no path, query or trailing slash, such as https://www.svnasha.com."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
