/*
 * Module Name
 *
 *      SettingsReader.cs
 *
 *      The typed effective value of any setting (stored, else the catalog default), cached for about 30 seconds and
 *      refreshed at once after a save in this process. Also a change token, so IOptionsMonitor consumers see a new
 *      value without changing (SettingsOptions).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Primitives;

using NashaLib.Common;


namespace NashaLib.Settings;

// Stored values in wire form (SettingsCodec); anything not stored takes the catalog default.
public sealed class SettingsSnapshot
{
    public static SettingsSnapshot Empty { get; } = new(new Dictionary<string, JsonNode?>(StringComparer.Ordinal));

    public SettingsSnapshot(IReadOnlyDictionary<string, JsonNode?> stored)
    {
        Stored = stored;
    }

    public IReadOnlyDictionary<string, JsonNode?> Stored { get; }

    public bool IsSet(string key) => Stored.ContainsKey(key);

    public JsonNode? Effective(string key) =>
        Stored.TryGetValue(key, out var stored)
            ? stored
            : SettingsCatalog.TryGet(key, out var definition) ? definition.Default : throw new KeyNotFoundException($"There is no setting '{key}'.");

    // Throws for a key that isn't in the catalog: a typo in a caller is a bug, not an empty answer.
    public T? Get<T>(string key) => Effective(key) is { } node ? node.Deserialize<T>() : default;

    internal string Fingerprint() =>
        string.Join('\n', Stored.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value?.ToJsonString()}"));
}

public interface ISettingsReader
{
    // The last loaded values, with no I/O: what IOptionsMonitor sources read. Defaults until the first load.
    SettingsSnapshot Current { get; }

    // Current, reloaded first when it is older than the cache lifetime.
    Task<SettingsSnapshot> GetAsync(CancellationToken cancellationToken);

    // Reload now (a save, the timer, a CLI run).
    Task<SettingsSnapshot> RefreshAsync(CancellationToken cancellationToken);

    IChangeToken GetChangeToken();
}

public sealed class SettingsReader(ISettingsStore store, TimeProvider timeProvider) : ISettingsReader
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Lock _tokenGate = new();

    private CancellationTokenSource _changed = new();

    private SettingsSnapshot _current = SettingsSnapshot.Empty;

    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;

    public SettingsSnapshot Current => Volatile.Read(ref _current);

    public async Task<SettingsSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        // A clock that jumped back counts as stale, so a bad clock can't pin an old answer.
        return now >= _loadedAt && now - _loadedAt < CacheLifetime ? Current : await RefreshAsync(cancellationToken);
    }

    public async Task<SettingsSnapshot> RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var loaded = await LoadAsync(cancellationToken);
            var changed = loaded.Fingerprint() != Current.Fingerprint();
            Volatile.Write(ref _current, loaded);
            _loadedAt = timeProvider.GetUtcNow();
            if (changed)
            {
                SignalChange();
            }

            return loaded;
        }
        finally
        {
            _gate.Release();
        }
    }

    public IChangeToken GetChangeToken()
    {
        lock (_tokenGate)
        {
            return new CancellationChangeToken(_changed.Token);
        }
    }

    private async Task<SettingsSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        var stored = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var documentId in SettingDocuments.AreaIds)
        {
            var read = await store.ReadAsync(Vessels.Nasha, documentId, cancellationToken);
            if (read.IsFailure)
            {
                throw new InvalidOperationException($"Reading settings document {documentId} failed: {read.Error.Message}");
            }

            if (read.Value?["values"] is not JsonObject values)
            {
                continue;
            }

            foreach (var (key, value) in values)
            {
                // A key this build doesn't know (written by a newer one) is left alone, never an error.
                if (SettingsCatalog.TryGet(key, out var definition) && definition.Kind == SettingKind.Value && value is not null)
                {
                    stored[key] = SettingsCodec.Decode(definition, value);
                }
            }
        }

        return new SettingsSnapshot(stored);
    }

    private void SignalChange()
    {
        CancellationTokenSource old;
        lock (_tokenGate)
        {
            old = _changed;
            _changed = new CancellationTokenSource();
        }

        old.Cancel();
        old.Dispose();
    }
}
