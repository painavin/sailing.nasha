/*
 * Module Name
 *
 *      RunRenewalArchitectureFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      Renewal of the run lock cannot be forgotten: a processor reaches its
 *      stores through the leased wrappers (WithLease), every caller that
 *      starts a run hands its lease to the processor, and a step that is not
 *      a store call renews by hand. A new store a processor takes, or a new
 *      call site that drops the lease, fails here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class RunRenewalArchitectureFacts
{
    // Every kind of store a processor may take, and the wrapper that renews
    // after each call.
    private static readonly Dictionary<Type, string> _wrappers = new()
    {
        [typeof(IGpsFixStore)] = "LeasedGpsFixStore",
        [typeof(ISegmentStore)] = "LeasedSegmentStore",
        [typeof(ILifetimeStatsStore)] = "LeasedStatsStore",
        [typeof(IAuditLog)] = "LeasedAuditLog",
        [typeof(ISettingsReader)] = "LeasedSettingsReader",
    };

    private static string RepoRoot()
    {
        for (
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
        {
            if (
                File.Exists(Path.Combine(directory.FullName, "global.json"))
                && Directory.Exists(Path.Combine(directory.FullName, "docs"))
            )
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root is missing.");
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(RepoRoot(), relative));

    [Theory]
    [InlineData(
        typeof(PassageLogProcessor),
        "Libs/NashaLib/Tracking/Stats/PassageLogProcessor.cs"
    )]
    [InlineData(
        typeof(LifetimeStatsProcessor),
        "Libs/NashaLib/Tracking/Stats/LifetimeStatsProcessor.cs"
    )]
    public void EveryStoreAProcessorTakesIsWrappedInWithLease(
        Type processor,
        string file
    )
    {
        string text = Source(file);
        int start = text.IndexOf(
            "WithLease(IRunLease",
            StringComparison.Ordinal
        );
        Assert.True(start > 0, processor.Name + " has no WithLease");
        string withLease = text[
            start..text.IndexOf("};", start, StringComparison.Ordinal)
        ];

        IEnumerable<Type> stores = processor
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(parameter => parameter.ParameterType)
            .Where(type =>
                type.Name.EndsWith("Store", StringComparison.Ordinal)
                || type == typeof(IAuditLog)
                || type == typeof(ISettingsReader)
            );
        foreach (Type store in stores)
        {
            Assert.True(
                _wrappers.TryGetValue(store, out string? wrapper),
                processor.Name
                    + " takes "
                    + store.Name
                    + " with no leased wrapper: write one in LeasedStores.cs"
            );
            Assert.Contains("new " + wrapper, withLease);
        }
    }

    [Fact]
    public void EveryWrapperRenewsAfterItsCalls()
    {
        string text = Source("Libs/NashaLib/Tracking/Process/LeasedStores.cs");

        foreach (string wrapper in _wrappers.Values)
        {
            Assert.Contains("class " + wrapper, text);
        }

        // Each leased class awaits a renewal or goes through RenewedAsync.
        Assert.True(
            Regex.Matches(text, "RenewAsync|RenewedAsync").Count
                >= _wrappers.Count * 2,
            "A leased store does not renew after its calls."
        );
    }

    [Theory]
    [InlineData("Libs/NashaLib/Tracking/Process/ProcessRunner.cs")]
    [InlineData("Libs/NashaLib/Tracking/Commands/ProcessCommand.cs")]
    [InlineData("Libs/NashaLib/Tracking/Commands/StatsCommand.cs")]
    public void EveryRunRequestHandedToAProcessorCarriesTheLease(string file)
    {
        string text = Source(file);

        foreach (
            Match request in Regex.Matches(
                text,
                @"new (SegmentRunRequest|LifetimeStatsRunRequest)\([^)]*\)\s*\{(?<body>[^}]*)\}"
            )
        )
        {
            string body = request.Groups["body"].Value;
            if (!body.Contains("Apply = true", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.Contains("Lease =", body);
        }
    }

    [Fact]
    public void TheBoatTimeZoneStepIsFollowedByARenewalInTheRunner()
    {
        string text = Source("Libs/NashaLib/Tracking/Process/ProcessRunner.cs");
        int call = text.IndexOf(
            "boatTimeZone.DeriveAsync(",
            StringComparison.Ordinal
        );

        Assert.True(call > 0);
        Assert.Contains("Lock.RenewAsync(", text.Substring(call, 400));
    }

    [Fact]
    public void TheRunnerAndTheProcessorsNeverSleepOrStartATimerToKeepALock()
    {
        foreach (
            string file in new[]
            {
                "Libs/NashaLib/Tracking/Process/ProcessRunner.cs",
                "Libs/NashaLib/Tracking/Process/RunLease.cs",
                "Libs/NashaLib/Tracking/Stats/PassageLogProcessor.cs",
            }
        )
        {
            string text = Source(file);
            Assert.DoesNotContain("new Timer(", text);
            Assert.DoesNotContain("PeriodicTimer", text);
            Assert.DoesNotContain("Task.Run(", text);
        }
    }
}
