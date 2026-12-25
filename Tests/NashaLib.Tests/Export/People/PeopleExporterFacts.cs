/*
 * Module Name
 *
 *      PeopleExporterFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 6
 *
 * Abstract
 *
 *      Facts about the readable people files: JSON summaries, GPX per Leg,
 *      exact positions, one read of the store, and verify.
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
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Export;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Readings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class PeopleExporterFacts : IDisposable
{
    private const string Vessel = "nasha";

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        25,
        10,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _legStart = new(
        2026,
        11,
        3,
        8,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly AuditStamp _stamp = new("u1", _now, "u1", _now);

    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        $"nasha-people-{Guid.NewGuid():N}"
    );

    public PeopleExporterFacts() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class FakeSource(
        string container,
        IReadOnlyList<JsonObject> documents
    ) : IExportDocumentSource
    {
        public int Reads { get; private set; }

        public string ContainerName => container;

        public Task<int> CountAsync(string vesselId, CancellationToken token) =>
            Task.FromResult(documents.Count);

        public async IAsyncEnumerable<ExportDocument> ReadAsync(
            string vesselId,
            [EnumeratorCancellation] CancellationToken token
        )
        {
            Reads++;
            foreach (JsonObject document in documents)
            {
                yield return new ExportDocument(
                    document["id"]!.ToString(),
                    document["type"]!.ToString(),
                    document.ToJsonString()
                );
            }

            await Task.CompletedTask;
        }
    }

    private static Segment Leg(DateTimeOffset start, DateTimeOffset end) =>
        new(
            Vessel,
            SegmentKind.Leg,
            start,
            end,
            new GeoPoint(26.123456789, -80.123456789),
            new GeoPoint(25.5, -80.25),
            3,
            18520,
            18000,
            3600,
            0,
            2.5,
            4,
            90,
            0,
            0,
            false
        )
        {
            StartTimeZone = "America/New_York",
            EndTimeZone = "America/New_York",
        };

    private static JsonObject GpsFixDoc(
        DateTimeOffset time,
        double lat,
        double lon,
        bool valid = true
    ) =>
        JsonNode
            .Parse(
                GpsFixDocument
                    .From(
                        new GpsFix(
                            Vessel,
                            "garmin",
                            GpsFixSourceKind.Push,
                            time.ToUnixTimeMilliseconds().ToString(),
                            time,
                            lat,
                            lon,
                            valid
                        )
                    )
                    .ToJson()
            )!
            .AsObject();

    private static List<IExportDocumentSource> Sources(out FakeSource telemetry)
    {
        PersonRecord anna = new(
            "00000000-0000-4000-8000-0000000000a1",
            "Anna Example",
            "anna@example.org",
            ["crew"],
            _now
        );
        Project project = new(
            "p1",
            Vessel,
            "Replace the anchor light",
            "Bulb and lens",
            "Electrical",
            ProjectPriority.High,
            ProjectStatus.Active,
            null,
            _now,
            null,
            _now.AddDays(7),
            new ProjectMoney(250m),
            _stamp
        )
        {
            AssignedTo = anna.Id,
        };
        Project job = new(
            "p2",
            Vessel,
            "Change the engine oil",
            null,
            "Engine",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            _now.AddDays(30),
            null,
            _stamp
        )
        {
            Kind = ProjectKind.Maintenance,
            Maintenance = new MaintenanceInfo("series-1")
            {
                RepeatDays = 365,
                MeterId = "port-engine-hours",
                DoneReading = 120.5m,
            },
        };
        Project gone = project with { Id = "p3", Title = "Being deleted" };
        JsonObject goneDoc = CosmosDocumentMapping.ToDocument(gone);
        goneDoc["deleting"] = true;
        goneDoc["deleteIfMatch"] = "\"x\"";
        ProjectTask task = new(
            "t1",
            Vessel,
            "p1",
            "Buy the bulb",
            ProjectTaskStatus.Done,
            null,
            anna.Id,
            "At the chandler",
            _stamp
        );
        ProjectNote note = new(
            "n1",
            Vessel,
            "p1",
            "Bulb bought",
            _now,
            [
                new NoteAttachment(
                    "a1",
                    NoteAttachmentKind.Document,
                    "receipt.pdf",
                    "application/pdf",
                    1234,
                    true,
                    NoteAttachmentStatus.Ready
                ),
            ],
            Role.Owner,
            _stamp
        )
        {
            Cost = 12.5m,
        };
        Segment leg = Leg(_legStart, _legStart.AddHours(1));
        Segment emptyLeg = Leg(_legStart.AddDays(2), _legStart.AddDays(2));
        Segment stay = leg with
        {
            Kind = SegmentKind.Stay,
            Start = _legStart.AddHours(1),
            End = _legStart.AddDays(1),
            StayKind = StayKind.Marina,
            StayKindSource = ValueSource.Owner,
            Place = "Fort Lauderdale",
            PlaceSource = ValueSource.Detected,
            Country = "US",
            Centre = new GeoPoint(25.5, -80.25),
            RadiusM = 50,
            AvgSogMps = null,
            MaxSogMps = null,
            AvgCourseDegTrue = null,
        };
        List<JsonObject> logbook =
        [
            CosmosDocumentMapping.ToDocument(anna),
            CosmosDocumentMapping.ToDocument(project),
            CosmosDocumentMapping.ToDocument(job),
            goneDoc,
            CosmosDocumentMapping.ToDocument(task),
            CosmosDocumentMapping.ToDocument(note),
            SegmentDocument.ToDocument(leg),
            SegmentDocument.ToDocument(stay),
            SegmentDocument.ToDocument(emptyLeg),
        ];
        ReadingSeries series = new(
            Vessel,
            "port-engine-hours",
            "Port engine hours",
            SeriesKind.Counter,
            "h",
            _now
        )
        {
            Latest = new LatestReading(120.5, _now, ReadingSource.Manual, null),
        };
        Post journal = new(
            "j1",
            Vessel,
            PostKinds.Journal,
            PostState.Published,
            """
            {"type":"doc","content":[
              {"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"Day 1"}]},
              {"type":"paragraph","content":[{"type":"text","text":"Left the dock."}]}]}
            """,
            PostAudience.Crew,
            [],
            _now,
            "u1",
            _now,
            "u1"
        )
        {
            PublishedAt = _now,
            PublishedBy = "u1",
        };
        Post blog = journal with { PostId = "b1", Kind = PostKinds.Blog };
        telemetry = new FakeSource(
            "telemetry",
            [
                GpsFixDoc(_legStart.AddMinutes(1), 26.123456789, -80.123456789),
                GpsFixDoc(_legStart.AddMinutes(30), 26.0, -80.1),
                GpsFixDoc(_legStart.AddMinutes(45), 10.0, 10.0, valid: false),
                GpsFixDoc(_legStart.AddHours(1), 25.5, -80.25),
                GpsFixDoc(_legStart.AddHours(5), 25.4, -80.2),
            ]
        );
        return
        [
            new FakeSource("logbook", logbook),
            new FakeSource(
                "readings",
                [ReadingDocumentMapping.ToDocument(series)]
            ),
            new FakeSource(
                "content",
                [
                    PostDocumentMapping.ToDocument(journal),
                    PostDocumentMapping.ToDocument(blog),
                ]
            ),
            telemetry,
        ];
    }

    private ExportContext Context(string? onlyPart = null) =>
        new()
        {
            Folder = _folder,
            VesselId = Vessel,
            Environment = NashaEnvironment.Local,
            Clock = TimeProvider.System,
            Actor = "test",
            Out = new StringWriter(),
            OnlyPart = onlyPart,
        };

    private async Task<(ArchiveManifest Manifest, Result Result)> RunAsync(
        IEnumerable<IExportDocumentSource> sources,
        ExportContext? context = null
    )
    {
        ArchiveManifestBuilder builder = new(Vessel, "local", _now);
        Result result = await new PeopleExporter(sources).ExportAsync(
            context ?? Context(),
            builder,
            CancellationToken.None
        );
        return (builder.Build(_now), result);
    }

    private JsonArray Read(string relative) =>
        JsonNode
            .Parse(File.ReadAllText(Path.Combine(_folder, "people", relative)))!
            .AsArray();

    [Fact]
    public async Task EveryFileIsMadeAndHoldsEveryRecord()
    {
        (ArchiveManifest manifest, Result result) = await RunAsync(
            Sources(out _)
        );

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(
            [
                "people/gps-fixes.json",
                "people/journal/j1.md",
                "people/logbook-projects.json",
                "people/maintenance-jobs.json",
                "people/passages.json",
                "people/people.json",
                "people/readings-series.json",
                "people/tracks/2026-11-03-leg-"
                    + _legStart.ToUnixTimeMilliseconds()
                    + ".gpx",
                "people/tracks/2026-11-05-leg-"
                    + _legStart.AddDays(2).ToUnixTimeMilliseconds()
                    + ".gpx",
            ],
            manifest.People.Keys.ToArray()
        );
        JsonArray projects = Read("logbook-projects.json");
        Assert.Equal(["p1", "p2"], projects.Select(p => p!["id"]!.ToString()));
        JsonNode p1 = projects[0]!;
        Assert.Equal("Anna Example", p1["assignedToName"]!.ToString());
        Assert.Equal(12.5m, p1["spent"]!.GetValue<decimal>());
        Assert.Equal(250m, p1["budget"]!.GetValue<decimal>());
        Assert.Equal("Buy the bulb", p1["tasks"]![0]!["name"]!.ToString());
        Assert.Equal(
            "receipt.pdf",
            p1["notes"]![0]!["attachments"]![0]!["fileName"]!.ToString()
        );
        JsonNode job = Read("maintenance-jobs.json").Single()!;
        Assert.Equal("series-1", job["seriesId"]!.ToString());
        Assert.Equal("port-engine-hours", job["meterId"]!.ToString());
        Assert.Equal(120.5m, job["doneReading"]!.GetValue<decimal>());
        JsonNode series = Read("readings-series.json").Single()!;
        Assert.Equal("port-engine-hours", series["id"]!.ToString());
        Assert.Equal(120.5, series["latestValue"]!.GetValue<double>());
        Assert.Equal(
            "anna@example.org",
            Read("people.json").Single()!["email"]!.ToString()
        );
        Assert.Equal(5, Read("gps-fixes.json").Count);
    }

    [Fact]
    public async Task APassageListsEveryLegAndStayWithExactPositions()
    {
        await RunAsync(Sources(out _));

        JsonArray passages = Read("passages.json");

        Assert.Equal(
            ["Leg", "Stay", "Leg"],
            passages.Select(p => p!["kind"]!.ToString())
        );
        JsonNode first = passages[0]!;
        Assert.Equal(10, first["distanceNm"]!.GetValue<double>());
        Assert.Equal("America/New_York", first["startTimeZone"]!.ToString());
        Assert.Equal(
            26.123456789,
            first["startPosition"]!["latitude"]!.GetValue<double>()
        );
        Assert.Equal("Fort Lauderdale", passages[1]!["place"]!.ToString());
        Assert.Equal("US", passages[1]!["country"]!.ToString());
    }

    [Fact]
    public async Task GpsFixesKeepTheirExactPositionsAndInvalidOnesAreMarked()
    {
        await RunAsync(Sources(out _));

        JsonArray gpsFixes = Read("gps-fixes.json");

        Assert.Equal(
            26.123456789,
            gpsFixes[0]!["latitude"]!.GetValue<double>()
        );
        Assert.Equal(
            -80.123456789,
            gpsFixes[0]!["longitude"]!.GetValue<double>()
        );
        Assert.Equal(
            "2026-11-03T08:01:00.000Z",
            gpsFixes[0]!["time"]!.ToString()
        );
        Assert.False(gpsFixes[2]!["valid"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EachLegGetsOneGpxTrackOfItsValidGpsFixesAndAnEmptyLegIsEmpty()
    {
        await RunAsync(Sources(out _));

        string tracks = Path.Combine(_folder, "people", "tracks");
        string[] files = Directory.GetFiles(tracks);
        XNamespace gpx = GpxWriter.Namespace;
        XDocument leg = XDocument.Load(
            Path.Combine(
                tracks,
                $"2026-11-03-leg-{_legStart.ToUnixTimeMilliseconds()}.gpx"
            )
        );
        XDocument empty = XDocument.Load(
            Path.Combine(
                tracks,
                $"2026-11-05-leg-{_legStart.AddDays(2).ToUnixTimeMilliseconds()}.gpx"
            )
        );

        Assert.Equal(2, files.Length);
        Assert.Equal(gpx + "gpx", leg.Root!.Name);
        Assert.Equal("1.1", leg.Root.Attribute("version")!.Value);
        List<XElement> points = leg.Descendants(gpx + "trkpt").ToList();
        Assert.Equal(3, points.Count);
        Assert.Equal("26.123456789", points[0].Attribute("lat")!.Value);
        Assert.Equal("-80.123456789", points[0].Attribute("lon")!.Value);
        Assert.Equal(
            "2026-11-03T08:01:00.000Z",
            points[0].Element(gpx + "time")!.Value
        );
        // The GPS fix exactly on the Leg's end is included; the invalid one
        // and the one hours later are not.
        Assert.Equal(
            "2026-11-03T09:00:00.000Z",
            points[2].Element(gpx + "time")!.Value
        );
        Assert.Empty(leg.Descendants(gpx + "extensions"));
        Assert.Single(empty.Descendants(gpx + "trkseg"));
        Assert.Empty(empty.Descendants(gpx + "trkpt"));
    }

    [Fact]
    public async Task OnlyJournalPostsBecomeMarkdown()
    {
        await RunAsync(Sources(out _));

        string markdown = File.ReadAllText(
            Path.Combine(_folder, "people", "journal", "j1.md")
        );

        Assert.False(
            File.Exists(Path.Combine(_folder, "people", "journal", "b1.md"))
        );
        Assert.Contains(
            "## Day 1\n\nLeft the dock.\n",
            markdown,
            StringComparison.Ordinal
        );
        Assert.StartsWith(
            "<!-- j1: Published, Crew,",
            markdown,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AJsonFileIsTwoSpaceIndentedWithLfAndOneTrailingNewline()
    {
        await RunAsync(Sources(out _));

        string text = File.ReadAllText(
            Path.Combine(_folder, "people", "people.json")
        );

        Assert.StartsWith(
            "[\n  {\n    \"id\":",
            text,
            StringComparison.Ordinal
        );
        Assert.EndsWith("}\n]\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', text);
    }

    [Fact]
    public async Task TheFilesAreOwnerOnlyWhereTheSystemSupportsIt()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await RunAsync(Sources(out _));

        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(Path.Combine(_folder, "people", "people.json"))
        );
    }

    [Fact]
    public async Task AnArchiveWithDataFilesIsNotReadFromTheStoreAgain()
    {
        List<IExportDocumentSource> sources = Sources(out FakeSource telemetry);
        Directory.CreateDirectory(Path.Combine(_folder, "data"));
        File.WriteAllText(
            Path.Combine(_folder, "data", "telemetry.ndjson"),
            ""
        );
        await File.WriteAllLinesAsync(
            Path.Combine(_folder, "data", "telemetry.ndjson"),
            await ReadLinesAsync(telemetry)
        );
        int before = telemetry.Reads;

        (_, Result result) = await RunAsync(sources);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(before, telemetry.Reads);
        Assert.Equal(5, Read("gps-fixes.json").Count);
    }

    [Fact]
    public async Task TheDeletingProjectIsLeftOutAndNoManifestIsFilledWhenAlone()
    {
        (ArchiveManifest manifest, Result result) = await RunAsync(
            Sources(out _),
            Context(onlyPart: "people")
        );

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Empty(manifest.People);
        JsonArray projects = JsonNode
            .Parse(
                File.ReadAllText(Path.Combine(_folder, "logbook-projects.json"))
            )!
            .AsArray();
        Assert.DoesNotContain(projects, p => p!["id"]!.ToString() == "p3");
        Assert.False(Directory.Exists(Path.Combine(_folder, "people")));
    }

    [Fact]
    public async Task ADocumentTheReadersRefuseStopsTheExportAndNamesIt()
    {
        List<IExportDocumentSource> sources = Sources(out _);
        JsonObject bad = SegmentDocument.ToDocument(
            Leg(_legStart, _legStart.AddHours(1)) with
            {
                VesselId = "other",
            }
        );
        sources[0] = new FakeSource("logbook", [bad]);

        (_, Result result) = await RunAsync(sources);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("people files could not be made", result.Error.Message);
    }

    [Fact]
    public async Task AMissingSourceForAContainerStopsTheExportAndNamesIt()
    {
        (_, Result result) = await RunAsync([]);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(
            "No document source for the logbook",
            result.Error.Message
        );
    }

    [Fact]
    public async Task VerifyAcceptsTheFilesAndRefusesAChangedByteAMissingFileAndAnExtraFile()
    {
        (ArchiveManifest manifest, _) = await RunAsync(Sources(out _));
        PeopleExporter exporter = new([]);
        VerifyContext verify = new()
        {
            Folder = _folder,
            Manifest = manifest,
            Out = new StringWriter(),
        };

        PartVerifyResult ok = await exporter.VerifyAsync(
            verify,
            CancellationToken.None
        );
        File.AppendAllText(Path.Combine(_folder, "people", "people.json"), " ");
        File.Delete(Path.Combine(_folder, "people", "passages.json"));
        File.WriteAllText(Path.Combine(_folder, "people", "stray.txt"), "x");
        PartVerifyResult bad = await exporter.VerifyAsync(
            verify,
            CancellationToken.None
        );

        Assert.True(ok.Ok);
        Assert.False(bad.Ok);
        Assert.Contains(
            "people/people.json does not match the manifest's SHA-256.",
            bad.Problems
        );
        Assert.Contains("people/passages.json is missing.", bad.Problems);
        Assert.Contains(
            "people/stray.txt is not in the manifest.",
            bad.Problems
        );
    }

    [Fact]
    public async Task TwoExportsOfTheSameDataAreByteIdentical()
    {
        (ArchiveManifest first, _) = await RunAsync(Sources(out _));
        (ArchiveManifest second, _) = await RunAsync(Sources(out _));

        Assert.Equal(
            first.People.Select(pair => (pair.Key, pair.Value.Sha256)),
            second.People.Select(pair => (pair.Key, pair.Value.Sha256))
        );
    }

    private static async Task<string[]> ReadLinesAsync(FakeSource source)
    {
        List<string> lines = [];
        await foreach (
            ExportDocument document in source.ReadAsync(
                Vessel,
                CancellationToken.None
            )
        )
        {
            lines.Add(document.Json);
        }

        return [.. lines];
    }
}
