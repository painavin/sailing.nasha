/*
 * Module Name
 *
 *      McpServices.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 1
 *
 * Abstract
 *
 *      Registers the connector for a host: options, token validation, the
 *      tools. A host that maps the SDK's own endpoint adds the HTTP transport
 *      to the returned builder.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace NashaApi.Mcp;

public static class McpServices
{
    public static IMcpServerBuilder AddNashaMcp(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<McpOptions>()
            .Bind(configuration.GetSection(McpOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<McpOptions>,
                McpOptionsValidator
            >()
        );
        services.TryAddSingleton(provider =>
            CreateMetadata(
                provider.GetRequiredService<IOptions<McpOptions>>().Value
            )
        );
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<McpTokenValidator>();
        services.AddSingleton<McpHttpHandler>();
        return services
            .AddMcpServer()
            .WithTools<McpDataTools>()
            .WithTools<McpPostTools>()
            .WithTools<McpWhoAmITool>()
            .WithTools<McpSiteTools>()
            .WithTools<McpReadingsTools>()
            .WithTools<McpTrackingTools>()
            .WithTools<McpLogbookTools>()
            .WithTools<McpInventoryTools>()
            .WithTools<McpVisitTools>()
            .WithTools<McpSettingsTools>()
            .WithTools<McpAlertTools>()
            .WithTools<McpPeopleTools>()
            .WithTools<McpAuditTools>()
            .WithTools<McpLogbookWriteTools>()
            .WithTools<McpInventoryWriteTools>()
            .WithTools<McpAttachmentWriteTools>()
            .WithTools<McpReadingsWriteTools>()
            .WithTools<McpTrackingWriteTools>()
            .WithRequestFilters(filters =>
                filters
                    .AddListToolsFilter(McpToolGate.ListFilter())
                    .AddCallToolFilter(McpToolGate.CallFilter())
            );
    }

    // Caches Entra's signing keys and refreshes them on an unknown key ID.
    private static McpMetadata CreateMetadata(McpOptions options) =>
        new(
            options.IsConfigured
                ? new ConfigurationManager<OpenIdConnectConfiguration>(
                    options.MetadataAddress,
                    new OpenIdConnectConfigurationRetriever(),
                    new HttpDocumentRetriever { RequireHttps = true }
                )
                // Never read: the validator refuses before fetching keys when
                // no tenant is configured.
                : new StaticConfigurationManager<OpenIdConnectConfiguration>(
                    new OpenIdConnectConfiguration()
                )
        );
}
