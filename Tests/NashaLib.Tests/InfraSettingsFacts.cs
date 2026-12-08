/*
 * Module Name
 *
 *      InfraSettingsFacts.cs
 *
 * Abstract
 *
 *      Pins the Owner's data roles in Infra/ (deploy runbook §3): optional, least-privilege, and no identifier committed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace NashaLib.Tests;

public class InfraSettingsFacts
{
    static string InfraPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.Directory.Exists(Path.Combine(dir.FullName, "Infra", "modules")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(new[] { dir!.FullName, "Infra" }.Concat(parts).ToArray());
    }

    static string Read(params string[] parts) => File.ReadAllText(InfraPath(parts));

    [Theory]
    [InlineData("main.bicep")]
    [InlineData("modules", "cosmos.bicep")]
    [InlineData("modules", "storage.bicep")]
    public void OwnerPrincipalIdDefaultsToEmpty(params string[] file)
    {
        Assert.Matches(new Regex(@"^param ownerPrincipalId string = ''$", RegexOptions.Multiline), Read(file));
    }

    [Fact]
    public void MainPassesTheOwnerToBothModules()
    {
        var main = Read("main.bicep");

        Assert.Equal(2, Regex.Matches(main, @"ownerPrincipalId: ownerPrincipalId").Count);
    }

    [Fact]
    public void CosmosOwnerRoleIsConditionalAndScopedToTheDatabase()
    {
        var cosmos = Read("modules", "cosmos.bicep");
        var block = cosmos[cosmos.IndexOf("resource ownerDataRole", StringComparison.Ordinal)..];

        Assert.Contains("= if (!empty(ownerPrincipalId))", block, StringComparison.Ordinal);
        Assert.Contains("scope: '${account.id}/dbs/${database.name}'", block, StringComparison.Ordinal);
        Assert.Contains("guid(account.id, ownerPrincipalId, dataContributorRoleId)", block, StringComparison.Ordinal);
        Assert.Contains("00000000-0000-0000-0000-000000000002", cosmos, StringComparison.Ordinal);
    }

    [Fact]
    public void StorageOwnerRoleIsConditionalAndScopedToTheAuditContainer()
    {
        var storage = Read("modules", "storage.bicep");
        var block = storage[storage.IndexOf("resource ownerAuditRole", StringComparison.Ordinal)..];

        Assert.Contains("= if (!empty(ownerPrincipalId))", block, StringComparison.Ordinal);
        Assert.Contains("scope: auditContainer", block, StringComparison.Ordinal);
        Assert.Contains("principalType: 'User'", block, StringComparison.Ordinal);
        Assert.Contains("guid(auditContainer.id, ownerPrincipalId, blobDataContributorRoleId)", block, StringComparison.Ordinal);
        Assert.Contains("ba92f5b4-2d11-453d-a403-e96b0029c9fe", storage, StringComparison.Ordinal);
    }

    [Fact]
    public void ProdParametersReadTheOwnerFromTheEnvironmentWithAnEmptyFallback()
    {
        Assert.Contains(
            "param ownerPrincipalId = readEnvironmentVariable('NASHA_OWNER_OBJECT_ID', '')",
            Read("main.prod.bicepparam"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void NoIdentifierOfOursIsCommittedInTheOwnerFiles()
    {
        var uuid = new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        var files = new[] { new[] { "main.bicep" }, new[] { "modules", "cosmos.bicep" }, new[] { "modules", "storage.bicep" } };

        foreach (var file in files)
        {
            // Only built-in role definition ids (named on a role line) may be GUIDs; a subscription, tenant or object id may not.
            var strays = Read(file).Split('\n').Where(line => uuid.IsMatch(line) && !line.Contains("role", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(strays);
        }

        Assert.DoesNotMatch(uuid, Read("main.prod.bicepparam"));
    }
}
