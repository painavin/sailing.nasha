/*
 * Module Name
 *
 *      FixedLimits.cs
 *
 * Abstract
 *
 *      Constants fixed in the code that behave like limits but are not
 *      settings. A constant carries [FixedLimit] and the settings reference
 *      lists it with its value read from the code, so the list cannot drift.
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

namespace NashaLib.Settings;

public enum FixedLimitArea
{
    Privacy,
    Processing,
    Requests,
    Time,
    Logbook,
    Retries,
    Audit,
    CommandLine,
}

[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public sealed class FixedLimitAttribute(
    FixedLimitArea area,
    string meaning,
    string? unit = null
) : Attribute
{
    public FixedLimitArea Area { get; } = area;

    public string Meaning { get; } = meaning;

    public string? Unit { get; } = unit;
}

public sealed record FixedLimitRow(
    FixedLimitArea Area,
    string Name,
    string Value,
    string Meaning
);

public static class FixedLimits
{
    // The assemblies that hold constants: the library and the API library (a
    // test or the CLI must reference both).
    public static IReadOnlyList<Assembly> DefaultAssemblies() =>
        [typeof(FixedLimits).Assembly, Assembly.Load("NashaApi")];

    public static string Label(this FixedLimitArea area) =>
        area switch
        {
            FixedLimitArea.Privacy => "Privacy and public output",
            FixedLimitArea.Processing => "Position data and processing",
            FixedLimitArea.Requests => "Requests, caches and page sizes",
            FixedLimitArea.Time => "Clocks and lifetimes",
            FixedLimitArea.Logbook => "Logbook text and size limits",
            FixedLimitArea.Retries => "Timeouts and retries",
            FixedLimitArea.Audit => "Audit log",
            FixedLimitArea.CommandLine => "Command line only",
            _ => throw new ArgumentOutOfRangeException(
                nameof(area),
                area,
                null
            ),
        };

    public static IReadOnlyList<FixedLimitRow> Discover(
        IEnumerable<Assembly> assemblies
    )
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        const BindingFlags all =
            BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly;
        List<FixedLimitRow> rows = new();
        foreach (Assembly assembly in assemblies)
        {
            foreach (Type type in assembly.GetTypes())
            {
                foreach (FieldInfo field in type.GetFields(all))
                {
                    FixedLimitAttribute? limit =
                        field.GetCustomAttribute<FixedLimitAttribute>();
                    if (limit is null)
                    {
                        continue;
                    }

                    object? value = field.IsLiteral
                        ? field.GetRawConstantValue()
                        : field.GetValue(null);
                    rows.Add(
                        new FixedLimitRow(
                            limit.Area,
                            $"{type.Name}.{field.Name}",
                            Format(value, limit.Unit),
                            limit.Meaning
                        )
                    );
                }
            }
        }

        return
        [
            .. rows.OrderBy(row => row.Area)
                .ThenBy(row => row.Name, StringComparer.Ordinal),
        ];
    }

    internal static string Format(object? value, string? unit)
    {
        string text = value switch
        {
            TimeSpan span => Duration(span),
            IFormattable number => number.ToString(
                null,
                CultureInfo.InvariantCulture
            ),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture)
                ?? string.Empty,
        };
        return unit is null || value is TimeSpan ? text : $"{text} {unit}";
    }

    private static string Duration(TimeSpan span)
    {
        if (span.TotalDays >= 1 && span.TotalDays == Math.Floor(span.TotalDays))
        {
            return $"{span.TotalDays:0} day"
                + (span.TotalDays == 1 ? string.Empty : "s");
        }

        if (
            span.TotalHours >= 1
            && span.TotalHours == Math.Floor(span.TotalHours)
        )
        {
            return $"{span.TotalHours:0} hour"
                + (span.TotalHours == 1 ? string.Empty : "s");
        }

        if (
            span.TotalMinutes >= 1
            && span.TotalMinutes == Math.Floor(span.TotalMinutes)
        )
        {
            return $"{span.TotalMinutes:0} minute"
                + (span.TotalMinutes == 1 ? string.Empty : "s");
        }

        return $"{span.TotalSeconds:0.###} seconds";
    }
}
