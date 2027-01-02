/*
 * Module Name
 *
 *      ExportCatalogFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4.1
 *      docs/architecture/export/export-and-backups.md section 8
 *
 * Abstract
 *
 *      The catalog against Bicep (a container declared there and not listed
 *      fails), the Owner's read role, and the privacy rule that the export
 *      never goes through the public routes or the zone trimming.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed partial class ExportCatalogFacts
{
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
            "The repository root is not above the test assembly."
        );
    }

    [GeneratedRegex(
        @"^param\s+(?<name>\w+)\s+string\s*=\s*'(?<value>[^']*)'",
        RegexOptions.Multiline
    )]
    private static partial Regex StringParam();

    // The names of the resources of one type, with a `param` default
    // resolved.
    private static List<string> Declared(string bicepFile, string type)
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), bicepFile));
        Dictionary<string, string> parameters = StringParam()
            .Matches(text)
            .ToDictionary(
                match => match.Groups["name"].Value,
                match => match.Groups["value"].Value
            );
        List<string> names = [];
        MatchCollection found = Regex.Matches(
            text,
            @"^resource\s+\w+\s+'"
                + Regex.Escape(type)
                + @"@[^']+'[^\n]*\{\s*\n(?<body>(?:.*\n)*?)\}\s*$",
            RegexOptions.Multiline
        );
        foreach (Match match in found)
        {
            Match name = Regex.Match(
                match.Groups["body"].Value,
                @"^\s{2}name:\s*(?:'(?<literal>[^']+)'|(?<param>\w+))\s*$",
                RegexOptions.Multiline
            );
            Assert.True(name.Success, $"A {type} in {bicepFile} has no name.");
            names.Add(
                name.Groups["literal"].Success
                    ? name.Groups["literal"].Value
                    : parameters[name.Groups["param"].Value]
            );
        }

        return names;
    }

    [Fact]
    public void EveryCosmosContainerInBicepIsInTheCatalog()
    {
        List<string> declared = Declared(
            "Infra/modules/cosmos.bicep",
            "Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers"
        );

        Assert.Equal(
            ["audit", "content", "logbook", "readings", "telemetry"],
            declared.Order()
        );
        foreach (string name in declared)
        {
            Assert.True(
                ExportCatalog.Find(CatalogStore.Cosmos, name) is not null,
                $"Cosmos container {name} is declared in Bicep and not in ExportCatalog."
            );
        }
    }

    [Fact]
    public void EveryBlobContainerAndQueueInBicepIsInTheCatalog()
    {
        List<string> blobs = Declared(
            "Infra/modules/storage.bicep",
            "Microsoft.Storage/storageAccounts/blobServices/containers"
        );
        List<string> queues = Declared(
            "Infra/modules/storage.bicep",
            "Microsoft.Storage/storageAccounts/queueServices/queues"
        );

        Assert.Equal(
            ["app-package", "audit", "basemap", "media", "raw", "site"],
            blobs.Order()
        );
        Assert.Equal(
            ["process-requests", "process-requests-poison"],
            queues.Order()
        );
        foreach (string name in blobs)
        {
            Assert.True(
                ExportCatalog.Find(CatalogStore.Blob, name) is not null,
                $"Blob container {name} is declared in Bicep and not in ExportCatalog."
            );
        }

        foreach (string name in queues)
        {
            Assert.True(
                ExportCatalog.Find(CatalogStore.Queue, name) is not null,
                $"Queue {name} is declared in Bicep and not in ExportCatalog."
            );
        }
    }

    [Fact]
    public void EveryCatalogEntryIsDeclaredInBicepAndEachExclusionHasAReason()
    {
        HashSet<string> declared =
        [
            .. Declared(
                    "Infra/modules/cosmos.bicep",
                    "Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers"
                )
                .Select(name => "cosmos:" + name),
            .. Declared(
                    "Infra/modules/storage.bicep",
                    "Microsoft.Storage/storageAccounts/blobServices/containers"
                )
                .Select(name => "blob:" + name),
            .. Declared(
                    "Infra/modules/storage.bicep",
                    "Microsoft.Storage/storageAccounts/queueServices/queues"
                )
                .Select(name => "queue:" + name),
        ];

        // The Functions host makes its own containers; Bicep never lists them.
        foreach (
            ExportCatalogEntry entry in ExportCatalog.Entries.Where(entry =>
                !entry.Name.StartsWith(
                    "azure-webjobs-",
                    StringComparison.Ordinal
                )
            )
        )
        {
            Assert.Contains(
                $"{entry.Store.ToString().ToLowerInvariant()}:{entry.Name}",
                declared
            );
            Assert.Equal(
                !entry.Included,
                !string.IsNullOrWhiteSpace(entry.Reason)
            );
        }
    }

    [Fact]
    public void TheDownloadedAndTheAuditContainersAreExcluded()
    {
        Assert.Equal(
            [
                "app-package",
                "audit",
                "azure-webjobs-hosts",
                "azure-webjobs-secrets",
                "basemap",
            ],
            ExportCatalog
                .Entries.Where(entry =>
                    entry.Store == CatalogStore.Blob && !entry.Included
                )
                .Select(entry => entry.Name)
                .Order()
        );
        Assert.Equal(
            ["media", "raw", "site"],
            ExportCatalog.Included(CatalogStore.Blob).Order()
        );
    }

    [Fact]
    public void TheAuditBlobsTravelThroughTheAuditPartNotTheFilesPart()
    {
        ExportCatalogEntry audit = ExportCatalog.Find(
            CatalogStore.Blob,
            "audit"
        )!;

        Assert.False(audit.Included);
        Assert.Contains("audit part", audit.Reason);
    }

    [Fact]
    public void TheCosmosAuditIndexIsAnExcludedCopyOfTheBlobs()
    {
        Assert.Equal(
            ["audit"],
            ExportCatalog
                .Entries.Where(entry =>
                    entry.Store == CatalogStore.Cosmos && !entry.Included
                )
                .Select(entry => entry.Name)
        );
        Assert.Equal(
            ["content", "logbook", "readings", "telemetry"],
            ExportCatalog.Included(CatalogStore.Cosmos).Order()
        );
    }

    [Fact]
    public void TheOwnerCanReadTheAccountForTheExport()
    {
        string text = File.ReadAllText(
            Path.Combine(RepoRoot(), "Infra/modules/storage.bicep")
        );

        Assert.Contains("2a2b9908-6ea1-4ae2-8e65-a410df84e7d1", text);
        Assert.Contains("scope: account", text);
    }

    [Fact]
    public void TheOwnerCanWriteMediaAndRawForTheImport()
    {
        string text = File.ReadAllText(
            Path.Combine(RepoRoot(), "Infra/modules/storage.bicep")
        );

        Assert.Contains("scope: mediaContainer", text);
        Assert.Contains("scope: rawContainer", text);
        Assert.Contains("ba92f5b4-2d11-453d-a403-e96b0029c9fe", text);
    }

    [Fact]
    public void TheExportNeverUsesThePublicRoutesOrTheZoneTrimming()
    {
        string export = Path.Combine(RepoRoot(), "Libs/NashaLib/Export");
        string[] forbidden =
        [
            "IPositionZones",
            "PrivacyZone",
            "GpsFixPrivacy",
            "PublicPassages",
            "/api/public",
            "PublicDelay",
        ];

        foreach (
            string path in Directory.EnumerateFiles(
                export,
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            string text = File.ReadAllText(path);
            foreach (string word in forbidden)
            {
                Assert.False(
                    text.Contains(word, StringComparison.Ordinal),
                    $"{Path.GetRelativePath(export, path)} mentions {word}: the export is the Owner's own copy, never trimmed."
                );
            }
        }
    }

    [Fact]
    public void TheCheckScriptRefusesATrackedSqliteFile()
    {
        string script = File.ReadAllText(
            Path.Combine(RepoRoot(), "scripts/check.sh")
        );

        Assert.Contains("'*.sqlite' '*.db'", script);
        Assert.Contains("git -C \"$CHECK_ROOT\" ls-files", script);
        Assert.Matches(
            @"check_dotnet\(\) \{\s+cd ""\$CHECK_ROOT""\s+check_no_tracked_archive",
            script
        );
    }
}
