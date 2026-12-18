/*
 * Module Name
 *
 *      LogbookStoreErrors.cs
 *
 * Abstract
 *
 *      The errors every ILogbookStore returns, so the in-memory and Cosmos
 *      stores answer alike.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Common;

namespace NashaLib.Logbook;

internal static class LogbookStoreErrors
{
    public static Error ProjectNotFound(string projectId) =>
        Error.NotFound($"Project {projectId} was not found.");

    public static Error TaskNotFound(string taskId) =>
        Error.NotFound($"Task {taskId} was not found.");

    public static Error NoteNotFound(string noteId) =>
        Error.NotFound($"Note {noteId} was not found.");

    public static Error Changed() =>
        Error.Conflict(
            "It was changed by someone else since you opened it. Reload and try again."
        );

    public static Error AlreadyExists(string kind, string id) =>
        Error.Validation($"{kind} {id} already exists.");

    public static Error TooMany(string kind, int limit) =>
        Error.Validation($"A project can have at most {limit} {kind}.");
}
