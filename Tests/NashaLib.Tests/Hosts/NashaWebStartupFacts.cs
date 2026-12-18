/*
 * Module Name
 *
 *      NashaWebStartupFacts.cs
 *
 * Abstract
 *
 *      NashaWeb's real startup refuses production before anything is built
 *      (design rule 2).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.AspNetCore.Builder;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class NashaWebStartupFacts
{
    [Theory]
    [InlineData("--Nasha:Environment=Prod", ErrorKind.Forbidden)]
    [InlineData("--Nasha:Environment=prod", ErrorKind.Forbidden)]
    [InlineData("--Nasha:Environment=Production", ErrorKind.Validation)]
    [InlineData("--Nasha:Environment=3", ErrorKind.Validation)]
    [InlineData("--Nasha:Environment=", ErrorKind.Validation)]
    public void RefusesAnythingButLocalOrTest(
        string environmentArg,
        ErrorKind expectedKind
    )
    {
        // Command-line args override appsettings.json's Local, as an env var or
        // a deploy setting would.
        Result<WebApplication> built = NashaWeb.Program.TryBuild([
            environmentArg,
        ]);

        Assert.True(built.IsFailure);
        Assert.Equal(expectedKind, built.Error.Kind);
    }

    [Theory]
    [InlineData("--Nasha:Environment=Local")]
    [InlineData("--Nasha:Environment=Test")]
    public async System.Threading.Tasks.Task BuildsForLocalAndTest(
        string environmentArg
    )
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild([
            environmentArg,
        ]);

        Assert.True(built.IsSuccess);
        await built.Value.DisposeAsync();
    }
}
