/*
 * Module Name
 *
 *      ReadingsWriterFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 6
 *      docs/architecture/readings/readings.md section 8
 *
 * Abstract
 *
 *      The rules every reading goes through, with the edge cases: a value
 *      exactly on a limit, a time exactly five minutes ahead and one second
 *      more, an equal time, an older manual reading, a lower counter with and
 *      without acceptLower, and the thinning on the minute and hour
 *      boundaries.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;
using NashaLib.Readings;
using Xunit;

namespace NashaLib.Tests;

internal static class ReadingFixtures
{
    public static readonly DateTimeOffset Now = new(
        2026,
        12,
        21,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public const string SeriesId = "m-aaaaaaaa";

    public static ReadingSeries Series(
        double? latest = null,
        ReadingSource source = ReadingSource.Manual,
        DateTimeOffset? at = null
    ) =>
        new(
            Vessels.Nasha,
            SeriesId,
            "Port engine hours",
            SeriesKind.Counter,
            "h",
            Now.AddDays(-30)
        )
        {
            Latest = latest is { } value
                ? new LatestReading(value, at ?? Now.AddHours(-1), source, null)
                : null,
        };

    public static ReadingsWriter Writer(
        FixedTimeProvider? clock = null,
        ReadingsOptions? options = null
    ) =>
        new(
            clock ?? new FixedTimeProvider(Now),
            new TestOptionsMonitor<ReadingsOptions>(
                options ?? new ReadingsOptions()
            )
        );

    public static ReadingInput Manual(
        double value,
        DateTimeOffset? at = null,
        bool acceptLower = false
    ) =>
        new(value, at ?? Now, ReadingSource.Manual)
        {
            AcceptLower = acceptLower,
        };

    public static ReadingInput Push(double value, DateTimeOffset at) =>
        new(value, at, ReadingSource.Push, "propulsion.port.runTime");
}

public sealed class ReadingsWriterFacts
{
    private static readonly DateTimeOffset _now = ReadingFixtures.Now;

    [Theory]
    [InlineData(0, true)]
    [InlineData(99_999_999.99, true)]
    [InlineData(100_000_000, false)]
    [InlineData(99_999_999.996, false)]
    [InlineData(-0.01, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.NegativeInfinity, false)]
    public void AValueExactlyOnEachLimitIsAcceptedOrRefused(
        double value,
        bool accepted
    )
    {
        Result<WriteDecision> decision = ReadingFixtures
            .Writer()
            .Decide(ReadingFixtures.Series(), ReadingFixtures.Manual(value));

        Assert.Equal(accepted, decision.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(ErrorKind.Validation, decision.Error!.Kind);
            Assert.Contains("value", decision.Error.FieldErrors!.Keys);
        }
    }

    [Fact]
    public void AValueIsRoundedToTwoDecimals()
    {
        WriteDecision decision = ReadingFixtures
            .Writer()
            .Decide(ReadingFixtures.Series(), ReadingFixtures.Manual(412.346))
            .Value;

        Assert.Equal(412.35, decision.Reading.Value);
    }

    [Fact]
    public void ATimeExactlyFiveMinutesAheadIsAcceptedAndOneSecondMoreIsNot()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = ReadingFixtures.Series();

        Result<WriteDecision> on = writer.Decide(
            series,
            ReadingFixtures.Manual(1, _now.AddMinutes(5))
        );
        Result<WriteDecision> over = writer.Decide(
            series,
            ReadingFixtures.Manual(1, _now.AddMinutes(5).AddSeconds(1))
        );

        Assert.True(on.IsSuccess);
        Assert.Equal(ErrorKind.Validation, over.Error?.Kind);
        Assert.Contains("at", over.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public void TheTimeIsKeptToTheWholeSecondSoTheIdAndTheTimeAgree()
    {
        WriteDecision decision = ReadingFixtures
            .Writer()
            .Decide(
                ReadingFixtures.Series(),
                ReadingFixtures.Manual(5, _now.AddMilliseconds(-1500))
            )
            .Value;

        Assert.Equal(_now.AddSeconds(-2), decision.Reading.At);
        Assert.Equal(
            "reading:m-aaaaaaaa:20261221T115958Z:manual",
            decision.Reading.Id
        );
    }

    [Fact]
    public void ANewerManualReadingIsKeptAndMovesTheLatest()
    {
        WriteDecision decision = ReadingFixtures
            .Writer()
            .Decide(ReadingFixtures.Series(412), ReadingFixtures.Manual(413))
            .Value;

        Assert.True(decision.WriteHistory);
        Assert.True(decision.MoveLatest);
        Assert.False(decision.LowerThanLatest);
    }

    [Fact]
    public void AnOlderManualReadingIsKeptInTheHistoryAndLeavesTheLatestAlone()
    {
        ReadingSeries series = ReadingFixtures.Series(
            412,
            at: _now.AddHours(-1)
        );

        // A backfill is lower than the latest and needs no acceptLower.
        WriteDecision decision = ReadingFixtures
            .Writer()
            .Decide(series, ReadingFixtures.Manual(300, _now.AddDays(-2)))
            .Value;

        Assert.True(decision.WriteHistory);
        Assert.False(decision.MoveLatest);
        Assert.Equal(
            series.Latest,
            ReadingsWriter.Apply(series, decision).Latest
        );
    }

    [Fact]
    public void ALowerCounterIsRefusedUnlessAcceptLowerIsSentAndThenFlagged()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = ReadingFixtures.Series(412);

        Result<WriteDecision> refused = writer.Decide(
            series,
            ReadingFixtures.Manual(10)
        );
        WriteDecision accepted = writer
            .Decide(series, ReadingFixtures.Manual(10, acceptLower: true))
            .Value;
        WriteDecision equal = writer
            .Decide(series, ReadingFixtures.Manual(412))
            .Value;

        Assert.Equal(ErrorKind.Validation, refused.Error?.Kind);
        Assert.Contains(
            ReadingsWriter.AcceptLowerField,
            refused.Error!.FieldErrors!.Keys
        );
        Assert.True(accepted.MoveLatest);
        Assert.True(accepted.LowerThanLatest);
        Assert.False(equal.LowerThanLatest);
    }

    [Fact]
    public void AManualCounterAtTheLatestsSecondIsIdempotentOrABusy409()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = ReadingFixtures.Series(412, at: _now);

        Result<WriteDecision> same = writer.Decide(
            series,
            ReadingFixtures.Manual(412)
        );
        Result<WriteDecision> other = writer.Decide(
            series,
            ReadingFixtures.Manual(413)
        );
        Result<WriteDecision> lower = writer.Decide(
            series,
            ReadingFixtures.Manual(400, acceptLower: true)
        );
        Result<WriteDecision> later = writer.Decide(
            series,
            ReadingFixtures.Manual(413, _now.AddSeconds(1))
        );

        Assert.True(same.IsSuccess);
        Assert.False(same.Value.MoveLatest);
        Assert.Equal(ErrorKind.Busy, other.Error?.Kind);
        Assert.Equal(ErrorKind.Busy, lower.Error?.Kind);
        Assert.True(later.Value.MoveLatest);
    }

    [Fact]
    public void TheFirstFeedReadingWritesHistoryAndMovesTheLatest()
    {
        WriteDecision decision = ReadingFixtures
            .Writer()
            .Decide(
                ReadingFixtures.Series(),
                ReadingFixtures.Push(10, _now.AddSeconds(-5))
            )
            .Value;

        Assert.True(decision.WriteHistory);
        Assert.True(decision.MoveLatest);
    }

    [Fact]
    public void TheFeedMovesTheLatestOnTheMinuteBoundaryAndNotOneSecondBefore()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        DateTimeOffset first = _now.AddHours(-3);
        ReadingSeries series = ReadingsWriter.Apply(
            ReadingFixtures.Series(),
            writer
                .Decide(
                    ReadingFixtures.Series(),
                    ReadingFixtures.Push(10, first)
                )
                .Value
        );

        WriteDecision before = writer
            .Decide(series, ReadingFixtures.Push(10.01, first.AddSeconds(59)))
            .Value;
        WriteDecision on = writer
            .Decide(series, ReadingFixtures.Push(10.02, first.AddSeconds(60)))
            .Value;

        Assert.True(before.IsNoOp);
        Assert.True(on.MoveLatest);
        Assert.False(on.WriteHistory);
    }

    [Fact]
    public void TheFeedWritesHistoryOnTheHourBoundaryAndNotOneSecondBefore()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        DateTimeOffset first = _now.AddHours(-3);
        ReadingSeries series = ReadingsWriter.Apply(
            ReadingFixtures.Series(),
            writer
                .Decide(
                    ReadingFixtures.Series(),
                    ReadingFixtures.Push(10, first)
                )
                .Value
        );

        WriteDecision before = writer
            .Decide(
                series,
                ReadingFixtures.Push(10.1, first.AddMinutes(60).AddSeconds(-1))
            )
            .Value;
        WriteDecision on = writer
            .Decide(series, ReadingFixtures.Push(10.2, first.AddMinutes(60)))
            .Value;

        Assert.False(before.WriteHistory);
        Assert.True(before.MoveLatest);
        Assert.True(on.WriteHistory);
    }

    [Fact]
    public void AJumpBiggerThanTwiceTheLastStepIsKeptAtOnce()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        DateTimeOffset first = _now.AddHours(-5);
        ReadingSeries series = ReadingFixtures.Series();
        foreach ((double value, int hour) in new[] { (10.0, 0), (11.0, 1) })
        {
            series = ReadingsWriter.Apply(
                series,
                writer
                    .Decide(
                        series,
                        ReadingFixtures.Push(value, first.AddHours(hour))
                    )
                    .Value
            );
        }

        Assert.Equal(1, series.LastHistory!.Step);
        DateTimeOffset soon = first.AddHours(1).AddMinutes(2);
        WriteDecision smallRise = writer
            .Decide(series, ReadingFixtures.Push(11.1, soon))
            .Value;
        WriteDecision jump = writer
            .Decide(series, ReadingFixtures.Push(13.01, soon))
            .Value;

        Assert.False(smallRise.WriteHistory);
        Assert.True(jump.WriteHistory);
    }

    [Fact]
    public void ARepeatedFeedReadingChangesNothing()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        DateTimeOffset at = _now.AddMinutes(-1);
        ReadingSeries series = ReadingFixtures.Series();
        WriteDecision first = writer
            .Decide(series, ReadingFixtures.Push(10, at))
            .Value;
        series = ReadingsWriter.Apply(series, first);

        WriteDecision again = writer
            .Decide(series, ReadingFixtures.Push(10, at))
            .Value;

        Assert.True(again.IsNoOp);
    }

    [Fact]
    public void AnOutOfOrderFeedReadingFarFromTheLastHistoryIsKeptWithoutMovingTheLatest()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        DateTimeOffset newest = _now.AddMinutes(-1);
        ReadingSeries series = ReadingsWriter.Apply(
            ReadingFixtures.Series(),
            writer
                .Decide(
                    ReadingFixtures.Series(),
                    ReadingFixtures.Push(50, newest)
                )
                .Value
        );

        WriteDecision replay = writer
            .Decide(series, ReadingFixtures.Push(40, newest.AddHours(-2)))
            .Value;
        WriteDecision close = writer
            .Decide(series, ReadingFixtures.Push(49, newest.AddMinutes(-10)))
            .Value;

        Assert.True(replay.WriteHistory);
        Assert.False(replay.MoveLatest);
        Assert.True(close.IsNoOp);
        Assert.Equal(
            series.Latest,
            ReadingsWriter.Apply(series, replay).Latest
        );
    }

    [Fact]
    public void ALowerBoatReadingIsStoredAndFlaggedNeverRefused()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = ReadingFixtures.Series(
            500,
            ReadingSource.Push,
            _now.AddHours(-2)
        );

        Result<WriteDecision> decision = writer.Decide(
            series,
            ReadingFixtures.Push(3, _now.AddSeconds(-1))
        );

        Assert.True(decision.IsSuccess);
        Assert.True(decision.Value.LowerThanLatest);
        Assert.True(decision.Value.WriteHistory);
        Assert.True(decision.Value.MoveLatest);
    }

    [Fact]
    public void TheIntervalsComeFromTheOptionsSoAChangeTakesEffect()
    {
        ReadingsWriter writer = ReadingFixtures.Writer(
            options: new ReadingsOptions
            {
                LatestIntervalSeconds = 5,
                HistoryIntervalMinutes = 1,
            }
        );
        DateTimeOffset first = _now.AddHours(-1);
        ReadingSeries series = ReadingsWriter.Apply(
            ReadingFixtures.Series(),
            writer
                .Decide(
                    ReadingFixtures.Series(),
                    ReadingFixtures.Push(1, first)
                )
                .Value
        );

        WriteDecision decision = writer
            .Decide(series, ReadingFixtures.Push(1.1, first.AddSeconds(60)))
            .Value;

        Assert.True(decision.WriteHistory);
    }

    [Fact]
    public void AClockJumpBackMakesTheFutureCheckRefuseWhatWasAcceptedBefore()
    {
        FixedTimeProvider clock = new(_now);
        ReadingsWriter writer = ReadingFixtures.Writer(clock);
        ReadingInput input = ReadingFixtures.Manual(1, _now.AddMinutes(5));
        Assert.True(writer.Decide(ReadingFixtures.Series(), input).IsSuccess);

        clock.Advance(TimeSpan.FromSeconds(-1));

        Assert.True(writer.Decide(ReadingFixtures.Series(), input).IsFailure);
    }

    [Fact]
    public void AnEditorCorrectsAManualLatestButNotAFeedOne()
    {
        ReadingSeries manual = ReadingFixtures.Series(412);
        ReadingSeries feed = ReadingFixtures.Series(412, ReadingSource.Push);

        Result<ReadingSeries> editorManual = ReadingsWriter.Correct(
            manual,
            410.5,
            isOwner: false
        );
        Result<ReadingSeries> editorFeed = ReadingsWriter.Correct(
            feed,
            410.5,
            isOwner: false
        );
        Result<ReadingSeries> ownerFeed = ReadingsWriter.Correct(
            feed,
            410.5,
            isOwner: true
        );

        Assert.Equal(410.5, editorManual.Value.Latest!.Value);
        Assert.Equal(manual.Latest!.At, editorManual.Value.Latest.At);
        Assert.Equal(ErrorKind.Forbidden, editorFeed.Error?.Kind);
        Assert.Equal(410.5, ownerFeed.Value.Latest!.Value);
    }

    [Fact]
    public void ACorrectionNeedsALatestAndAValidValueAndMayGoBelowIt()
    {
        Assert.Equal(
            ErrorKind.NotFound,
            ReadingsWriter
                .Correct(ReadingFixtures.Series(), 1, isOwner: true)
                .Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            ReadingsWriter
                .Correct(ReadingFixtures.Series(5), -1, isOwner: true)
                .Error?.Kind
        );
        Assert.Equal(
            1,
            ReadingsWriter
                .Correct(ReadingFixtures.Series(5), 1, isOwner: true)
                .Value.Latest!.Value
        );
    }
}
