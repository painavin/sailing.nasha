/*
 * Module Name
 *
 *      CreateProject.cs
 *
 * Abstract
 *
 *      POST /api/vessels/{vesselId}/projects on the Functions host;
 *      LogbookApi does the work and the role checks.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

using NashaApi.Apis;
using NashaApi.Helpers;


namespace NashaFn.Apis.Http;

public sealed class CreateProject(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(CreateProject))]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = LogbookRoutes.Projects)] HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken)
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        var principal = reader.Read(request);
        var access = logbookApi.CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        var read = await LogbookHttp.ReadBodyAsync<ProjectRequest>(request, principal, cancellationToken);
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        var command = new CreateProjectCommand(vesselId, body);
        return LogbookHttp.ToHttp(await logbookApi.CreateProjectAsync(principal, command, cancellationToken), principal);
    }
}
