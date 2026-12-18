/*
 * Module Name
 *
 *      IdentityKeyFacts.cs
 *
 * Abstract
 *
 *      A signed-in account is an object id, normalised; emails and everything
 *      else are refused.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class IdentityKeyFacts
{
    [Theory]
    [InlineData("6F1C1D1E-0000-4000-8000-000000000001")]
    [InlineData("{6f1c1d1e-0000-4000-8000-000000000001}")]
    [InlineData("6f1c1d1e000040008000000000000001")]
    public void ObjectIdsNormaliseToLowerCaseD(string text)
    {
        Assert.True(IdentityKey.TryParse(text, out IdentityKey? key));
        Assert.Equal("6f1c1d1e-0000-4000-8000-000000000001", key.Value);
        Assert.Equal("6f1c1d1e-0000-4000-8000-000000000001", key.ToString());
    }

    // Security review finding 3: an email-shaped identity must never become a
    // key, so it can't match a grant.
    [Theory]
    [InlineData("someone@example.com")]
    [InlineData("Someone@Example.COM")]
    [InlineData("first.last+boat@sub.example.org")]
    [InlineData("\u212Aelvin@example.com")]
    [InlineData("6f1c1d1e-0000-4000-8000-000000000001@example.com")]
    public void EmailsAreRefused(string text)
    {
        Assert.False(
            IdentityKey.TryParse(
                System.Text.RegularExpressions.Regex.Unescape(text),
                out IdentityKey? key
            )
        );
        Assert.Null(key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("{00000000-0000-0000-0000-000000000000}")]
    [InlineData("not-an-id")]
    [InlineData("someone")]
    [InlineData("6f1c1d1e-0000-4000-8000-00000000000")]
    [InlineData("6f1c1d1e-0000-4000-8000-0000000000011")]
    [InlineData(" 6f1c1d1e-0000-4000-8000-000000000001")]
    [InlineData("6f1c1d1e-0000-4000-8000-000000000001\n")]
    public void AnythingElseIsRefused(string? text)
    {
        string? input = text is null
            ? null
            : System.Text.RegularExpressions.Regex.Unescape(text);
        Assert.False(IdentityKey.TryParse(input, out IdentityKey? key));
        Assert.Null(key);
    }

    [Fact]
    public void TheEmptyGuidIsNotAnObjectId()
    {
        Assert.Throws<ArgumentException>(() =>
            IdentityKey.ForObjectId(Guid.Empty)
        );
    }

    [Fact]
    public void KeysCompareByValue()
    {
        Assert.True(
            IdentityKey.TryParse(
                "6F1C1D1E-0000-4000-8000-000000000001",
                out IdentityKey? first
            )
        );
        Assert.True(
            IdentityKey.TryParse(
                "{6f1c1d1e-0000-4000-8000-000000000001}",
                out IdentityKey? second
            )
        );

        Assert.Equal(first, second);
    }
}
