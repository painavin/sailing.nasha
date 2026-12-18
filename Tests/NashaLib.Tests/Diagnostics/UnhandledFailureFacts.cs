/*
 * Module Name
 *
 *      UnhandledFailureFacts.cs
 *
 * Abstract
 *
 *      An unhandled exception reaches the client as a fixed 500 with a trace id
 *      and no internals, is logged as an error, and a caller who hung up is a
 *      499 warning, not a fault.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NashaApi.Helpers;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class UnhandledFailureFacts
{
    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } =
        [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, exception));
    }

    private static DefaultHttpContext NewContext(
        CancellationToken aborted = default
    )
    {
        DefaultHttpContext context = new() { RequestAborted = aborted };
        context.Response.Body = new MemoryStream();
        context.Request.Method = "GET";
        context.Request.Path = "/api/vessels/nasha/logbook/dashboard";
        return context;
    }

    private static string BodyOf(HttpContext context) =>
        Encoding.UTF8.GetString(
            ((MemoryStream)context.Response.Body).ToArray()
        );

    [Fact]
    public async Task TheClientGetsAFixedBodyAndNeverTheExceptionOrItsStack()
    {
        DefaultHttpContext context = NewContext();
        CapturingLogger logger = new();
        InvalidOperationException secret = new(
            "Requested value 'Active' was not found at /home/runner/CosmosDocumentMapping.cs:114"
        );

        await UnhandledFailure.WriteAsync(context, secret, logger);

        string body = BodyOf(context);
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Contains(
            UnhandledFailure.Detail,
            body,
            StringComparison.Ordinal
        );
        Assert.Contains("traceId", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Active", body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "CosmosDocumentMapping",
            body,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            nameof(InvalidOperationException),
            body,
            StringComparison.Ordinal
        );
        Assert.Equal(
            (LogLevel.Error, (Exception?)secret),
            Assert.Single(logger.Entries)
        );
    }

    [Fact]
    public async Task ACancelledRequestIsA499WarningWithNoBody()
    {
        using CancellationTokenSource aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        DefaultHttpContext context = NewContext(aborted.Token);
        CapturingLogger logger = new();

        await UnhandledFailure.WriteAsync(
            context,
            new OperationCanceledException(aborted.Token),
            logger
        );

        Assert.Equal(499, context.Response.StatusCode);
        Assert.Equal(string.Empty, BodyOf(context));
        Assert.Equal(LogLevel.Warning, Assert.Single(logger.Entries).Level);
    }

    [Fact]
    public async Task ACancellationNobodyAskedForIsStillAnError()
    {
        DefaultHttpContext context = NewContext();
        CapturingLogger logger = new();

        await UnhandledFailure.WriteAsync(
            context,
            new TaskCanceledException("timeout"),
            logger
        );

        Assert.Equal(500, context.Response.StatusCode);
        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);
    }
}
