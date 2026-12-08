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
using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Azure.Core;

using Microsoft.Extensions.Options;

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

        var result = await Guard(console).ConfirmAsync(environment, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, console.LinesRead);
    }

    [Theory]
    [InlineData("prod")]
    [InlineData("  prod  ")]
    public async Task ProdIsAllowedWhenConfirmed(string answer)
    {
        var console = new FakeConsole(isInputInteractive: true, answer);

        var result = await Guard(console).ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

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

        var result = await Guard(console).ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Fact]
    public async Task ProdIsRefusedWhenInputIsRedirected()
    {
        // Even a scripted "prod" on a pipe must not count as a person confirming.
        var console = new FakeConsole(isInputInteractive: false, "prod");

        var result = await Guard(console).ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Equal(0, console.LinesRead);
    }

    private const string OwnerId = "11111111-2222-3333-4444-555555555555";

    private static ProductionGuard Guard(FakeConsole console, TokenCredential? credential = null, string? owner = null, TimeSpan? timeout = null) =>
        new(console, credential ?? new FakeTokenCredential(OwnerId), Options.Create(new ProductionGuardOptions { OwnerObjectId = owner, AzureTimeout = timeout ?? TimeSpan.FromSeconds(30) }));

    [Fact]
    public async Task AWritingVerbOnProdRunsWhenTheSignedInIdentityIsTheOwner()
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");

        var result = await Guard(console, owner: OwnerId.ToUpperInvariant()).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task AWritingVerbOnProdIsRefusedForAnotherIdentityWithoutPrintingIds()
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");
        var other = "99999999-2222-3333-4444-555555555555";

        var result = await Guard(console, new FakeTokenCredential(other), OwnerId).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error.Kind);
        Assert.DoesNotContain(OwnerId, result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(other, result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task AWritingVerbOnProdIsRefusedWithoutAConfiguredOwner(string? owner)
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");

        var result = await Guard(console, owner: owner).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("NASHA_OWNER_OBJECT_ID", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWritingVerbOnProdIsRefusedWhenTheTokenCannotBeRead()
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");

        var result = await Guard(console, new FakeTokenCredential(null), OwnerId).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.DoesNotContain(OwnerId, result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARightIdentityStillNeedsTheTypedConfirmation()
    {
        var console = new FakeConsole(isInputInteractive: true, "no");

        var result = await Guard(console, owner: OwnerId).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ANonWritingVerbOnProdNeverReadsTheIdentity()
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");

        var result = await Guard(console, new FakeTokenCredential(null)).ConfirmAsync(NashaEnvironment.Prod, writes: false, CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ThePromptAppearsBeforeTheAzureCall()
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");
        string? outputAtCall = null;
        var credential = new FakeTokenCredential(OwnerId) { OnCall = () => outputAtCall = console.OutWriter.ToString() };

        var result = await Guard(console, credential, OwnerId).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("Type 'prod' to continue", outputAtCall, StringComparison.Ordinal);
        Assert.Contains("Checking your Azure sign-in...", outputAtCall, StringComparison.Ordinal);
        Assert.EndsWith("Done." + Environment.NewLine, console.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASlowTokenTimesOutWithAPlainMessage()
    {
        var console = new FakeConsole(isInputInteractive: true, "prod");
        var credential = new FakeTokenCredential(OwnerId) { Hang = true };

        var result = await Guard(console, credential, OwnerId, TimeSpan.FromMilliseconds(50)).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("Timed out", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("az login", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADryRunSkipsTheIdentityCheckAndAnApplyDoesIt()
    {
        var dryRun = new FakeTokenCredential(OwnerId);
        var apply = new FakeTokenCredential(OwnerId);

        await Guard(new FakeConsole(isInputInteractive: true, "prod"), dryRun, OwnerId).ConfirmAsync(NashaEnvironment.Prod, writes: false, CancellationToken.None);
        await Guard(new FakeConsole(isInputInteractive: true, "prod"), apply, OwnerId).ConfirmAsync(NashaEnvironment.Prod, writes: true, CancellationToken.None);

        Assert.Equal(0, dryRun.Calls);
        Assert.Equal(1, apply.Calls);
    }
}
