/*
 * Module Name
 *
 *      VisibilityFacts.cs
 *
 * Abstract
 *
 *      Unset visibility must mean Private (CLAUDE.md: new content defaults to
 *      Private).
 *
 * Author
 *
 *      Navin Pai
 *
 */

using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class VisibilityFacts
{
    private sealed class Content
    {
        public Visibility Visibility { get; set; }
    }

    [Fact]
    public void DefaultIsPrivate()
    {
        Assert.Equal(Visibility.Private, default(Visibility));
    }

    [Fact]
    public void UnsetPropertyIsPrivate()
    {
        Assert.Equal(Visibility.Private, new Content().Visibility);
    }
}
