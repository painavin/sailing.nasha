/*
 * Module Name
 *
 *      McpSettingsTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/settings/settings.md section 4
 *
 * Abstract
 *
 *      The settings read: forwards to SettingsApi as the caller, Editor and
 *      above. Sensitive rows never carry their values.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpSettingsTools(SettingsApi settingsApi)
{
    [
        McpServerTool(Name = "list_settings", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "The site's settings as JSON: the categories and each setting "
                + "(key, label, help, value, default, unit, limits). What you "
                + "may see depends on your role. Alarm and privacy-zone "
                + "settings are listed without their values. Read only: it "
                + "never changes a setting."
        )
    ]
    public Task<CallToolResult> ListSettings(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                Hidden(
                    await settingsApi.ListAsync(principal, cancellationToken)
                )
            )
        );

    // The value and default of a sensitive row are never sent.
    public static Result<SettingsResponse> Hidden(
        Result<SettingsResponse> listed
    )
    {
        if (listed.IsFailure)
        {
            return listed;
        }

        return new SettingsResponse(
            listed.Value.Categories,
            listed
                .Value.Settings.Select(setting =>
                    setting.Sensitive
                        ? setting with
                        {
                            Value = null,
                            Default = null,
                        }
                        : setting
                )
                .ToList()
        );
    }
}
