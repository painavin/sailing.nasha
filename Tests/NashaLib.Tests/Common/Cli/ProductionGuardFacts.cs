/*
 * Module Name
 *
 *      ProductionGuardFacts.cs
 *
 * Abstract
 *
 *      NashaApp's --env prod confirmation. NashaCliFacts proves every verb goes
 *      through it.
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
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class ProductionGuardFacts
{
    [Theory]
    [InlineData(NashaEnvironment.Local)]
    [InlineData(NashaEnvironment.Test)]
    public async Task NonProductionNeedsNoConfirmation(
        NashaEnvironment environment
    )
    {
        FakeConsole console = new(isInputInteractive: false);

        Result result = await Guard(console)
            .ConfirmAsync(environment, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, console.LinesRead);
    }

    [Theory]
    [InlineData("prod")]
    [InlineData("  prod  ")]
    public async Task ProdIsAllowedWhenConfirmed(string answer)
    {
        FakeConsole console = new(isInputInteractive: true, answer);

        Result result = await Guard(console)
            .ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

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
        FakeConsole console = new(isInputInteractive: true, answer);

        Result result = await Guard(console)
            .ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Fact]
    public async Task ProdIsRefusedWhenInputIsRedirected()
    {
        // Even a scripted "prod" on a pipe must not count as a person
        // confirming.
        FakeConsole console = new(isInputInteractive: false, "prod");

        Result result = await Guard(console)
            .ConfirmAsync(NashaEnvironment.Prod, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Equal(0, console.LinesRead);
    }

    private const string OwnerId = "11111111-2222-3333-4444-555555555555";

    private static ProductionGuard Guard(
        FakeConsole console,
        TokenCredential? credential = null,
        string? owner = null,
        TimeSpan? timeout = null
    ) =>
        new(
            console,
            credential ?? new FakeTokenCredential(OwnerId),
            Options.Create(
                new ProductionGuardOptions
                {
                    OwnerObjectId = owner,
                    AzureTimeout = timeout ?? TimeSpan.FromSeconds(30),
                }
            )
        );

    [Fact]
    public async Task AWritingVerbOnProdRunsWhenTheSignedInIdentityIsTheOwner()
    {
        FakeConsole console = new(isInputInteractive: true, "prod");

        Result result = await Guard(console, owner: OwnerId.ToUpperInvariant())
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task AWritingVerbOnProdIsRefusedForAnotherIdentityWithoutPrintingIds()
    {
        FakeConsole console = new(isInputInteractive: true, "prod");
        string other = "99999999-2222-3333-4444-555555555555";

        Result result = await Guard(
                console,
                new FakeTokenCredential(other),
                OwnerId
            )
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error.Kind);
        Assert.DoesNotContain(
            OwnerId,
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            other,
            result.Error.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task AWritingVerbOnProdIsRefusedWithoutAConfiguredOwner(
        string? owner
    )
    {
        FakeConsole console = new(isInputInteractive: true, "prod");

        Result result = await Guard(console, owner: owner)
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
        Assert.Contains(
            "NASHA_OWNER_OBJECT_ID",
            result.Error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AWritingVerbOnProdIsRefusedWhenTheTokenCannotBeRead()
    {
        FakeConsole console = new(isInputInteractive: true, "prod");

        Result result = await Guard(
                console,
                new FakeTokenCredential(null),
                OwnerId
            )
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
        Assert.DoesNotContain(
            OwnerId,
            result.Error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARightIdentityStillNeedsTheTypedConfirmation()
    {
        FakeConsole console = new(isInputInteractive: true, "no");

        Result result = await Guard(console, owner: OwnerId)
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ANonWritingVerbOnProdNeverReadsTheIdentity()
    {
        FakeConsole console = new(isInputInteractive: true, "prod");

        Result result = await Guard(console, new FakeTokenCredential(null))
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: false,
                CancellationToken.None
            );

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ThePromptAppearsBeforeTheAzureCall()
    {
        FakeConsole console = new(isInputInteractive: true, "prod");
        string? outputAtCall = null;
        FakeTokenCredential credential = new(OwnerId)
        {
            OnCall = () => outputAtCall = console.OutWriter.ToString(),
        };

        Result result = await Guard(console, credential, OwnerId)
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "Type 'prod' to continue",
            outputAtCall,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Checking your Azure sign-in...",
            outputAtCall,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "Done." + Environment.NewLine,
            console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ASlowTokenTimesOutWithAPlainMessage()
    {
        FakeConsole console = new(isInputInteractive: true, "prod");
        FakeTokenCredential credential = new(OwnerId) { Hang = true };

        Result result = await Guard(
                console,
                credential,
                OwnerId,
                TimeSpan.FromMilliseconds(50)
            )
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
        Assert.Contains(
            "Timed out",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "az login",
            result.Error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ADryRunSkipsTheIdentityCheckAndAnApplyDoesIt()
    {
        FakeTokenCredential dryRun = new(OwnerId);
        FakeTokenCredential apply = new(OwnerId);

        await Guard(
                new FakeConsole(isInputInteractive: true, "prod"),
                dryRun,
                OwnerId
            )
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: false,
                CancellationToken.None
            );
        await Guard(
                new FakeConsole(isInputInteractive: true, "prod"),
                apply,
                OwnerId
            )
            .ConfirmAsync(
                NashaEnvironment.Prod,
                writes: true,
                CancellationToken.None
            );

        Assert.Equal(0, dryRun.Calls);
        Assert.Equal(1, apply.Calls);
    }
}
