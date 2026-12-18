/*
 * Module Name
 *
 *      SettingsReader.cs
 *
 *      The typed effective value of any setting (stored, else the catalog
 *      default), cached for about 30 seconds and refreshed at once after a save
 *      in this process. Also a change token, so IOptionsMonitor consumers see a
 *      new value without changing (SettingsOptions).
 *
 *      A snapshot says whether it ever loaded (HasLoaded). Publishing code
 *      reads through GetAsync, which throws rather than hand back the catalog
 *      defaults of a snapshot that never loaded (the privacy defaults are the
 *      least safe).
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using NashaLib.Common;

namespace NashaLib.Settings;

// Stored values in wire form (SettingsCodec); anything not stored takes the
// catalog default.
public sealed class SettingsSnapshot
{
    public static SettingsSnapshot Empty { get; } =
        new(
            new Dictionary<string, JsonNode?>(StringComparer.Ordinal),
            hasLoaded: false
        );

    public SettingsSnapshot(
        IReadOnlyDictionary<string, JsonNode?> stored,
        bool hasLoaded = true
    )
    {
        Stored = stored;
        HasLoaded = hasLoaded;
    }

    public IReadOnlyDictionary<string, JsonNode?> Stored { get; }

    // False until the store was read once: the values are then only the catalog
    // defaults, which a publisher must not trust.
    public bool HasLoaded { get; }

    public bool IsSet(string key) => Stored.ContainsKey(key);

    // Throws for a key that isn't in the catalog (a typo is a bug), and for a
    // setting that must be set (MinItems) but isn't.
    public JsonNode? Effective(string key)
    {
        if (!SettingsCatalog.TryGet(key, out SettingDefinition? definition))
        {
            throw new KeyNotFoundException($"There is no setting '{key}'.");
        }

        JsonNode? value = Stored.TryGetValue(key, out JsonNode? stored)
            ? stored
            : definition.Default;
        if (
            definition.MinItems > 0
            && (value is not JsonArray list || list.Count < definition.MinItems)
        )
        {
            // Never an empty list or a zero: nobody would be alerted (the
            // settings guide, alarms).
            throw new InvalidOperationException(
                $"Setting '{key}' needs at least {definition.MinItems} entries and has fewer."
            );
        }

        return value;
    }

    public T? Get<T>(string key) =>
        Effective(key) is { } node ? node.Deserialize<T>() : default;

    internal string Fingerprint() =>
        string.Join(
            '\n',
            Stored
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value?.ToJsonString()}")
        ) + (HasLoaded ? "\nloaded" : string.Empty);
}

public interface ISettingsReader
{
    // The last loaded values, with no I/O: what IOptionsMonitor sources read.
    // Defaults (HasLoaded false) until the first load.
    SettingsSnapshot Current { get; }

    // Current, reloaded first when it is older than the cache lifetime. Throws
    // if the store can't be read or the snapshot never loaded: code that
    // publishes reads through this, never through Current.
    Task<SettingsSnapshot> GetAsync(CancellationToken cancellationToken);

    // Reload now (a save, the timer, a CLI run).
    Task<SettingsSnapshot> RefreshAsync(CancellationToken cancellationToken);

    IChangeToken GetChangeToken();
}

public sealed class SettingsReader(
    ISettingsStore store,
    TimeProvider timeProvider,
    ILogger<SettingsReader>? logger = null
) : ISettingsReader
{
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long stored settings are cached before they are read again"
    )]
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Lock _tokenGate = new();

    private CancellationTokenSource _changed = new();

    private SettingsSnapshot _current = SettingsSnapshot.Empty;

    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;

    public SettingsSnapshot Current => Volatile.Read(ref _current);

    public async Task<SettingsSnapshot> GetAsync(
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        // A clock that jumped back counts as stale, so a bad clock can't pin an
        // old answer.
        SettingsSnapshot snapshot =
            Current.HasLoaded
            && now >= _loadedAt
            && now - _loadedAt < CacheLifetime
                ? Current
                : await RefreshAsync(cancellationToken);
        return snapshot.HasLoaded
            ? snapshot
            : throw new InvalidOperationException(
                "The owner's settings have never loaded; refusing to use the catalog defaults."
            );
    }

    public async Task<SettingsSnapshot> RefreshAsync(
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            SettingsSnapshot loaded = await LoadAsync(cancellationToken);
            bool changed = loaded.Fingerprint() != Current.Fingerprint();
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

    private async Task<SettingsSnapshot> LoadAsync(
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, JsonNode?> stored = new(StringComparer.Ordinal);
        foreach (string documentId in SettingDocuments.AreaIds)
        {
            Result<JsonObject?> read = await store.ReadAsync(
                Vessels.Nasha,
                documentId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Reading settings document {documentId} failed: {read.Error.Message}"
                );
            }

            if (read.Value?["values"] is not JsonObject values)
            {
                continue;
            }

            foreach ((string? key, JsonNode? value) in values)
            {
                // A key this build doesn't know (written by a newer one) is
                // left alone, never an error.
                if (
                    !SettingsCatalog.TryGet(
                        key,
                        out SettingDefinition? definition
                    )
                    || definition.Kind != SettingKind.Value
                    || value is null
                )
                {
                    continue;
                }

                if (TryAccept(definition, value) is { } accepted)
                {
                    stored[key] = accepted;
                }
            }
        }

        return new SettingsSnapshot(stored);
    }

    // A stored value is checked on the way in as well as on the way out: one
    // written outside the API (a portal edit, an old build) that is out of
    // range, such as a public delay under 24 hours, must not take effect. The
    // bad key is skipped and named in the log, never its value, and the rest of
    // the settings still load.
    private JsonNode? TryAccept(SettingDefinition definition, JsonNode value)
    {
        JsonNode? accepted = SettingsCodec.Accept(definition, value);
        if (accepted is null)
        {
            _logger.LogError(
                "A stored setting was skipped because its value is not valid (setting {SettingKey}); its default applies.",
                definition.Key
            );
        }

        return accepted;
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
