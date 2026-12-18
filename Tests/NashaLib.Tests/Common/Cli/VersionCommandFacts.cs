/*
 * Module Name
 *
 *      VersionCommandFacts.cs
 *
 * Abstract
 *
 *      "NashaApp version" prints the identity, the build date and the selected
 *      environment.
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
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class VersionCommandFacts
{
    [Fact]
    public async Task PrintsVersionBuildDateAndEnvironment()
    {
        FakeConsole console = new(isInputInteractive: false);
        ServiceIdentity identity = new("NashaApp", "0.26.1207.1530")
        {
            // A non-UTC offset proves the line is always printed in UTC.
            BuildDate = new DateTimeOffset(
                2026,
                12,
                7,
                10,
                30,
                5,
                TimeSpan.FromHours(-5)
            ),
        };
        VersionCommand command = new(
            identity,
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Test }
            ),
            console
        );

        Result result = await command.RunAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        string output = console.OutWriter.ToString();
        Assert.Contains("NashaApp 0.26.1207.1530", output);
        Assert.Contains("Built: 2026-12-07 15:30:05 UTC", output);
        Assert.Contains("Environment: Test", output);
    }

    [Fact]
    public async Task SaysWhenTheBuildDateIsUnknown()
    {
        FakeConsole console = new(isInputInteractive: false);
        VersionCommand command = new(
            new ServiceIdentity("NashaApp", "1"),
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            ),
            console
        );

        await command.RunAsync(CancellationToken.None);

        Assert.Contains("Built: unknown", console.OutWriter.ToString());
    }
}
