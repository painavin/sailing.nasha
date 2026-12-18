/*
 * Module Name
 *
 *      PushoverAttemptsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      The random value that ties Pushover's return to the person who started
 *      it (open item 40): its size and shape, that only a hash is kept, the
 *      constant-time compare, and when an attempt is live (the injected clock,
 *      both edges and a clock that jumps back).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Buffers.Text;
using System.IO;
using System.Linq;
using NashaLib.Notify;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class PushoverAttemptsFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        11,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    [Fact]
    public void ARandIs128BitsOfBase64UrlAndEveryOneIsDifferent()
    {
        (string first, PendingPushoverAttempt firstAttempt) =
            PushoverAttempts.Begin(PendingPushoverKind.Subscribe, _now);
        (string second, _) = PushoverAttempts.Begin(
            PendingPushoverKind.Subscribe,
            _now
        );

        Assert.Equal(16, Base64Url.DecodeFromChars(first).Length);
        Assert.Equal(22, first.Length);
        Assert.Matches("^[A-Za-z0-9_-]{22}$", first);
        Assert.NotEqual(first, second);
        Assert.Equal(PendingPushoverKind.Subscribe, firstAttempt.Kind);
    }

    [Fact]
    public void OnlyTheHashIsKeptAndItIsNotTheRandNorContainsIt()
    {
        (string rand, PendingPushoverAttempt attempt) = PushoverAttempts.Begin(
            PendingPushoverKind.Unsubscribe,
            _now
        );

        Assert.Equal(PushoverAttempts.HashOf(rand), attempt.RandHash);
        Assert.NotEqual(rand, attempt.RandHash);
        Assert.DoesNotContain(rand, attempt.RandHash, StringComparison.Ordinal);
        Assert.Equal(32, Base64Url.DecodeFromChars(attempt.RandHash).Length);
    }

    [Fact]
    public void AnAttemptLivesForFifteenMinutes()
    {
        (_, PendingPushoverAttempt attempt) = PushoverAttempts.Begin(
            PendingPushoverKind.Subscribe,
            _now
        );

        Assert.Equal(TimeSpan.FromMinutes(15), PushoverAttempts.Lifetime);
        Assert.Equal(_now + PushoverAttempts.Lifetime, attempt.ExpiresAt);
    }

    [Fact]
    public void TheRightRandMatchesAndEveryOtherValueDoesNot()
    {
        (string rand, PendingPushoverAttempt attempt) = PushoverAttempts.Begin(
            PendingPushoverKind.Subscribe,
            _now
        );
        (string other, _) = PushoverAttempts.Begin(
            PendingPushoverKind.Subscribe,
            _now
        );

        Assert.True(PushoverAttempts.Matches(attempt, rand));
        Assert.False(PushoverAttempts.Matches(attempt, other));
        Assert.False(PushoverAttempts.Matches(attempt, rand[..^1]));
        Assert.False(PushoverAttempts.Matches(attempt, rand + "A"));
        Assert.False(
            PushoverAttempts.Matches(
                attempt,
                rand.ToUpperInvariant() == rand
                    ? rand.ToLowerInvariant()
                    : rand.ToUpperInvariant()
            )
        );
        Assert.False(PushoverAttempts.Matches(attempt, null));
        Assert.False(PushoverAttempts.Matches(attempt, string.Empty));
        Assert.False(PushoverAttempts.Matches(attempt, new string('A', 500)));
        Assert.False(PushoverAttempts.Matches(attempt, "not base64url!!"));
        Assert.False(PushoverAttempts.Matches(attempt, attempt.RandHash));
    }

    [Fact]
    public void AStoredHashThatIsNotBase64UrlNeverMatches()
    {
        PendingPushoverAttempt broken = new(
            "***",
            _now.AddMinutes(10),
            PendingPushoverKind.Subscribe
        );

        Assert.False(
            PushoverAttempts.Matches(broken, "AAAAAAAAAAAAAAAAAAAAAA")
        );
    }

    [Fact]
    public void AnAttemptIsLiveUntilTheMomentItExpires()
    {
        (_, PendingPushoverAttempt attempt) = PushoverAttempts.Begin(
            PendingPushoverKind.Subscribe,
            _now
        );

        Assert.True(PushoverAttempts.IsLive(attempt, _now));
        Assert.True(
            PushoverAttempts.IsLive(attempt, _now.AddMinutes(14).AddSeconds(59))
        );
        Assert.False(PushoverAttempts.IsLive(attempt, _now.AddMinutes(15)));
        Assert.False(
            PushoverAttempts.IsLive(attempt, _now.AddMinutes(15).AddSeconds(1))
        );
        Assert.False(PushoverAttempts.IsLive(attempt, _now.AddDays(3)));
    }

    [Fact]
    public void AClockThatJumpedBackMoreThanAMinuteDoesNotKeepAnAttemptAlive()
    {
        (_, PendingPushoverAttempt attempt) = PushoverAttempts.Begin(
            PendingPushoverKind.Subscribe,
            _now
        );

        Assert.False(PushoverAttempts.IsLive(attempt, _now.AddHours(-2)));
        Assert.False(PushoverAttempts.IsLive(attempt, _now.AddSeconds(-61)));
        Assert.True(PushoverAttempts.IsLive(attempt, _now.AddSeconds(-60)));
    }

    [Theory]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", true)]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123", true)]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAA-", false)]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAA ", false)]
    [InlineData("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AKeyIsExactlyThirtyLettersAndDigits(
        string? key,
        bool expected
    ) => Assert.Equal(expected, PushoverAttempts.IsKeyShape(key));

    // The compare must stay constant time (CLAUDE.md: never hand-roll a token
    // check); this fails if someone swaps in ==.
    [Fact]
    public void TheCompareUsesTheStandardFixedTimeEquals()
    {
        string source = File.ReadAllText(
            SourcePath("Libs/NashaLib/Notify/Alerts/PushoverAttempts.cs")
        );

        Assert.Contains(
            "CryptographicOperations.FixedTimeEquals(",
            source,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "SequenceEqual",
            source,
            StringComparison.Ordinal
        );
    }

    internal static string SourcePath(string relative)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (
            directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "global.json"))
        )
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(
            directory.FullName,
            relative.Replace('/', Path.DirectorySeparatorChar)
        );
    }
}
