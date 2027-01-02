/*
 * Module Name
 *
 *      AuditCommands.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 4
 *
 * Abstract
 *
 *      "NashaApp audit reindex": reads every audit blob and upserts each
 *      entry into the search index. A dry run unless --apply; safe to run
 *      twice; never writes or deletes a blob. It is a command line only: no
 *      route, tool, timer or button calls it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace NashaLib.Common;

internal static class AuditCommands
{
    public const string Name = "audit";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        return new Command(Name, "The audit log's search index.")
        {
            AuditReindexCommand.BuildVerb(cli),
        };
    }
}

internal sealed class AuditReindexCommand(
    IServiceProvider services,
    INashaConsole console
)
{
    public const string VerbName = "reindex";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<bool> apply = new("--apply")
        {
            Description =
                "Write the entries into the index. Without it nothing is changed.",
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Command verb = new(
            VerbName,
            "Write the audit search index from the audit blobs (own and imported) (dry run unless --apply)."
        )
        {
            apply,
            vessel,
        };
        cli.SetVerbAction<AuditReindexCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    parseResult.GetValue(apply),
                    parseResult.GetValue(vessel) ?? Vessels.Nasha,
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        bool apply,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        IAuditRecordSource? source = services.GetService<IAuditRecordSource>();
        IAuditIndex? index = services.GetService<IAuditIndex>();
        if (source is null || index is null)
        {
            return Error.Validation(
                "Only Test and Prod keep an audit index; a Local store is searched directly, so there is nothing to index."
            );
        }

        AuditReindexReport report = await new AuditReindexer(
            source,
            index,
            services.GetService<IAuditImportedSource>()
        ).RunAsync(vesselId, apply, cancellationToken);
        await console.Out.WriteLineAsync(
            apply ? "Audit reindex" : "Dry run summary"
        );
        await console.Out.WriteLineAsync(
            string.Create(
                CultureInfo.InvariantCulture,
                $"  Entries read from the blobs: {report.Read}, distinct: {report.Distinct}"
            )
        );
        await console.Out.WriteLineAsync(
            string.Create(
                CultureInfo.InvariantCulture,
                $"  Imported entries read from the blobs: {report.ImportedRead}, distinct: {report.ImportedDistinct}"
            )
        );
        await console.Out.WriteLineAsync(
            apply
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"  Upserted into the index: {report.Written}. The blobs were not touched."
                )
                : "Dry run: nothing was changed. Add --apply to write them."
        );
        return Result.Success();
    }
}
