/*
 * Module Name
 *
 *      AboutFactsMatchBicepFacts.cs
 *
 * Abstract
 *
 *      Tests: about facts match bicep.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about the "About" settings that show a value which really lives in
// Bicep: each must equal the Bicep number, read as text (nothing is deployed).
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class AboutFactsMatchBicepFacts
{
    private const string FunctionApp = "Infra/modules/functionApp.bicep";
    private const string Main = "Infra/main.bicep";
    private const string Storage = "Infra/modules/storage.bicep";
    private const string Cosmos = "Infra/modules/cosmos.bicep";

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
                && Directory.Exists(Path.Combine(directory.FullName, "Infra"))
            )
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            "The repository root (global.json and Infra) is not above the test assembly."
        );
    }

    // The number in `param <name> <type> = <n>` or `var <name> = <n>`; null
    // when no such line exists.
    private static long? BicepNumber(string bicepFile, string name)
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), bicepFile));
        Match match = Regex.Match(
            text,
            @"^\s*(?:param|var)\s+"
                + Regex.Escape(name)
                + @"\s+(?:\w+\s+)?=\s*(\d+)\s*$",
            RegexOptions.Multiline
        );
        return match.Success
            ? long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)
            : null;
    }

    private static long BicepNumberOrFail(string bicepFile, string name)
    {
        long? number = BicepNumber(bicepFile, name);
        Assert.True(
            number is not null,
            $"{bicepFile} has no `param {name}` (or `var {name}`) with a plain number. Was it renamed? Update this test and the catalog fact."
        );
        return number!.Value;
    }

    // The first number in the fact's displayed text, such as 2048 in "2048 MB"
    // or 150 in "$150".
    private static long ShownNumber(string key)
    {
        string? shown = SettingsCatalog
            .All.Single(setting => setting.Key == key)
            .Default?.GetValue<string>();
        Match match = Regex.Match(shown ?? string.Empty, @"\d+");
        Assert.True(
            match.Success,
            $"The catalog fact {key} shows \"{shown}\", which has no number to compare with Bicep."
        );
        return long.Parse(match.Value, CultureInfo.InvariantCulture);
    }

    private static void AssertSame(string key, string bicepFile, string name)
    {
        long shown = ShownNumber(key);
        long real = BicepNumberOrFail(bicepFile, name);
        Assert.True(
            shown == real,
            $"{key} shows {shown} but {bicepFile} {name} is {real}. Change the catalog fact in SettingsCatalog.cs to match Bicep."
        );
    }

    [Fact]
    public void FunctionsMemoryShownMatchesTheFunctionAppBicep() =>
        AssertSame(
            "Nasha:About:FunctionsMemory",
            FunctionApp,
            "instanceMemoryMB"
        );

    [Fact]
    public void MonthlyBudgetShownMatchesTheMainBicep() =>
        AssertSame("Nasha:About:MonthlyBudget", Main, "budgetAmount");

    [Fact]
    public void EgressAlertShownMatchesTheMainBicep() =>
        AssertSame("Nasha:About:EgressAlert", Main, "egressAlertGb");

    [Fact]
    public void EgressAlertShownMatchesTheStorageBicep() =>
        AssertSame("Nasha:About:EgressAlert", Storage, "egressAlertGb");

    [Fact]
    public void EgressAlertInMainAndStorageBicepAgree()
    {
        long inMain = BicepNumberOrFail(Main, "egressAlertGb");
        long inStorage = BicepNumberOrFail(Storage, "egressAlertGb");
        Assert.True(
            inMain == inStorage,
            $"egressAlertGb is {inMain} in {Main} but {inStorage} in {Storage}; the two defaults must match."
        );
    }

    [Fact]
    public void CosmosThroughputShownMatchesTheSharedDatabaseThroughputInBicep() =>
        AssertSame(
            "Nasha:About:CosmosThroughput",
            Cosmos,
            "freeTierThroughput"
        );

    [Theory]
    [InlineData(FunctionApp, "instanceMemoryMB")]
    [InlineData(Main, "budgetAmount")]
    [InlineData(Main, "egressAlertGb")]
    [InlineData(Storage, "egressAlertGb")]
    [InlineData(Cosmos, "freeTierThroughput")]
    public void EveryBicepValueTheseTestsReadIsStillThere(
        string bicepFile,
        string name
    ) =>
        Assert.True(
            BicepNumber(bicepFile, name) is not null,
            $"{bicepFile} has no `{name}` with a plain number; it was renamed or removed."
        );
}
