/*
 * Module Name
 *
 *      UntrustedTextFacts.cs
 *
 * Abstract
 *
 *      Caller-supplied strings are made safe for log lines: no control or
 *      line-breaking characters, bounded length.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaApi.Helpers;
using Xunit;

namespace NashaLib.Tests;

public class UntrustedTextFacts
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(
        "https://login.microsoftonline.com/tenant/v2.0",
        "https://login.microsoftonline.com/tenant/v2.0"
    )]
    [InlineData("a\rb\nc\td", "a?b?c?d")]
    [InlineData("esc\u001b[31mred", "esc?[31mred")]
    [InlineData("line\u2028sep\u2029para", "line?sep?para")]
    [InlineData("bidi\u202Eoverride", "bidi?override")]
    [InlineData(
        "ok \u00FCn\u00EFc\u00F6d\u00E9 \u2713",
        "ok \u00FCn\u00EFc\u00F6d\u00E9 \u2713"
    )]
    public void ReplacesControlAndFormatCharacters(
        string? text,
        string expected
    )
    {
        Assert.Equal(expected, UntrustedText.ForLog(text));
    }

    [Fact]
    public void CapsTheLengthWithAnEllipsis()
    {
        string result = UntrustedText.ForLog(new string('a', 1000));

        Assert.Equal(UntrustedText.MaxLogLength + 1, result.Length);
        Assert.EndsWith("…", result, System.StringComparison.Ordinal);
    }

    [Fact]
    public void ExactlyTheLimitIsKeptWhole()
    {
        string text = new('a', UntrustedText.MaxLogLength);

        Assert.Equal(text, UntrustedText.ForLog(text));
    }

    [Fact]
    public void NeverSplitsASurrogatePair()
    {
        // 127 ASCII characters, then an emoji that needs two UTF-16 units: it
        // doesn't fit, so it's dropped whole.
        string text =
            new string('a', UntrustedText.MaxLogLength - 1) + "\U0001F600";

        string result = UntrustedText.ForLog(text);

        Assert.Equal(
            new string('a', UntrustedText.MaxLogLength - 1) + "…",
            result
        );
    }
}
