/*
 * Module Name
 *
 *      LogbookApi.ProjectBump.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      Moves a project's UpdatedAt forward when one of its notes or tasks is
 *      created or edited, part of LogbookApi.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    private const int ProjectBumpTries = 3;

    // The note or task is already written, so a failure here is a warning,
    // never the caller's error. No audit entry: the note's or task's own entry
    // is the record. UpdatedBy stays: no one is shown it for a project.
    private async Task BumpProjectAsync(
        string vesselId,
        string projectId,
        DateTimeOffset at,
        CancellationToken cancellationToken
    )
    {
        try
        {
            for (int tryIdx = 0; tryIdx < ProjectBumpTries; tryIdx++)
            {
                Result<Versioned<Project>> stored = await store.GetProjectAsync(
                    vesselId,
                    projectId,
                    cancellationToken
                );
                if (stored.IsFailure)
                {
                    LogProjectBumpFailed(logger, null, projectId);
                    return;
                }

                // Never backwards: a later write already moved it on.
                if (stored.Value.Value.Stamp.UpdatedAt >= at)
                {
                    return;
                }

                Project bumped = stored.Value.Value with
                {
                    Stamp = stored.Value.Value.Stamp with { UpdatedAt = at },
                };
                Result<Versioned<Project>> replaced =
                    await store.ReplaceProjectAsync(
                        bumped,
                        stored.Value.ETag,
                        cancellationToken
                    );
                if (replaced.IsSuccess)
                {
                    return;
                }

                // Conflict: the project changed since the read, so read again.
                if (replaced.Error.Kind != ErrorKind.Conflict)
                {
                    LogProjectBumpFailed(logger, null, projectId);
                    return;
                }
            }

            LogProjectBumpFailed(logger, null, projectId);
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            LogProjectBumpFailed(logger, exception, projectId);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Logbook: project {ProjectId} was not moved up in recently updated after a note or task write"
    )]
    private static partial void LogProjectBumpFailed(
        ILogger logger,
        Exception? exception,
        string projectId
    );
}
