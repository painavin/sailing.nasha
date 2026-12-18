/*
 * Module Name
 *
 *      NashaOptions.cs
 *
 * Abstract
 *
 *      The "Nasha" configuration section shared by every host, and its startup
 *      validation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class NashaOptions
{
    public const string SectionName = "Nasha";

    public const string EnvironmentKey =
        SectionName + ":" + nameof(Environment);

    // Required: must be set explicitly in every host's configuration.
    public NashaEnvironment Environment { get; set; }

    // NashaWeb only: the built site folder; relative paths resolve from the
    // NashaWeb project folder.
    public string? SiteRoot { get; set; }
}

public sealed class NashaOptionsValidator : IValidateOptions<NashaOptions>
{
    public ValidateOptionsResult Validate(string? name, NashaOptions options)
    {
        if (!Enum.IsDefined(options.Environment))
        {
            return ValidateOptionsResult.Fail(
                $"{NashaOptions.EnvironmentKey} must be one of {string.Join(", ", Enum.GetNames<NashaEnvironment>())}."
            );
        }

        return ValidateOptionsResult.Success;
    }
}
