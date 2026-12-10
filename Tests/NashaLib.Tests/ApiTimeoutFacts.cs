/*
 * Module Name
 *
 *      ApiTimeoutFacts.cs
 *
 * Abstract
 *
 *      Decision #70: the Cosmos client's explicit limits, the function host's explicit timeout, and a Cosmos
 *      timeout reaching the caller as the fixed 500 (not a 499, not a hang).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Abstractions;
using NashaApi.Helpers;
using NashaLib.Storage.Cosmos;
using Xunit;

namespace NashaLib.Tests;

public class ApiTimeoutFacts
{
    [Fact]
    public void TheCosmosClientCarriesTheExplicitLimits()
    {
        var options = CosmosClientSettings.CreateOptions();

        Assert.Equal(CosmosClientSettings.RequestTimeout, options.RequestTimeout);
        Assert.Equal(CosmosClientSettings.MaxRetryAttemptsOnRateLimitedRequests, options.MaxRetryAttemptsOnRateLimitedRequests);
        Assert.Equal(CosmosClientSettings.MaxRetryWaitTimeOnRateLimitedRequests, options.MaxRetryWaitTimeOnRateLimitedRequests);
        Assert.Equal("svnasha", options.ApplicationName);
    }

    [Fact]
    public void TheLimitsStayInsideTheFunctionTimeoutAndTheClientsWait()
    {
        // One stuck attempt, plus the rate-limit wait, must still end before the host's own timeout.
        var worstCase = CosmosClientSettings.RequestTimeout + CosmosClientSettings.MaxRetryWaitTimeOnRateLimitedRequests;
        Assert.True(worstCase < FunctionTimeout());
        Assert.True(FunctionTimeout() < TimeSpan.FromSeconds(230), "230 s is the platform's HTTP ceiling.");
    }

    [Fact]
    public async Task ACosmosRequestTimeoutIsTheFixed500()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var timeout = new CosmosException("timed out", HttpStatusCode.RequestTimeout, 0, "activity", 0);

        await UnhandledFailure.WriteAsync(context, timeout, NullLogger.Instance);

        Assert.Equal(500, context.Response.StatusCode);
    }

    [Fact]
    public async Task ACallerWhoHungUpStaysA499()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token };
        context.Response.Body = new MemoryStream();

        await UnhandledFailure.WriteAsync(context, new OperationCanceledException(aborted.Token), NullLogger.Instance);

        Assert.Equal(499, context.Response.StatusCode);
    }

    private static TimeSpan FunctionTimeout()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Webs", "NashaFn", "host.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using var host = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "Webs", "NashaFn", "host.json")));
        return TimeSpan.Parse(host.RootElement.GetProperty("functionTimeout").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
    }
}
