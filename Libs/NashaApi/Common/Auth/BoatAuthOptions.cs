/*
 * Module Name
 *
 *      BoatAuthOptions.cs
 *
 * Reference
 *
 *      docs/architecture/boat/boat-checkin.md section 2
 *
 * Abstract
 *
 *      The "Nasha:Boat" section: which Entra tenant, API and device client IDs
 *      a boat token must name, and its startup validation.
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

namespace NashaApi.Helpers;

public sealed class BoatAuthOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Boat";

    // Empty means no boat is accepted yet: every boat request is refused, and
    // the refusal is logged as an error.
    public string? TenantId { get; set; }

    // The API app registration's client ID: a v2 access token's `aud` is the
    // client ID, not the App ID URI.
    public string? Audience { get; set; }

    // One Entra app registration per device; taking an ID out revokes that
    // device on the next request.
    public List<string> AllowedClientIds { get; set; } = [];

    public string Instance { get; set; } = "https://login.microsoftonline.com/";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(TenantId);

    public string Issuer => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";

    public string MetadataAddress =>
        $"{Issuer}/.well-known/openid-configuration";
}

public sealed class BoatAuthOptionsValidator : IValidateOptions<BoatAuthOptions>
{
    public ValidateOptionsResult Validate(string? name, BoatAuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        bool hasAudience = !string.IsNullOrWhiteSpace(options.Audience);
        bool hasDevices = options.AllowedClientIds.Count > 0;
        if (!options.IsConfigured)
        {
            // Wholly empty is "no boat yet"; half set is a mistake that would
            // refuse every boat silently.
            return hasAudience || hasDevices
                ? ValidateOptionsResult.Fail(
                    $"{BoatAuthOptions.SectionName} is partly set: {nameof(options.TenantId)} is empty but {(hasAudience ? nameof(options.Audience) : nameof(options.AllowedClientIds))} is set. Set all of it or none."
                )
                : ValidateOptionsResult.Success;
        }

        List<string> failures = new();
        if (!hasDevices)
        {
            failures.Add(
                $"{BoatAuthOptions.SectionName}:{nameof(options.AllowedClientIds)} is empty, so every boat would be refused. List at least one device client ID."
            );
        }

        if (!Guid.TryParse(options.TenantId, out _))
        {
            failures.Add(
                $"{BoatAuthOptions.SectionName}:{nameof(options.TenantId)} must be a tenant GUID."
            );
        }

        if (!Guid.TryParse(options.Audience, out _))
        {
            failures.Add(
                $"{BoatAuthOptions.SectionName}:{nameof(options.Audience)} must be the API's client ID (a GUID)."
            );
        }

        foreach (string clientId in options.AllowedClientIds)
        {
            if (!Guid.TryParse(clientId, out _))
            {
                failures.Add(
                    $"{BoatAuthOptions.SectionName}:{nameof(options.AllowedClientIds)}: '{clientId}' is not a client ID."
                );
            }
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
                $"{BoatAuthOptions.SectionName}:{nameof(options.Instance)} must be an https URL."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
