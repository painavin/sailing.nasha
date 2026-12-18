/*
 * Module Name
 *
 *      EnvironmentGuardFacts.cs
 *
 * Abstract
 *
 *      NashaWeb starts only with an explicit Local or Test environment (design
 *      rule 2).
 *
 * Author
 *
 *      Navin Pai
 *
 */

using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class EnvironmentGuardFacts
{
    [Theory]
    [InlineData("Local", NashaEnvironment.Local)]
    [InlineData("local", NashaEnvironment.Local)]
    [InlineData("Test", NashaEnvironment.Test)]
    [InlineData(" TEST ", NashaEnvironment.Test)]
    public void AllowsLocalAndTest(string configured, NashaEnvironment expected)
    {
        Result<NashaEnvironment> result = EnvironmentGuard.CheckLocalHost(
            configured
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData("Prod")]
    [InlineData("prod")]
    [InlineData("PROD")]
    public void RefusesProd(string configured)
    {
        Result<NashaEnvironment> result = EnvironmentGuard.CheckLocalHost(
            configured
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void RefusesMissing(string? configured)
    {
        Result<NashaEnvironment> result = EnvironmentGuard.CheckLocalHost(
            configured
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    // Numbers would slip through Enum.TryParse; "3" is Prod.
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("0")]
    public void RefusesUnknownValues(string configured)
    {
        Result<NashaEnvironment> result = EnvironmentGuard.CheckLocalHost(
            configured
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }
}
