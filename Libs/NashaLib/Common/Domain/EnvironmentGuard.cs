/*
 * Module Name
 *
 *      EnvironmentGuard.cs
 *
 * Abstract
 *
 *      Decides whether NashaWeb may start against the configured environment
 *      (design rule 2).
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Common;

public static class EnvironmentGuard
{
    // Fail closed: only an explicit Local or Test passes; missing, unknown and
    // Prod are refused.
    public static Result<NashaEnvironment> CheckLocalHost(
        string? configuredEnvironment
    )
    {
        if (string.IsNullOrWhiteSpace(configuredEnvironment))
        {
            return Error.Validation(
                $"{NashaOptions.EnvironmentKey} is not set. NashaWeb runs only with Local or Test data."
            );
        }

        if (
            !NashaEnvironments.TryParse(
                configuredEnvironment,
                out NashaEnvironment environment
            )
        )
        {
            return Error.Validation(
                $"{NashaOptions.EnvironmentKey} is '{configuredEnvironment}', which is not an environment. Use Local or Test."
            );
        }

        return environment switch
        {
            NashaEnvironment.Local or NashaEnvironment.Test => environment,
            _ => Error.Forbidden(
                $"{NashaOptions.EnvironmentKey} is '{environment}'. NashaWeb must never run against production data."
            ),
        };
    }
}
