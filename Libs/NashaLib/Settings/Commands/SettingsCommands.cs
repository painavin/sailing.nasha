/*
 * Module Name
 *
 *      SettingsCommands.cs
 *
 *      The "settings" verbs: list, get, set and reset the owner's settings. Reads are free; set and reset are a dry run
 *      unless --apply, and on Prod they pass the production guard like every writing verb. The audit actor is "nashaapp".
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Settings;

internal static class SettingsCommands
{
    public const string Name = "settings";

    public const string Actor = "nashaapp";

    // The CLI acts as the owner: the production guard has already checked the owner's own sign-in on Prod.
    public static readonly IReadOnlySet<Role> OwnerRoles = new HashSet<Role> { Role.Owner };

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var key = new Argument<string>("key") { Description = "The setting key, such as Nasha:Public:DelayHours." };
        var value = new Argument<string>("value") { Description = "The new value; JSON for lists and numbers, plain text for text." };
        var apply = new Option<bool>("--apply") { Description = "Save it. Without it nothing is written." };
        var confirm = new Option<bool>("--confirm") { Description = "Confirm a change that needs it (alarm settings; removing or shrinking a privacy zone)." };
        var category = new Option<string?>("--category") { Description = "Only this category slug: general, public, map, projects, media, people, alerts, advanced, about." };

        var list = new Command("list", "List the settings with their values.") { category };
        cli.SetVerbAction<SettingsCommand>(list, (command, parse, token) => command.ListAsync(parse.GetValue(category), token));

        var get = new Command("get", "Show one setting.") { key };
        cli.SetVerbAction<SettingsCommand>(get, (command, parse, token) => command.GetAsync(parse.GetValue(key)!, token));

        var set = new Command("set", "Change a setting (dry run unless --apply).") { key, value, apply, confirm };
        cli.SetVerbAction<SettingsCommand>(
            set,
            (command, parse, token) => command.SetAsync(parse.GetValue(key)!, parse.GetValue(value)!, parse.GetValue(apply), parse.GetValue(confirm), token),
            writes: parse => parse.GetValue(apply));

        var reset = new Command("reset", "Reset a setting to its default (dry run unless --apply).") { key, apply, confirm };
        cli.SetVerbAction<SettingsCommand>(
            reset,
            (command, parse, token) => command.ResetAsync(parse.GetValue(key)!, parse.GetValue(apply), parse.GetValue(confirm), token),
            writes: parse => parse.GetValue(apply));

        return new Command(Name, "The owner's settings (decision #88).") { list, get, set, reset };
    }
}

internal sealed class SettingsCommand(SettingsService service, INashaConsole console)
{
    public async Task<Result> ListAsync(string? category, CancellationToken cancellationToken)
    {
        var listed = await service.ListAsync(SettingsCommands.OwnerRoles, cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        foreach (var state in listed.Value.Where(state => category is null || state.Definition.Area == category))
        {
            await console.Out.WriteLineAsync(Line(state));
        }

        return Result.Success();
    }

    public async Task<Result> GetAsync(string key, CancellationToken cancellationToken)
    {
        var got = await service.GetAsync(SettingsCommands.OwnerRoles, key, cancellationToken);
        if (got.IsFailure)
        {
            return got.Error;
        }

        await console.Out.WriteLineAsync(Line(got.Value));
        await console.Out.WriteLineAsync($"  etag {got.Value.ETag}");
        return Result.Success();
    }

    public async Task<Result> SetAsync(string key, string text, bool apply, bool confirm, CancellationToken cancellationToken)
    {
        if (!SettingsCatalog.TryGet(key, out var definition))
        {
            return Error.NotFound("There is no such setting.");
        }

        var parsed = Parse(definition, text);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        var checkedValue = await service.ValidateAsync(SettingsCommands.OwnerRoles, key, parsed.Value, cancellationToken);
        if (checkedValue.IsFailure)
        {
            return checkedValue.Error;
        }

        if (!apply)
        {
            await console.Out.WriteLineAsync($"Dry run: {key} would be set. Add --apply to save it.");
            return Result.Success();
        }

        var current = await service.GetAsync(SettingsCommands.OwnerRoles, key, cancellationToken);
        if (current.IsFailure)
        {
            return current.Error;
        }

        var saved = await service.SaveAsync(Edit(key, current.Value.ETag, confirm), parsed.Value, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await console.Out.WriteLineAsync($"Applied: {key} saved.");
        return Result.Success();
    }

    public async Task<Result> ResetAsync(string key, bool apply, bool confirm, CancellationToken cancellationToken)
    {
        var current = await service.GetAsync(SettingsCommands.OwnerRoles, key, cancellationToken);
        if (current.IsFailure)
        {
            return current.Error;
        }

        if (!apply)
        {
            await console.Out.WriteLineAsync($"Dry run: {key} would go back to its default. Add --apply to do it.");
            return Result.Success();
        }

        var reset = await service.ResetAsync(Edit(key, current.Value.ETag, confirm), cancellationToken);
        if (reset.IsFailure)
        {
            return reset.Error;
        }

        await console.Out.WriteLineAsync($"Applied: {key} is back to its default.");
        return Result.Success();
    }

    private static SettingsEdit Edit(string key, string etag, bool confirm) =>
        new(SettingsCommands.Actor, SettingsCommands.OwnerRoles, key, etag) { Confirm = confirm };

    // Sensitive values (zones, recipients) are shown as a count, so a terminal log never holds a coordinate or an address.
    private static string Line(SettingState state)
    {
        var definition = state.Definition;
        var shown = definition.Sensitive && state.Value is JsonArray array
            ? $"{array.Count} entries (hidden)"
            : state.Value?.ToJsonString() ?? string.Empty;
        var flags = string.Join(' ', new[] { state.IsDefault ? "default" : "set", definition.Wired ? null : "coming-soon", definition.Provisional ? "provisional" : null }.Where(flag => flag is not null));
        return $"{definition.Key} = {shown} [{flags}]";
    }

    private static Result<JsonNode?> Parse(SettingDefinition definition, string text)
    {
        if (definition.Type is SettingType.Text or SettingType.Choice or SettingType.Instant)
        {
            return Result.Success<JsonNode?>(JsonValue.Create(text));
        }

        try
        {
            return Result.Success(JsonNode.Parse(text));
        }
        catch (System.Text.Json.JsonException)
        {
            return Error.Validation($"\"{text}\" isn't a valid value for \"{definition.Label}\".");
        }
    }
}
