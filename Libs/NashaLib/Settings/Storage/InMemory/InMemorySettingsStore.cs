/*
 * Module Name
 *
 *      InMemorySettingsStore.cs
 *
 *      Settings in memory, for tests and for Local without Sqlite.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Settings;

internal sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly object _gate = new();

    private readonly Dictionary<string, JsonObject> _documents = new(
        StringComparer.Ordinal
    );

    public Task<Result<JsonObject?>> ReadAsync(
        string vesselId,
        string documentId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SettingsStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<JsonObject?>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(
                Result.Success<JsonObject?>(
                    _documents.TryGetValue(
                        Key(vesselId, documentId),
                        out JsonObject? body
                    )
                        ? (JsonObject)body.DeepClone()
                        : null
                )
            );
        }
    }

    public Task<Result> UpdateAsync(
        string vesselId,
        string documentId,
        Func<JsonObject, Result> mutate,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(mutate);
        if (SettingsStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result>(error);
        }

        lock (_gate)
        {
            string key = Key(vesselId, documentId);
            JsonObject body = _documents.TryGetValue(
                key,
                out JsonObject? stored
            )
                ? (JsonObject)stored.DeepClone()
                : new JsonObject();
            Result changed = mutate(body);
            if (changed.IsSuccess)
            {
                _documents[key] = body;
            }

            return Task.FromResult(changed);
        }
    }

    private static string Key(string vesselId, string documentId) =>
        $"{vesselId}/{documentId}";
}
