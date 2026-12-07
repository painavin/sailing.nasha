/*
 * Module Name
 *
 *      ProductionGuardFacts.cs
 *
 * Abstract
 *
 *      NashaApp's --env prod confirmation. NashaCliFacts proves every verb goes through it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Commands;

using Xunit;

namespace NashaLib.Tests;

public class ProductionGuardFacts
{
    [Theory]
    [InlineData(NashaEnvironment.Local)]
    [InlineData(NashaEnvironment.Test)]
    public async Task NonProductionNeedsNoConfirmation(NashaEnvironment environment)
    {
        var console = new FakeConsole(isInputInteractive: false);

        var result = await new ProductionGuard(console).ConfirmAsync(environment, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, console.LinesRead);
    }

    [Theory]
    [InlineData("prod")]
    [InlineData("  prod  ")]
    public async Task ProdIsAllowedWhenConfirmed(string answer)
    {
        var console = new FakeConsole(isInputInteractive: true, answer);

        var result = await new ProductionGuard(console).ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("PRODUCTION", console.OutWriter.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("y")]
    [InlineData("yes")]
    [InlineData("PROD")]
    [InlineData("Prod")]
    [InlineData("production")]
    [InlineData(null)]
    public async Task ProdIsRefusedOnAnyOtherAnswer(string? answer)
    {
        var console = new FakeConsole(isInputInteractive: true, answer);

        var result = await new ProductionGuard(console).ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Fact]
    public async Task ProdIsRefusedWhenInputIsRedirected()
    {
        // Even a scripted "prod" on a pipe must not count as a person confirming.
        var console = new FakeConsole(isInputInteractive: false, "prod");

        var result = await new ProductionGuard(console).ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Equal(0, console.LinesRead);
    }
}
