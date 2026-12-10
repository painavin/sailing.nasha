/*
 * Module Name
 *
 *      VersionCommandFacts.cs
 *
 * Abstract
 *
 *      "NashaApp version" prints the identity, the build date and the selected environment.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Commands;

using Xunit;

namespace NashaLib.Tests;

public class VersionCommandFacts
{
    [Fact]
    public async Task PrintsVersionBuildDateAndEnvironment()
    {
        var console = new FakeConsole(isInputInteractive: false);
        var identity = new ServiceIdentity("NashaApp", "0.26.1207.1530")
        {
            // A non-UTC offset proves the line is always printed in UTC.
            BuildDate = new DateTimeOffset(2026, 12, 7, 10, 30, 5, TimeSpan.FromHours(-5)),
        };
        var command = new VersionCommand(
            identity,
            Options.Create(new NashaOptions { Environment = NashaEnvironment.Test }),
            console);

        var result = await command.RunAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        var output = console.OutWriter.ToString();
        Assert.Contains("NashaApp 0.26.1207.1530", output);
        Assert.Contains("Built: 2026-12-07 15:30:05 UTC", output);
        Assert.Contains("Environment: Test", output);
    }

    [Fact]
    public async Task SaysWhenTheBuildDateIsUnknown()
    {
        var console = new FakeConsole(isInputInteractive: false);
        var command = new VersionCommand(
            new ServiceIdentity("NashaApp", "1"),
            Options.Create(new NashaOptions { Environment = NashaEnvironment.Local }),
            console);

        await command.RunAsync(CancellationToken.None);

        Assert.Contains("Built: unknown", console.OutWriter.ToString());
    }
}
