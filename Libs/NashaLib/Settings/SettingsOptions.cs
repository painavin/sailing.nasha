/*
 * Module Name
 *
 *      SettingsOptions.cs
 *
 *      Lets a wired setting replace its appsettings value without its consumer
 *      changing: stored values are laid over the bound options
 *      (IPostConfigureOptions), and a saved change re-creates them for
 *      IOptionsMonitor consumers. The same section's IValidateOptions
 *      validators also check a value before it is stored.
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
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NashaLib.Common;

namespace NashaLib.Settings;

// Checks a candidate set of stored values against the options validators of the
// section they belong to.
public interface ISettingsOptionsCheck
{
    string SectionName { get; }

    Result Check(IReadOnlyDictionary<string, JsonNode?> candidate);
}

public static class SettingsOptions
{
    // The settings of one section as configuration, so binding treats a stored
    // value exactly like an appsettings one.
    public static IConfiguration ToConfiguration(
        IReadOnlyDictionary<string, JsonNode?> stored,
        string sectionName
    )
    {
        Dictionary<string, string?> pairs = new(
            StringComparer.OrdinalIgnoreCase
        );
        foreach ((string? key, JsonNode? value) in stored)
        {
            if (
                key.StartsWith(sectionName + ":", StringComparison.Ordinal)
                && value is not null
            )
            {
                if (
                    value is JsonArray list
                    && SettingsCatalog.TryGet(
                        key,
                        out SettingDefinition? definition
                    )
                    && definition.ListShape
                        is ListShape.Strings
                            or ListShape.Toggles
                )
                {
                    FlattenNames(
                        key,
                        list,
                        definition.ListShape == ListShape.Toggles,
                        pairs
                    );
                }
                else
                {
                    Flatten(key, value, pairs);
                }
            }
        }

        return new ConfigurationBuilder().AddInMemoryCollection(pairs).Build();
    }

    public static IServiceCollection AddSettingsBackedOptions<TOptions>(
        this IServiceCollection services,
        string sectionName
    )
        where TOptions : class, new()
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IPostConfigureOptions<TOptions>>(
            provider => new SettingsPostConfigure<TOptions>(
                provider.GetRequiredService<ISettingsReader>(),
                sectionName
            )
        );
        services.AddSingleton<IOptionsChangeTokenSource<TOptions>>(
            provider => new SettingsChangeTokenSource<TOptions>(
                provider.GetRequiredService<ISettingsReader>()
            )
        );
        services.AddSingleton<ISettingsOptionsCheck>(
            provider => new SettingsOptionsCheck<TOptions>(
                sectionName,
                provider.GetService<IConfiguration>()
                    ?? new ConfigurationBuilder().Build(),
                provider.GetServices<IValidateOptions<TOptions>>().ToList()
            )
        );
        return services;
    }

    // A names list binds as plain strings (a toggle list keeps the names
    // switched on). Nothing left binds as one empty entry, so the options
    // validator can refuse it instead of an empty list quietly meaning "the
    // defaults".
    private static void FlattenNames(
        string path,
        JsonArray list,
        bool toggles,
        Dictionary<string, string?> pairs
    )
    {
        List<string> names = new();
        foreach (JsonNode? item in list)
        {
            if (!toggles && item is JsonValue plain)
            {
                names.Add(plain.ToString());
            }
            else if (
                toggles
                && item is JsonObject toggle
                && toggle["on"]?.GetValue<bool>() == true
                && toggle["name"] is { } name
            )
            {
                names.Add(name.ToString());
            }
        }

        if (names.Count == 0)
        {
            names.Add(string.Empty);
        }

        for (int nameIdx = 0; nameIdx < names.Count; nameIdx++)
        {
            pairs[$"{path}:{nameIdx.ToString(CultureInfo.InvariantCulture)}"] =
                names[nameIdx];
        }
    }

    private static void Flatten(
        string path,
        JsonNode node,
        Dictionary<string, string?> pairs
    )
    {
        switch (node)
        {
            case JsonObject obj:
                foreach ((string? name, JsonNode? child) in obj)
                {
                    if (child is not null)
                    {
                        Flatten($"{path}:{name}", child, pairs);
                    }
                }

                break;
            case JsonArray array:
                for (int itemIdx = 0; itemIdx < array.Count; itemIdx++)
                {
                    if (array[itemIdx] is { } item)
                    {
                        Flatten(
                            $"{path}:{itemIdx.ToString(CultureInfo.InvariantCulture)}",
                            item,
                            pairs
                        );
                    }
                }

                break;
            default:
                pairs[path] = node.GetValueKind() switch
                {
                    System.Text.Json.JsonValueKind.True => "true",
                    System.Text.Json.JsonValueKind.False => "false",
                    _ => node.ToString(),
                };
                break;
        }
    }

    private sealed class SettingsPostConfigure<TOptions>(
        ISettingsReader reader,
        string sectionName
    ) : IPostConfigureOptions<TOptions>
        where TOptions : class
    {
        public void PostConfigure(string? name, TOptions options)
        {
            IConfiguration overlay = ToConfiguration(
                reader.Current.Stored,
                sectionName
            );

            // A stored list replaces the appsettings list: the binder would
            // otherwise append to it, and a zone would count twice.
            foreach (
                string? key in reader.Current.Stored.Keys.Where(key =>
                    key.StartsWith(sectionName + ":", StringComparison.Ordinal)
                )
            )
            {
                PropertyInfo? property = typeof(TOptions).GetProperty(
                    key[(sectionName.Length + 1)..]
                );
                if (
                    property?.GetValue(options) is System.Collections.IList
                    {
                        IsFixedSize: false,
                        IsReadOnly: false
                    } list
                )
                {
                    list.Clear();
                }
            }

            overlay.GetSection(sectionName).Bind(options);
        }
    }

    private sealed class SettingsChangeTokenSource<TOptions>(
        ISettingsReader reader
    ) : IOptionsChangeTokenSource<TOptions>
    {
        public string Name => Options.DefaultName;

        public IChangeToken GetChangeToken() => reader.GetChangeToken();
    }

    private sealed class SettingsOptionsCheck<TOptions>(
        string sectionName,
        IConfiguration configuration,
        IReadOnlyList<IValidateOptions<TOptions>> validators
    ) : ISettingsOptionsCheck
        where TOptions : class, new()
    {
        public string SectionName => sectionName;

        public Result Check(IReadOnlyDictionary<string, JsonNode?> candidate)
        {
            TOptions options = new();
            configuration.GetSection(sectionName).Bind(options);
            ToConfiguration(candidate, sectionName)
                .GetSection(sectionName)
                .Bind(options);
            List<string> failures = validators
                .Select(validator =>
                    validator.Validate(Options.DefaultName, options)
                )
                .Where(result => result.Failed)
                .SelectMany(result => result.Failures ?? [])
                .ToList();
            return failures.Count == 0
                ? Result.Success()
                : Error.Validation(string.Join(" ", failures));
        }
    }
}
