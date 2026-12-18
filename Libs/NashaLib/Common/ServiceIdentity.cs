/*
 * Module Name
 *
 *      ServiceIdentity.cs
 *
 * Abstract
 *
 *      The running host's name, informational version and build date, as
 *      stamped by Common.targets.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace NashaLib.Common;

public sealed record ServiceIdentity(string Name, string Version)
{
    public const string BuildDateKey = "BuildDate";

    // Matches the stamp in Common.targets, which is paisa's format.
    public const string BuildDateFormat = "yyyy-MM-dd HH:mm:ss 'UTC'";

    public DateTimeOffset? BuildDate { get; init; }

    public static ServiceIdentity FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        AssemblyName assemblyName = assembly.GetName();
        string version = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? assemblyName.Version?.ToString()
            ?? "0.0.0";

        // A stamp that is present but malformed is a build bug, so ParseExact
        // throws rather than hiding it.
        string? buildDate = assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == BuildDateKey)
            ?.Value;

        return new ServiceIdentity(assemblyName.Name ?? "unknown", version)
        {
            BuildDate = buildDate is null
                ? null
                : DateTimeOffset.ParseExact(
                    buildDate,
                    BuildDateFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal
                ),
        };
    }
}
