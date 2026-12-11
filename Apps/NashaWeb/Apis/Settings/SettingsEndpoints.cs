/*
 * Module Name
 *
 *      SettingsEndpoints.cs
 *
 *      NashaWeb routes for the owner's settings (decision #88); every call is checked by SettingsApi, and none is cached.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Common;


namespace NashaWeb.Apis;

public static class SettingsEndpoints
{
    public static RouteGroupBuilder MapSettingsApis(this RouteGroupBuilder api)
    {
        var settings = api.MapGroup(string.Empty)
            .WithTags("Settings")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(new RequestSizeLimitAttribute(SettingsApi.MaxRequestBytes));

        settings.MapGet(SettingsRoutes.List, async (HttpContext http, PrincipalReader reader, SettingsApi settingsApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await settingsApi.ListAsync(principal, cancellationToken), principal);
        }).WithName("ListSettings");

        settings.MapGet(SettingsRoutes.Changes, async (HttpContext http, PrincipalReader reader, SettingsApi settingsApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await settingsApi.ChangesAsync(principal, cancellationToken), principal);
        }).WithName("ListSettingChanges");

        settings.MapGet(SettingsRoutes.One, async (string key, HttpContext http, PrincipalReader reader, SettingsApi settingsApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await settingsApi.GetAsync(principal, key, cancellationToken), principal);
        }).WithName("GetSetting");

        settings.MapPut(SettingsRoutes.One, async (string key, SaveSettingRequest request, [FromHeader(Name = SettingsRoutes.IfMatchHeader)] string? ifMatch, HttpContext http, PrincipalReader reader, SettingsApi settingsApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await settingsApi.SaveAsync(principal, key, request, ifMatch, cancellationToken), principal);
        }).WithName("SaveSetting").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        // DELETE is reset to default.
        settings.MapDelete(SettingsRoutes.One, async (string key, [FromQuery] bool? confirm, [FromHeader(Name = SettingsRoutes.IfMatchHeader)] string? ifMatch, HttpContext http, PrincipalReader reader, SettingsApi settingsApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await settingsApi.ResetAsync(principal, key, ifMatch, confirm ?? false, cancellationToken), principal);
        }).WithName("ResetSetting").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        return api;
    }

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(Result<T> result, NashaPrincipal principal) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(ApiProblems.ToProblemDetails(result.Error, principal.IsAuthenticated));
}
