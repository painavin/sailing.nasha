/*
 * Module Name
 *
 *      McpEndpoint.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 1
 *
 * Abstract
 *
 *      /api/mcp and its protected resource metadata on the Functions host;
 *      the work is in NashaApi's McpHttpHandler.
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
using NashaApi.Mcp;

namespace NashaFn.Apis.Http.Mcp;

public sealed class McpEndpoint(McpHttpHandler handler)
{
    // Anonymous to the Functions runtime: the connector's Entra token,
    // checked in McpHttpHandler, is the credential.
    [Function(nameof(McpEndpoint))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            "get",
            "delete",
            Route = McpHttpHandler.Route
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        await handler.HandleAsync(request.HttpContext, cancellationToken);
        return new EmptyResult();
    }

    [Function(nameof(McpResourceMetadata))]
    public IActionResult McpResourceMetadata(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = McpHttpHandler.MetadataRoute
        )]
            HttpRequest request
    ) => new OkObjectResult(handler.ResourceMetadata(request));
}
