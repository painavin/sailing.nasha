/*
 * Module Name
 *
 *      CliPathsFacts.cs
 *
 * Abstract
 *
 *      Path expansion for file arguments (~, $VAR, ${VAR}, relative to
 *      absolute).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class CliPathsFacts
{
    private const string Home = "/home/navin";

    private static string? Variable(string name) =>
        name == "HOME" ? Home
        : name == "DIR" ? "/data/my dir"
        : null;

    private static string Expand(string path) =>
        CliPaths.Expand(path, Home, Variable);

    [Theory]
    [InlineData("~", "/home/navin")]
    [InlineData("~/x.csv", "/home/navin/x.csv")]
    [InlineData("$HOME/x", "/home/navin/x")]
    [InlineData("${HOME}/x", "/home/navin/x")]
    [InlineData("/already/absolute.csv", "/already/absolute.csv")]
    [InlineData("${DIR}/a b.csv", "/data/my dir/a b.csv")]
    [InlineData("/with spaces/in it.csv", "/with spaces/in it.csv")]
    public void ExpandsHomeAndVariables(string path, string expected)
    {
        Assert.Equal(expected, Expand(path));
    }

    [Fact]
    public void MakesARelativePathAbsoluteFromTheCurrentDirectory()
    {
        Assert.Equal(Path.GetFullPath("sub/x.csv"), Expand("sub/x.csv"));
        Assert.True(Path.IsPathRooted(Expand("x.csv")));
    }

    [Fact]
    public void LeavesAnUnsetVariableAsTyped()
    {
        Assert.Equal("/$NASHA_NOT_SET/x.csv", Expand("/$NASHA_NOT_SET/x.csv"));
        Assert.Equal(
            "/${NASHA_NOT_SET}/x.csv",
            Expand("/${NASHA_NOT_SET}/x.csv")
        );
    }

    [Fact]
    public void DoesNotTreatATildeInsideAPathAsHome()
    {
        Assert.Equal("/a/~b", Expand("/a/~b"));
    }
}
