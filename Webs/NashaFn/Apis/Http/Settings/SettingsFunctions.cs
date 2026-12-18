/*
 * Module Name
 *
 *      SettingsFunctions.cs
 *
 *      The owner's settings routes as Azure Functions: thin triggers that call
 *      SettingsApi, which checks the Owner role before any body is read.
 *      Responses are never cached.
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

// The Functions host takes the first route that matches, in function order, not
// the most specific, so GetSetting ("settings/{key}") would answer
// settings/changes and settings/people with a 404. The key is constrained to
// leave them to their own functions.
public static class SettingsFnRoutes
{
    public const string One = "settings/{key:regex(^(?!(changes|people)$).+$)}";
}

public sealed class ListSettings(
    PrincipalReader reader,
    SettingsApi settingsApi
)
{
    [Function(nameof(ListSettings))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = SettingsRoutes.List
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await settingsApi.ListAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class ListSettingChanges(
    PrincipalReader reader,
    SettingsApi settingsApi
)
{
    [Function(nameof(ListSettingChanges))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = SettingsRoutes.Changes
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await settingsApi.ChangesAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class ListSettingPeople(
    PrincipalReader reader,
    SettingsApi settingsApi
)
{
    [Function(nameof(ListSettingPeople))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = SettingsRoutes.People
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        IQueryCollection query = request.Query;
        return LogbookHttp.ToHttp(
            await settingsApi.PeopleAsync(
                principal,
                query["role"],
                query["q"],
                query["take"],
                query["after"],
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class GetSetting(PrincipalReader reader, SettingsApi settingsApi)
{
    [Function(nameof(GetSetting))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = SettingsFnRoutes.One
        )]
            HttpRequest request,
        string key,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await settingsApi.GetAsync(principal, key, cancellationToken),
            principal
        );
    }
}

public sealed class SaveSetting(PrincipalReader reader, SettingsApi settingsApi)
{
    [Function(nameof(SaveSetting))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = SettingsFnRoutes.One
        )]
            HttpRequest request,
        string key,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = settingsApi.CheckAccess(
            principal,
            edit: true
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<SaveSettingRequest> read =
            await LogbookHttp.ReadBodyAsync<SaveSettingRequest>(
                request,
                principal,
                cancellationToken,
                SettingsApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await settingsApi.SaveAsync(
                principal,
                key,
                body,
                LogbookHttp.IfMatch(request),
                cancellationToken
            ),
            principal
        );
    }
}

// DELETE is reset to default.
public sealed class ResetSetting(
    PrincipalReader reader,
    SettingsApi settingsApi
)
{
    [Function(nameof(ResetSetting))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
            Route = SettingsFnRoutes.One
        )]
            HttpRequest request,
        string key,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        bool confirm =
            bool.TryParse(request.Query["confirm"], out bool confirmed)
            && confirmed;
        return LogbookHttp.ToHttp(
            await settingsApi.ResetAsync(
                principal,
                key,
                LogbookHttp.IfMatch(request),
                confirm,
                cancellationToken
            ),
            principal
        );
    }
}
