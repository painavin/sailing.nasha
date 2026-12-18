/*
 * Module Name
 *
 *      SettingsCommands.cs
 *
 *      The "settings" verbs: list, get, set and reset the owner's settings, and
 *      export or import them as a file (SettingsFileCommands). Reads are free;
 *      set and reset are a dry run unless --apply, and on Prod they pass the
 *      production guard like every writing verb. A dry run prints the setting's
 *      ETag; --apply needs it back as --if-match, so the CLI checks it exactly
 *      as the API does. The audit actor is the owner's object id on Prod and
 *      "local:<user>" elsewhere. A list value (a zone) comes from --file, so it
 *      never lands in shell history, and a bad value is never echoed.
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Settings;

internal static class SettingsCommands
{
    public const string Name = "settings";

    // The CLI acts as the owner: the production guard has already checked the
    // owner's own sign-in on Prod.
    public static readonly IReadOnlySet<Role> OwnerRoles = new HashSet<Role>
    {
        Role.Owner,
    };

    // Far above a zone list (50 small objects); a larger file is refused
    // unread.
    [FixedLimit(
        FixedLimitArea.CommandLine,
        "Largest zones file the settings command reads; a larger one is refused unread",
        "bytes"
    )]
    public const int MaxFileBytes = 64 * 1024;

    // Prod: the owner's object id the guard just checked. Elsewhere: the person
    // at the keyboard, marked local.
    public static string ActorFor(
        NashaOptions nasha,
        ProductionGuardOptions guard
    ) =>
        nasha.Environment == NashaEnvironment.Prod
            ? guard.OwnerObjectId?.Trim() is { Length: > 0 } owner
                ? owner
                : throw new InvalidOperationException(
                    "A production settings change needs the owner's object id."
                )
            : $"local:{Environment.UserName}";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Argument<string> key = new("key")
        {
            Description = "The setting key, such as Nasha:Public:DelayMinutes.",
        };
        Argument<string?> value = new("value")
        {
            Description =
                "The new value: JSON for numbers, plain text for text. For a list use --file.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        Option<FileInfo?> file = new("--file")
        {
            Description =
                "Read the value (JSON) from this file, for lists such as privacy zones; keeps coordinates out of shell history.",
        };
        Option<bool> apply = new("--apply")
        {
            Description = "Save it. Without it nothing is written.",
        };
        Option<string?> ifMatch = new("--if-match")
        {
            Description =
                "The etag the dry run printed; --apply needs it, so a change made meanwhile is refused.",
        };
        Option<string?> category = new("--category")
        {
            Description =
                "Only this category slug: general, public, map, projects, media, people, alerts, advanced, about.",
        };

        Command list = new("list", "List the settings with their values.")
        {
            category,
        };
        cli.SetVerbAction<SettingsCommand>(list, (command, parse, token) =>
            command.ListAsync(parse.GetValue(category), token)
        );

        Command get = new("get", "Show one setting and its etag.") { key };
        cli.SetVerbAction<SettingsCommand>(get, (command, parse, token) =>
            command.GetAsync(parse.GetValue(key)!, token)
        );

        Command set = new("set", "Change a setting (dry run unless --apply).")
        {
            key,
            value,
            file,
            apply,
            ifMatch,
        };
        cli.SetVerbAction<SettingsCommand>(
            set,
            (command, parse, token) =>
                command.SetAsync(
                    parse.GetValue(key)!,
                    parse.GetValue(value),
                    parse.GetValue(file),
                    parse.GetValue(apply),
                    parse.GetValue(ifMatch),
                    token
                ),
            writes: parse => parse.GetValue(apply)
        );

        Command reset = new(
            "reset",
            "Reset a setting to its default (dry run unless --apply)."
        )
        {
            key,
            apply,
            ifMatch,
        };
        cli.SetVerbAction<SettingsCommand>(
            reset,
            (command, parse, token) =>
                command.ResetAsync(
                    parse.GetValue(key)!,
                    parse.GetValue(apply),
                    parse.GetValue(ifMatch),
                    token
                ),
            writes: parse => parse.GetValue(apply)
        );

        return new Command(Name, "The owner's settings.")
        {
            list,
            get,
            set,
            reset,
            SettingsFileCommands.BuildExport(cli),
            SettingsFileCommands.BuildImport(cli),
            SettingsDocsCommands.Build(cli),
        };
    }
}

internal sealed class SettingsCommand(
    SettingsService service,
    INashaConsole console,
    IOptions<NashaOptions> nasha,
    IOptions<ProductionGuardOptions> guard
)
{
    public async Task<Result> ListAsync(
        string? category,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<SettingState>> listed = await service.ListAsync(
            SettingsCommands.OwnerRoles,
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        foreach (
            SettingState? state in listed.Value.Where(state =>
                category is null || state.Definition.Area == category
            )
        )
        {
            await console.Out.WriteLineAsync(Line(state));
        }

        return Result.Success();
    }

    public async Task<Result> GetAsync(
        string key,
        CancellationToken cancellationToken
    )
    {
        Result<SettingState> got = await service.GetAsync(
            SettingsCommands.OwnerRoles,
            key,
            cancellationToken
        );
        if (got.IsFailure)
        {
            return got.Error;
        }

        await console.Out.WriteLineAsync(Line(got.Value));
        await console.Out.WriteLineAsync($"  etag {got.Value.ETag}");
        return Result.Success();
    }

    public async Task<Result> SetAsync(
        string key,
        string? text,
        FileInfo? file,
        bool apply,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        if (!SettingsCatalog.TryGet(key, out SettingDefinition? definition))
        {
            return Error.NotFound("There is no such setting.");
        }

        Result<JsonNode?> parsed = await ParseAsync(
            definition,
            text,
            file,
            cancellationToken
        );
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        Result<JsonNode?> checkedValue = await service.ValidateAsync(
            SettingsCommands.OwnerRoles,
            key,
            parsed.Value,
            cancellationToken
        );
        if (checkedValue.IsFailure)
        {
            return checkedValue.Error;
        }

        Result<SettingState> current = await service.GetAsync(
            SettingsCommands.OwnerRoles,
            key,
            cancellationToken
        );
        if (current.IsFailure)
        {
            return current.Error;
        }

        if (!apply)
        {
            await console.Out.WriteLineAsync(
                $"Dry run: {key} would be set. Add --apply --if-match {current.Value.ETag} to save it."
            );
            await WriteLoosensAsync(
                definition,
                current.Value.Value,
                parsed.Value
            );
            return Result.Success();
        }

        Result<SettingState> saved = await service.SaveAsync(
            Edit(key, ifMatch),
            parsed.Value,
            cancellationToken
        );
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await console.Out.WriteLineAsync($"Applied: {key} saved.");
        return Result.Success();
    }

    public async Task<Result> ResetAsync(
        string key,
        bool apply,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        Result<SettingState> current = await service.GetAsync(
            SettingsCommands.OwnerRoles,
            key,
            cancellationToken
        );
        if (current.IsFailure)
        {
            return current.Error;
        }

        if (!apply)
        {
            await console.Out.WriteLineAsync(
                $"Dry run: {key} would go back to its default. Add --apply --if-match {current.Value.ETag} to do it."
            );
            await WriteLoosensAsync(
                current.Value.Definition,
                current.Value.Value,
                current.Value.Definition.Default
            );
            return Result.Success();
        }

        Result<SettingState> reset = await service.ResetAsync(
            Edit(key, ifMatch),
            cancellationToken
        );
        if (reset.IsFailure)
        {
            return reset.Error;
        }

        await console.Out.WriteLineAsync(
            $"Applied: {key} is back to its default."
        );
        return Result.Success();
    }

    private string Actor() =>
        SettingsCommands.ActorFor(nasha.Value, guard.Value);

    // --apply is the confirmation, so the dry run says what the change loosens;
    // no value is printed.
    private async Task WriteLoosensAsync(
        SettingDefinition definition,
        JsonNode? before,
        JsonNode? after
    )
    {
        if (SettingsService.NeedsConfirmation(definition, before, after))
        {
            await console.Out.WriteLineAsync(
                "  This change loosens an alarm or privacy setting (lowers the public delay or sets it to 0, removes or shrinks a privacy zone, or changes an alarm). --apply saves it."
            );
        }
    }

    private SettingsEdit Edit(string key, string? ifMatch) =>
        new(Actor(), SettingsCommands.OwnerRoles, key, ifMatch)
        {
            Confirm = true,
        };

    // Sensitive values (zones, recipients) are shown as a count, so a terminal
    // log never holds a coordinate or an address.
    private static string Line(SettingState state)
    {
        SettingDefinition definition = state.Definition;
        string shown =
            definition.Sensitive && state.Value is JsonArray array
                ? $"{array.Count} entries (hidden)"
            : definition.Sensitive && state.Value is not null ? "(hidden)"
            : state.Value?.ToJsonString() ?? string.Empty;
        string flags = string.Join(
            ' ',
            new[]
            {
                state.IsDefault ? "default" : "set",
                definition.Wired ? null : "coming-soon",
                definition.Provisional ? "provisional" : null,
            }.Where(flag => flag is not null)
        );
        return $"{definition.Key} = {shown} [{flags}]";
    }

    // A bad value is described, never echoed: it may be a coordinate or an
    // address.
    private static async Task<Result<JsonNode?>> ParseAsync(
        SettingDefinition definition,
        string? text,
        FileInfo? file,
        CancellationToken cancellationToken
    )
    {
        if (file is not null)
        {
            if (!file.Exists || file.Length > SettingsCommands.MaxFileBytes)
            {
                return Error.Validation(
                    $"The --file must exist and be at most {SettingsCommands.MaxFileBytes / 1024} KB."
                );
            }

            text = await File.ReadAllTextAsync(
                file.FullName,
                cancellationToken
            );
        }
        else if (definition.Type == SettingType.List)
        {
            return Error.Validation(
                $"\"{definition.Label}\" is a list: put its JSON in a file and pass --file."
            );
        }

        if (text is null)
        {
            return Error.Validation("Give a value, or --file.");
        }

        if (
            definition.Type
            is SettingType.Text
                or SettingType.Choice
                or SettingType.Instant
        )
        {
            return Result.Success<JsonNode?>(JsonValue.Create(text));
        }

        try
        {
            return Result.Success(JsonNode.Parse(text));
        }
        catch (JsonException)
        {
            return Error.Validation(
                $"That is not valid JSON for \"{definition.Label}\"."
            );
        }
    }
}
