/*
 * Module Name
 *
 *      ImportGarminCommand.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      "NashaApp tracking import-garmin": loads a Garmin MapShare KML export
 *      into the hot telemetry store. A dry run unless --apply; prints counts
 *      only, never a position, device id or message. Parses the KML and prints;
 *      validation, dedupe, writing, the raw file and the audit entry are the
 *      ingest core's.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking.Sources.Garmin;

namespace NashaLib.Tracking;

public sealed class ImportGarminOptions(string file)
{
    public const string DefaultSource = "inreach-1";

    public string File { get; } =
        file ?? throw new ArgumentNullException(nameof(file));

    public bool Apply { get; set; }

    public string Source { get; set; } = DefaultSource;

    public string VesselId { get; set; } = Vessels.Nasha;

    // GPS fixes before this are left out; null keeps everything.
    public DateTimeOffset? Since { get; set; }
}

internal sealed class ImportGarminCommand(
    IGpsFixIngest ingest,
    INashaConsole console
)
{
    public const string VerbName = "import-garmin";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> file = new("--file")
        {
            Description = "The Garmin MapShare KML export.",
            Required = true,
        };
        Option<string> source = new("--source")
        {
            Description = "The source name stored on each GPS fix.",
            DefaultValueFactory = _ => ImportGarminOptions.DefaultSource,
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Option<DateTimeOffset?> since = new("--since")
        {
            Description =
                "Only GPS fixes at or after this UTC time, for example 2025-01-01T00:00:00Z.",
            CustomParser = result =>
            {
                string? text =
                    result.Tokens.Count == 1 ? result.Tokens[0].Value : null;
                if (
                    DateTimeOffset.TryParseExact(
                        text,
                        "yyyy-MM-dd'T'HH:mm:ss'Z'",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal
                            | DateTimeStyles.AdjustToUniversal,
                        out DateTimeOffset parsed
                    )
                )
                {
                    return parsed;
                }

                result.AddError(
                    "--since must be a UTC time like 2025-01-01T00:00:00Z."
                );
                return null;
            },
        };
        Option<bool> apply = new("--apply")
        {
            Description = "Write the GPS fixes. Without it nothing is written.",
        };

        Command verb = new(
            VerbName,
            "Import Garmin inReach GPS fixes from a MapShare KML file (dry run unless --apply)."
        )
        {
            file,
            source,
            vessel,
            since,
            apply,
        };
        cli.SetVerbAction<ImportGarminCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new ImportGarminOptions(parseResult.GetRequiredValue(file))
                    {
                        Apply = parseResult.GetValue(apply),
                        Source = parseResult.GetValue(source)
                            ?? ImportGarminOptions.DefaultSource,
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                        Since = parseResult.GetValue(since),
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        ImportGarminOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        string path = CliPaths.Expand(options.File);
        if (!File.Exists(path))
        {
            return Error.NotFound($"File not found: {path}");
        }

        GarminKmlResult parsed;
        byte[] kml;
        await using (
            FileStream stream = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true
            )
        )
        {
            using MemoryStream copy = new();
            await stream.CopyToAsync(copy, cancellationToken);
            kml = copy.ToArray();
        }

        using (MemoryStream content = new(kml, writable: false))
        {
            Result<GarminKmlResult> result = await GarminKmlParser.ParseAsync(
                content,
                new GarminKmlOptions(options.VesselId, options.Source),
                cancellationToken
            );
            if (result.IsFailure)
            {
                return result.Error;
            }

            parsed = result.Value;
        }

        // The whole file goes to the core as the raw payload, whatever --since
        // leaves out.
        GpsFixIngestRequest request = new(
            new SourceDescriptor(
                options.VesselId,
                options.Source,
                GpsFixSourceKind.Import
            ),
            parsed.GpsFixes,
            ImportActor.Id
        )
        {
            DryRun = !options.Apply,
            NotBefore = options.Since,
            RawPayload = new RawPayload(
                kml,
                "application/vnd.google-earth.kml+xml"
            )
            {
                FileName = Path.GetFileName(path),
            },
        };
        Result<GpsFixIngestResult> ingested = await ingest.IngestAsync(
            request,
            cancellationToken
        );
        if (ingested.IsFailure)
        {
            return ingested.Error;
        }

        GpsFixIngestResult outcome = ingested.Value;
        await ReportAsync(options, parsed, outcome);
        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Raw file: {kml.Length} bytes would be kept."
                )
            );
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write the GPS fixes."
            );
            return Result.Success();
        }

        CultureInfo number = CultureInfo.InvariantCulture;
        await console.Out.WriteLineAsync(
            $"Applied: {outcome.Written} GPS fix(es) written, {outcome.AlreadyStored + outcome.WriteDuplicates} already stored and left as they were."
        );
        if (outcome.RawPayloadName is { } rawName)
        {
            await console.Out.WriteLineAsync(
                string.Create(
                    number,
                    $"Raw file kept: {rawName} ({outcome.RawBytesKept} bytes{(outcome.RawPayloadCreated ? string.Empty : ", already stored")})."
                )
            );
        }

        if (outcome.LateGpsFixes > 0)
        {
            await console.Out.WriteLineAsync(
                string.Create(
                    number,
                    $"{outcome.LateGpsFixes} GPS fix(es) are older than the newest segment: tracking process does not reprocess them. Run tracking process --reprocess to include them."
                )
            );
        }

        if (outcome.Written > outcome.LateGpsFixes)
        {
            await console.Out.WriteLineAsync(
                "Run tracking process (it also brings the stats up to date) to bring the legs, passages and stats up to date."
            );
        }

        int sent = outcome.Written + outcome.WriteDuplicates;
        double perSecond =
            outcome.WriteElapsed > TimeSpan.Zero
                ? sent / outcome.WriteElapsed.TotalSeconds
                : 0;
        await console.Out.WriteLineAsync(
            string.Create(
                number,
                $"Write time: {outcome.WriteElapsed.TotalSeconds:0.0} s for {sent} GPS fix(es) sent, {perSecond:0.0} per second."
            )
        );
        return Result.Success();
    }

    private async Task ReportAsync(
        ImportGarminOptions options,
        GarminKmlResult parsed,
        GpsFixIngestResult outcome
    )
    {
        TextWriter output = console.Out;
        CultureInfo number = CultureInfo.InvariantCulture;
        await output.WriteLineAsync(
            options.Apply ? "Import summary" : "Dry run summary"
        );
        await output.WriteLineAsync(
            $"  Placemarks read: {parsed.PlacemarksRead}"
        );
        await output.WriteLineAsync($"  Skipped: {parsed.SkippedTotal}");
        foreach (
            (GarminSkipReason reason, int count) in parsed.Skipped.OrderBy(
                entry => entry.Key
            )
        )
        {
            await output.WriteLineAsync($"    {reason}: {count}");
        }

        await output.WriteLineAsync($"  Valid GPS fixes: {outcome.Received}");
        await output.WriteLineAsync(
            $"  Before --since: {outcome.RejectedFor(GpsFixRejectReason.BeforeCutoff)}"
        );
        await output.WriteLineAsync(
            $"  More than 15 minutes in the future: {outcome.RejectedFor(GpsFixRejectReason.InFuture)}"
        );
        await output.WriteLineAsync(
            $"  GPS fixes in range: {outcome.Accepted}"
        );
        if (outcome is { FirstGpsFix: { } first, LastGpsFix: { } last })
        {
            await output.WriteLineAsync(
                $"  First GPS fix: {first.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", number)}, last GPS fix: {last.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", number)}"
            );
        }

        await output.WriteLineAsync(
            $"  Source events (counted, not stored): {parsed.Events.Count}"
        );
        foreach (
            IGrouping<GarminEventKind, GarminSourceEvent>? group in parsed
                .Events.GroupBy(sourceEvent => sourceEvent.Kind)
                .OrderBy(group => group.Key)
        )
        {
            await output.WriteLineAsync($"    {group.Key}: {group.Count()}");
        }

        await output.WriteLineAsync(
            $"  Already in the store: {outcome.AlreadyStored}"
        );
        await output.WriteLineAsync(
            $"  {(options.Apply ? "To write" : "Would write")}: {outcome.ToWrite}"
        );
    }
}
