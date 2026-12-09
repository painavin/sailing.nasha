/*
 * Module Name
 *
 *      EntraModels.cs
 *
 * Abstract
 *
 *      The records and settings NashaApp's users verbs use with the svnasha External ID tenant (decision #55).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Users;

public sealed record DirectoryIdentity(string SignInType, string Issuer, string IssuerAssignedId);

public sealed record DirectoryUser(
    string Id,
    string? DisplayName,
    DateTimeOffset? CreatedAt,
    string? UserType,
    string? Mail,
    IReadOnlyList<DirectoryIdentity> Identities);

public enum IdentityKind
{
    Other,
    CodeAccount,
    MicrosoftAccount,
    Google,
    PasswordAccount,
}

public sealed record AppRoleInfo(string Id, string Value);

public sealed record WebApp(string ServicePrincipalId, IReadOnlyList<AppRoleInfo> Roles);

public sealed record RoleAssignment(string Id, string PrincipalId, string AppRoleId);

public sealed record SignUpFlow(string Id, string DisplayName, bool IsSignUpAllowed);

public sealed record TenantContext(string TenantId, string TenantName, string DefaultDomain, string AdminObjectId, string AdminName)
{
    // The operator's own address, shown unmasked on their own terminal.
    public string? AdminAddress { get; init; }
}

public sealed record NewMember(string DisplayName, IReadOnlyList<DirectoryIdentity> Identities);

// Settings for the users verbs, bound from the NASHA_* environment variables by NashaApp; none of the values is committed.
public sealed class EntraOptions
{
    public const string TenantIdKey = "NASHA_ENTRA_TENANT_ID";

    public const string ConfigDirKey = "NASHA_ENTRA_CONFIG_DIR";

    public const string AcsEndpointKey = "NASHA_ACS_ENDPOINT";

    public const string EmailSenderKey = "NASHA_EMAIL_SENDER";

    public const string DefaultConfigDir = "~/.azure-svnasha";

    public string? TenantId { get; set; }

    public string? ConfigDir { get; set; }

    public string? AcsEndpoint { get; set; }

    public string? EmailSender { get; set; }
}

// Graph or sign-in trouble the verbs turn into a Result; the message never holds a token.
public sealed class EntraDirectoryException(string message, int? statusCode = null) : Exception(message)
{
    public int? StatusCode { get; } = statusCode;
}
