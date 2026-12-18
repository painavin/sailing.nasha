/*
 * Module Name
 *
 *      ServiceIdentityFacts.cs
 *
 * Abstract
 *
 *      The version and build date Common.targets stamps on every assembly.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using NashaApi.Apis;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class ServiceIdentityFacts
{
    private static readonly ServiceIdentity _identity =
        ServiceIdentity.FromAssembly(typeof(HealthApi).Assembly);

    [Fact]
    public void UsesTheAssemblyName()
    {
        Assert.Equal("NashaApi", _identity.Name);
    }

    [Fact]
    public void VersionIsTheBuildTimeWithoutACommitSuffix()
    {
        Assert.Matches(@"^0\.\d{2}\.\d{4}\.\d{4}$", _identity.Version);
    }

    [Fact]
    public void BuildDateIsStampedInUtc()
    {
        Assert.NotNull(_identity.BuildDate);
        Assert.Equal(TimeSpan.Zero, _identity.BuildDate.Value.Offset);
    }

    [Fact]
    public void VersionAndBuildDateComeFromTheSameInstant()
    {
        string expected =
            "0."
            + _identity.BuildDate!.Value.ToString(
                "yy.MMdd.HHmm",
                CultureInfo.InvariantCulture
            );

        Assert.Equal(expected, _identity.Version);
    }
}
