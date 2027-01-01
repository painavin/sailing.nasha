/*
 * Module Name
 *
 *      McpHttpHandler.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 1
 *
 * Abstract
 *
 *      Serves MCP over stateless streamable HTTP for an HTTP trigger (one
 *      McpServer per request), checks the bearer token, answers 401 with the
 *      protected resource metadata pointer, and builds that document.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaLib.Common;

namespace NashaApi.Mcp;

public sealed partial class McpHttpHandler(
    McpTokenValidator validator,
    IOptions<McpOptions> options,
    IOptions<McpServerOptions> serverOptions,
    ILoggerFactory loggerFactory,
    IServiceProvider services
)
{
    // Both hosts serve these under /api (NashaFn's route prefix).
    public const string Route = "mcp";
    public const string MetadataRoute = "mcp/resource-metadata";

    // RFC 9728 standard addresses, outside /api: NashaWeb maps them and
    // Static Web Apps rewrites them to MetadataRoute.
    public const string WellKnownPath = "/.well-known/oauth-protected-resource";
    public const string WellKnownResourcePath = WellKnownPath + "/api/mcp";

    private const int MaxBodyBytes = 256 * 1024;

    private readonly ILogger _logger =
        loggerFactory.CreateLogger<McpHttpHandler>();

    // Checks the token. On a refusal it has already written the 401 and
    // returns null; on success the caller may serve the request as that user.
    public async Task<ClaimsPrincipal?> AuthenticateAsync(
        HttpContext http,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(http);

        // Fail loudly: with no tenant every call is refused, and that is a
        // fault of the deployment, not of the caller.
        if (!validator.IsConfigured)
        {
            LogNotConfigured(_logger, McpOptions.SectionName);
        }

        Result<ClaimsPrincipal> result = await validator
            .ValidateAsync(
                http.Request.Headers.Authorization.ToString(),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.IsSuccess)
        {
            return result.Value;
        }

        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        http.Response.Headers.WWWAuthenticate =
            $"Bearer resource_metadata=\"{BaseUrl(http.Request)}/api/{MetadataRoute}\", "
            + $"scope=\"{ResourceAddress(http.Request)}/{McpScopes.Access}\"";
        return null;
    }

    public async Task HandleAsync(
        HttpContext http,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(http);

        // A client that probes with GET or DELETE must still learn where
        // the metadata is, so the token check comes before the method check.
        ClaimsPrincipal? user = await AuthenticateAsync(http, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return;
        }

        // Stateless: no session to delete and no stream to open.
        if (!HttpMethods.IsPost(http.Request.Method))
        {
            http.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            http.Response.Headers.Allow = HttpMethods.Post;
            return;
        }

        http.User = user;
        if (http.Request.ContentLength > MaxBodyBytes)
        {
            http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        JsonRpcMessage? message = await ReadAsync(
                http.Request,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (message is null)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        message.Context = new JsonRpcMessageContext { User = user };
        await using StreamableHttpServerTransport transport = new()
        {
            Stateless = true,
        };
        await using McpServer server = McpServer.Create(
            transport,
            serverOptions.Value,
            loggerFactory,
            services
        );
        Task run = server.RunAsync(cancellationToken);

        http.Response.ContentType = "text/event-stream";
        await transport
            .HandlePostRequestAsync(
                message,
                http.Response.Body,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // The RFC 9728 document a client reads after the 401.
    public ProtectedResourceDocument ResourceMetadata(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        McpOptions mcp = options.Value;
        string resource = ResourceAddress(request);
        string scopePrefix = resource + "/";
        return new ProtectedResourceDocument(
            resource,
            [mcp.AuthorizationServer],
            [scopePrefix + McpScopes.Access],
            ["header"]
        );
    }

    // The server's canonical address: also its Application ID URI in Entra.
    private string ResourceAddress(HttpRequest request) =>
        $"{BaseUrl(request)}/api/{Route}";

    // Behind the Static Web Apps proxy the request carries the backend host,
    // so the configured public origin wins; empty only when all is refused.
    private string BaseUrl(HttpRequest request) =>
        string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl)
            ? $"{request.Scheme}://{request.Host}"
            : options.Value.PublicBaseUrl;

    private static async Task<JsonRpcMessage?> ReadAsync(
        HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        // Chunked bodies have no length to check, so read one byte past the
        // limit.
        using MemoryStream body = new();
        byte[] buffer = new byte[8192];
        int read;
        while (
            (
                read = await request
                    .Body.ReadAsync(buffer, cancellationToken)
                    .ConfigureAwait(false)
            ) > 0
        )
        {
            await body.WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
            if (body.Length > MaxBodyBytes)
            {
                return null;
            }
        }

        body.Position = 0;
        try
        {
            return await JsonSerializer
                .DeserializeAsync(
                    body,
                    McpJsonUtilities.DefaultOptions.GetTypeInfo<JsonRpcMessage>(),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "{Section} has no tenant: every connector call is refused."
    )]
    private static partial void LogNotConfigured(
        ILogger logger,
        string section
    );
}

public sealed record ProtectedResourceDocument(
    [property: System.Text.Json.Serialization.JsonPropertyName("resource")]
        string Resource,
    [property: System.Text.Json.Serialization.JsonPropertyName(
        "authorization_servers"
    )]
        string[] AuthorizationServers,
    [property: System.Text.Json.Serialization.JsonPropertyName(
        "scopes_supported"
    )]
        string[] ScopesSupported,
    [property: System.Text.Json.Serialization.JsonPropertyName(
        "bearer_methods_supported"
    )]
        string[] BearerMethodsSupported
);
