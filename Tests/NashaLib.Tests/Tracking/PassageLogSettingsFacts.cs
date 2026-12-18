/*
 * Module Name
 *
 *      PassageLogSettingsFacts.cs
 *
 * Abstract
 *
 *      Open item #79: a segment run loads the stored settings before it reads
 *      the splitter rules, so a hand run from the command line splits with the
 *      same thresholds as the hosts, and a store that cannot be read fails the
 *      run instead of using defaults.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class PassageLogSettingsFacts
{
    [Fact]
    public async Task ARunLoadsTheStoredSettingsBeforeItReadsTheRules()
    {
        CountingReader reader = new();
        PassageLogProcessor processor = Processor(reader);

        Result<SegmentsRun> run = await processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha),
            CancellationToken.None
        );

        Assert.True(run.IsSuccess);
        Assert.Equal(1, reader.Loads);
    }

    [Fact]
    public async Task AStoreThatCannotBeReadFailsTheRunLoudly()
    {
        CountingReader reader = new() { Fails = true };
        PassageLogProcessor processor = Processor(reader);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha),
                CancellationToken.None
            )
        );
    }

    private static PassageLogProcessor Processor(ISettingsReader reader) =>
        new(
            new InMemoryGpsFixStore(),
            new InMemorySegmentStore(),
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            new InMemoryAuditLog(),
            TestRules.Source(null, "UTC"),
            reader,
            TimeProvider.System
        );

    private sealed class CountingReader : ISettingsReader
    {
        public int Loads { get; private set; }

        public bool Fails { get; init; }

        public SettingsSnapshot Current => SettingsSnapshot.Empty;

        public Task<SettingsSnapshot> GetAsync(
            CancellationToken cancellationToken
        )
        {
            Loads++;
            return Fails
                ? throw new InvalidOperationException(
                    "The settings could not be read."
                )
                : Task.FromResult(SettingsSnapshot.Empty);
        }

        public Task<SettingsSnapshot> RefreshAsync(
            CancellationToken cancellationToken
        ) => GetAsync(cancellationToken);

        public IChangeToken GetChangeToken() =>
            throw new NotSupportedException();
    }
}
