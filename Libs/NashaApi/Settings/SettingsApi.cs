/*
 * Module Name
 *
 *      SettingsApi.cs
 *
 *      The owner's settings API: the catalog with effective values, one
 *      setting, a save, a reset and the recent changes. Owner only on the
 *      server for every call; the response is never cached.
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/common/time-and-dates.md section 3
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaApi.Apis;

public static class SettingsRoutes
{
    public const string List = "settings";

    public const string Changes = "settings/changes";

    // Query: role, q, take, after.
    public const string People = "settings/people";

    public const string One = "settings/{key}";

    public const string IfMatchHeader = "If-Match";
}

public sealed record SettingCategoryView(
    string Id,
    string Label,
    string Group,
    string Blurb
);

// Everything the page needs to draw a row: the catalog fields plus the
// effective value and its ETag. The catalog's developer-only reference field
// (requirement ids, decision numbers) is deliberately not here: nothing the
// page can show carries one.
public sealed record SettingView(
    string Key,
    string Category,
    string Section,
    string Label,
    string Help,
    string Type,
    string Kind,
    JsonNode? Value,
    JsonNode? Default,
    bool IsDefault,
    string ETag,
    decimal? Min,
    decimal? Max,
    string? Unit,
    IReadOnlyList<string>? Choices,
    int MaxLength,
    bool AllowEmpty,
    int MaxItems,
    string ListShape,
    bool Wired,
    bool Sensitive,
    bool Provisional,
    bool Publishes,
    string Confirmation,
    IReadOnlyList<string> Keywords
)
{
    // A plain line under the row for a run-time file choice: nothing to pick,
    // nothing chosen, or the choice is gone.
    public SettingNoticeView? Notice { get; init; }

    // Keys of the settings the page shows inside this row (for example the map
    // switches under a file choice), not as rows of their own.
    public IReadOnlyList<string> Companions { get; init; } = [];

    // For a companion: the short word the page draws beside its switch inside
    // the parent's row.
    public string? CompanionLabel { get; init; }
}

public sealed record SettingNoticeView(string Text, bool Warning, bool Locked);

public sealed record SettingsResponse(
    IReadOnlyList<SettingCategoryView> Categories,
    IReadOnlyList<SettingView> Settings
);

public sealed record SettingChangeView(
    string Key,
    string Label,
    DateTimeOffset At,
    string Kind,
    string Summary
);

public sealed record SettingChangesResponse(
    IReadOnlyList<SettingChangeView> Changes
);

// Confirm: sent as true by the page after it asked, for the settings that need
// it (alarms; removing or shrinking a zone).
public sealed record SaveSettingRequest(JsonNode? Value, bool Confirm = false);

public sealed class SettingsApi(
    SettingsService service,
    RoleGuard roleGuard,
    IPeopleDirectory people,
    ServiceIdentity identity,
    Microsoft.Extensions.Options.IOptions<NashaOptions> nasha,
    AlertRecipientsCheck? recipientsCheck = null
)
{
    // Hosts refuse a larger body unread: a zone list is at most 50 small
    // objects.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the settings calls accept",
        "bytes"
    )]
    public const int MaxRequestBytes = 32 * 1024;

    private static readonly Dictionary<SettingCategory, string> _blurbs = new()
    {
        [SettingCategory.General] = "Name, time zone and the Season card text",
        [SettingCategory.PublicAndPrivacy] = "What the public sees, and when",
        [SettingCategory.MapAndTracking] = "Basemap, tracks and lifetime stats",
        [SettingCategory.Projects] = "Categories, assignees and list sizes",
        [SettingCategory.Media] = "Photo and PDF links and limits",
        [SettingCategory.PeopleAndAccess] = "Roles, sign-up and invitations",
        [SettingCategory.AlertsAndDevices] =
            "Alarm recipients, thresholds and boat devices",
        [SettingCategory.Advanced] = "Token lifetimes and every other limit",
        [SettingCategory.About] =
            "Version, environment and how the system is set up",
    };

    // The role check every operation starts with, so a host can run it before
    // reading a body (never a body from a stranger).
    public Result<IReadOnlySet<Role>> CheckAccess(
        NashaPrincipal principal,
        bool edit
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        // Editors may read the rows marked for them (the role list, security
        // section 1); the service filters every other row to Owner only.
        return roleGuard.RequireRole(
            principal,
            edit ? AreaRules.EditRole(Area.Admin) : Role.Editor
        );
    }

    public async Task<Result<SettingsResponse>> ListAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<IReadOnlyList<SettingState>> listed = await service.ListAsync(
            access.Value,
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        List<SettingView> views = new(listed.Value.Count);
        foreach (SettingState state in listed.Value)
        {
            views.Add(await ViewAsync(state, cancellationToken));
        }

        List<SettingCategoryView> categories = Enum.GetValues<SettingCategory>()
            .Where(category =>
                views.Any(view => view.Category == category.ToSlug())
            )
            .Select(category => new SettingCategoryView(
                category.ToSlug(),
                category.Label(),
                category.Group(),
                _blurbs[category]
            ))
            .ToList();
        return new SettingsResponse(categories, views);
    }

    public async Task<Result<SettingView>> GetAsync(
        NashaPrincipal principal,
        string key,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<SettingState> got = await service.GetAsync(
            access.Value,
            key,
            cancellationToken
        );
        return got.IsFailure
            ? got.Error
            : await ViewAsync(got.Value, cancellationToken);
    }

    public async Task<Result<SettingView>> SaveAsync(
        NashaPrincipal principal,
        string key,
        SaveSettingRequest? request,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request is null)
        {
            return Error.Validation("The request needs a JSON body.");
        }

        // Only people who may be alerted and have subscribed can be added to
        // the alert list.
        if (key == SettingKeys.AlertRecipients && recipientsCheck is not null)
        {
            List<string> proposed = request.Value is JsonArray ids
                ?
                [
                    .. ids.OfType<JsonValue>()
                        .Select(id =>
                            id.TryGetValue(out string? text)
                                ? text
                                : string.Empty
                        ),
                ]
                : [];
            Error? refused = await recipientsCheck.CheckAsync(
                proposed,
                cancellationToken
            );
            if (refused is not null)
            {
                return refused;
            }
        }

        SettingsEdit edit = new(Actor(principal), access.Value, key, ifMatch)
        {
            Confirm = request.Confirm,
        };
        return await ToViewAsync(
            await service.SaveAsync(edit, request.Value, cancellationToken),
            cancellationToken
        );
    }

    public async Task<Result<SettingView>> ResetAsync(
        NashaPrincipal principal,
        string key,
        string? ifMatch,
        bool confirm,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        SettingsEdit edit = new(Actor(principal), access.Value, key, ifMatch)
        {
            Confirm = confirm,
        };
        return await ToViewAsync(
            await service.ResetAsync(edit, cancellationToken),
            cancellationToken
        );
    }

    public async Task<Result<SettingChangesResponse>> ChangesAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<IReadOnlyList<SettingChange>> changes =
            await service.ChangesAsync(access.Value, cancellationToken);
        return changes.IsFailure
            ? changes.Error
            : new SettingChangesResponse([
                .. changes.Value.Select(change => new SettingChangeView(
                    change.Key,
                    change.Label,
                    change.At,
                    change.Kind,
                    change.Summary
                )),
            ]);
    }

    // The role check runs before any query text is read, and every parameter
    // arrives as text so a bad number can't answer first.
    public async Task<Result<PeopleList>> PeopleAsync(
        NashaPrincipal principal,
        string? role,
        string? search,
        string? take,
        string? after,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        PeopleQuery query = new() { Search = search, After = after };
        if (!string.IsNullOrEmpty(role))
        {
            if (!PeopleListings.TryParseGroup(role, out Role group))
            {
                return Error.Validation(
                    "role",
                    "role must be owner, editor, crew, lookout or guest."
                );
            }

            query = query with { Role = group };
        }

        if (!string.IsNullOrEmpty(take))
        {
            if (
                !int.TryParse(
                    take,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int count
                )
            )
            {
                return Error.Validation(
                    "take",
                    $"take must be a whole number from 1 to {PeopleListings.MaxTake}."
                );
            }

            query = query with { Take = count };
        }

        return PeopleListings.Build(
            await people.ListAsync(cancellationToken),
            query
        );
    }

    private static string Actor(NashaPrincipal principal) =>
        principal.User?.Value
        ?? throw new InvalidOperationException(
            "A settings write reached the service without a signed-in actor."
        );

    // A stale ETag answers 412 with what is stored now, for "Reload their
    // version" (the Conflict error carries it).
    private async Task<Result<SettingView>> ToViewAsync(
        Result<SettingState> result,
        CancellationToken cancellationToken
    )
    {
        if (result.IsSuccess)
        {
            return await ViewAsync(result.Value, cancellationToken);
        }

        return
            result.Error.Kind == ErrorKind.Conflict
            && result.Error.Details is SettingState current
            ? result.Error with
            {
                Details = await ViewAsync(current, cancellationToken),
            }
            : result.Error;
    }

    private async Task<SettingView> ViewAsync(
        SettingState state,
        CancellationToken cancellationToken
    )
    {
        SettingDefinition definition = state.Definition;
        IReadOnlyList<string>? choices =
            definition.Type == SettingType.Choice
                ? await service.ChoicesAsync(definition, cancellationToken)
                : null;
        JsonNode? value = state.Value;
        SettingNotice? notice = choices is null
            ? null
            : await service.NoticeAsync(
                definition,
                value,
                choices,
                cancellationToken
            );
        if (definition.Category == SettingCategory.About)
        {
            value = AboutFact(definition.Key) is { } fact
                ? JsonValue.Create(fact)
                : value;
        }

        if (definition.Key == SettingKeys.PeopleRoleList)
        {
            // From the sign-in records: the counts and the first page of each
            // working role, names only. people section 5: the role gate has
            // run.
            PeopleList first = PeopleListings
                .Build(
                    await people.ListAsync(cancellationToken),
                    new PeopleQuery()
                )
                .Value;
            value = JsonSerializer.SerializeToNode(
                first,
                JsonSerializerOptions.Web
            );
        }

        return new SettingView(
            definition.Key,
            definition.Area,
            definition.Section,
            definition.Label,
            definition.Help,
            definition.Type.ToString().ToLowerInvariant(),
            // The page shows a system-written value as information, never as a
            // control.
            definition.SystemWritten
                ? SettingKind.Fact.ToString().ToLowerInvariant()
                : definition.Kind.ToString().ToLowerInvariant(),
            value,
            definition.Default?.DeepClone(),
            state.IsDefault,
            state.ETag,
            definition.Min,
            definition.Max,
            definition.Unit,
            choices,
            definition.MaxLength,
            definition.AllowEmpty,
            definition.MaxItems,
            definition.ListShape.ToString().ToLowerInvariant(),
            definition.Wired,
            definition.Sensitive,
            definition.Provisional,
            definition.Publishes,
            definition.Confirmation.ToString().ToLowerInvariant(),
            definition.Keywords
        )
        {
            Notice = notice is null
                ? null
                : new SettingNoticeView(
                    notice.Text,
                    notice.Warning,
                    notice.Locked
                ),
            Companions = definition.Companions,
            CompanionLabel = definition.CompanionLabel,
        };
    }

    private string? AboutFact(string key) =>
        key switch
        {
            "Nasha:About:Version" => identity.Version.Split('+')[0],
            "Nasha:About:Build" => identity.Version.Contains(
                '+',
                StringComparison.Ordinal
            )
                ? identity.Version.Split('+')[1][
                    ..Math.Min(7, identity.Version.Split('+')[1].Length)
                ]
                : "unknown",
            "Nasha:About:Environment" => nasha.Value.Environment.ToString(),
            _ => null,
        };
}
