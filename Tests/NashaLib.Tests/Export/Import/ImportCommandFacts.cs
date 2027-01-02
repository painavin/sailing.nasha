/*
 * Module Name
 *
 *      ImportCommandFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
 *
 * Abstract
 *
 *      The import verb's arguments: the parts it takes, the parts it
 *      refuses, and the warning for the Memory provider.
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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportCommandFacts
{
    private static ImportCommand Command(
        ImportRig rig,
        string? provider = null
    ) =>
        new(
            rig.Runner,
            rig.Console,
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            ),
            Options.Create(new ProductionGuardOptions()),
            Options.Create(new StorageOptions { Provider = provider })
        );

    private static ImportCommandOptions Local() =>
        new() { Environment = NashaEnvironment.Local };

    [Fact]
    public async Task The_people_formats_are_no_part_to_import()
    {
        Result result = await Command(new ImportRig())
            .RunAsync(["people", "x"], Local(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("\"people\" is not a part", result.Error.Message);
    }

    [Fact]
    public async Task An_unknown_part_is_refused()
    {
        Result result = await Command(new ImportRig())
            .RunAsync(["basemap", "x"], Local(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains(
            "\"basemap\" is not a part to import",
            result.Error.Message
        );
    }

    [Fact]
    public async Task A_file_alone_imports_the_whole_archive_and_memory_warns()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] =
                [
                    """{"id":"project:p1","type":"project","vesselId":"nasha"}""",
                ],
            }
        );
        ImportRig rig = new();

        Result result = await Command(rig)
            .RunAsync([archive.Path], Local(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("Memory storage provider forgets", rig.Output);
        Assert.Contains("new       1", rig.Output);
    }

    [Fact]
    public async Task People_map_writes_the_file_and_lists_who_matched()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] =
                [
                    """{"id":"person:old-1","type":"person","vesselId":"nasha","objectId":"old-1","displayName":"Anna","email":"anna@example.org"}""",
                    """{"id":"person:old-2","type":"person","vesselId":"nasha","objectId":"old-2","displayName":"Ben"}""",
                    """{"id":"project:p1","type":"project","vesselId":"nasha"}""",
                ],
            }
        );
        ImportRig rig = new();
        string output = archive.Path + ".map.json";
        PeopleMapCommand command = new(
            InMemoryArchiveFiles.Shared,
            new ArchiveVerifier(),
            new FixedDirectory([
                new PortalPerson("new-1", "Anna", [], "anna@example.org"),
            ]),
            rig.Console
        );

        Result result = await command.RunAsync(
            archive.Path,
            output,
            CancellationToken.None
        );

        Assert.True(result.IsSuccess);
        PersonMapFile map = JsonSerializer.Deserialize<PersonMapFile>(
            await File.ReadAllTextAsync(output),
            ArchiveJson.Options
        )!;
        Assert.Equal("nasha-person-map", map.Format);
        Assert.Equal(
            [("old-1", "new-1"), ("old-2", null)],
            map.Entries.Select(entry => (entry.OldId, entry.NewId))
        );
        Assert.Contains(
            "matched    Anna (anna@example.org) by email",
            rig.Output
        );
        Assert.Contains(
            "no match   Ben (no email): their work stays on the old id",
            rig.Output
        );
        Assert.Contains("1 matched, 1 not", rig.Output);
    }

    private sealed class FixedDirectory(IReadOnlyList<PortalPerson> people)
        : IPeopleDirectory
    {
        public Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult(people);
    }
}
