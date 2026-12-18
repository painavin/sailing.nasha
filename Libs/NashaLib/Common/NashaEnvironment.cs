/*
 * Module Name
 *
 *      NashaEnvironment.cs
 *
 * Abstract
 *
 *      The data environment a host or command runs against, and strict parsing
 *      of it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics.CodeAnalysis;

namespace NashaLib.Common;

// No zero member: an unset environment must fail validation, never default to
// Local.
public enum NashaEnvironment
{
    Local = 1,
    Test = 2,
    Prod = 3,
}

public static class NashaEnvironments
{
    // Names only (case-insensitive); Enum.TryParse alone would also accept "3".
    public static bool TryParse(
        [NotNullWhen(true)] string? text,
        out NashaEnvironment environment
    )
    {
        environment = default;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (
            NashaEnvironment candidate in Enum.GetValues<NashaEnvironment>()
        )
        {
            if (
                string.Equals(
                    candidate.ToString(),
                    text.Trim(),
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                environment = candidate;
                return true;
            }
        }

        return false;
    }
}
