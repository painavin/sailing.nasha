/*
 * Module Name
 *
 *      SettingsTextFacts.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Abstract
 *
 *      Developer references (decision numbers, requirement ids, "see the
 *      guide") are for the code and the docs, never for the page: nothing the
 *      API returns for a setting, and no message that can reach the page, may
 *      carry one.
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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed partial class SettingsTextFacts
{
    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    // The words "decision" or "decisions" followed by a number, a requirement
    // id (a capital letter or two followed by digits), "docs/", "see the
    // guide".
    [GeneratedRegex(
        @"(?i:decisions?\s*#?\s*\d|\bdocs?/|see the (guide|doc|plan)|\bguide\b)|\b[A-Z]{1,2}\d{1,2}\b",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex Reference();

    private static IEnumerable<string> Strings(JsonNode? node)
    {
        switch (node)
        {
            case JsonValue value
                when value.TryGetValue<string>(out string? text):
                yield return text;
                break;
            case JsonArray array:
                foreach (string item in array.SelectMany(Strings))
                {
                    yield return item;
                }

                break;
            case JsonObject obj:
                foreach (
                    string item in obj.Select(pair => pair.Value)
                        .SelectMany(Strings)
                )
                {
                    yield return item;
                }

                break;
        }
    }

    private static void AssertNoReferences(
        IEnumerable<string> texts,
        string where
    ) =>
        Assert.Empty(
            texts
                .Where(text => Reference().IsMatch(text))
                .Select(text => $"{where}: {text}")
                .Distinct()
        );

    [Fact]
    public async Task NothingTheApiReturnsForASettingCarriesADeveloperReference()
    {
        InMemorySettingsStore store = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        SettingsService service = new(
            store,
            new SettingsReader(store, time),
            new InMemoryAuditLog(),
            [],
            [
                new Tiles(),
                new Tiles(SettingsCatalog.GeoNamesChoiceSource),
                new Tiles(SettingsCatalog.SeamapChoiceSource),
            ],
            time
        );
        SettingsApi api = new(
            service,
            new RoleGuard(),
            new People(),
            new ServiceIdentity("NashaWeb", "1.2.3+abcdef012345"),
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            )
        );

        SettingsResponse response = (
            await api.ListAsync(
                ApiHarness.SignedIn(Guid.NewGuid(), Role.Owner),
                CancellationToken.None
            )
        ).Value;
        JsonNode? json = JsonSerializer.SerializeToNode(
            response,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        AssertNoReferences(Strings(json), "API response");
        Assert.True(response.Settings.Count >= 104);
    }

    [Fact]
    public void TheDeveloperSourceIsNotPartOfTheApiResponse()
    {
        Assert.DoesNotContain(typeof(SettingView).GetProperties(), property =>
            property.Name.Equals("Source", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void EveryCatalogStringThatCanBeShownIsFreeOfReferences()
    {
        IEnumerable<string> shown = SettingsCatalog.All.SelectMany(setting =>
            new[]
            {
                setting.Label,
                setting.Help,
                setting.Section,
                setting.Unit ?? string.Empty,
            }
                .Concat(setting.Keywords)
                .Concat(setting.Choices ?? [])
                .Concat(Strings(setting.Default))
                .Concat([
                    setting.Category.Label(),
                    setting.Category.Group(),
                    setting.PatternMessage ?? string.Empty,
                ])
        );

        AssertNoReferences(shown, "catalog");
    }

    [Fact]
    public async Task EveryMessageThatCanReachThePageIsFreeOfReferences()
    {
        InMemorySettingsStore store = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        SettingsService service = new(
            store,
            new SettingsReader(store, time),
            new InMemoryAuditLog(),
            [],
            [
                new Tiles(),
                new Tiles(SettingsCatalog.GeoNamesChoiceSource),
                new Tiles(SettingsCatalog.SeamapChoiceSource),
            ],
            time
        );
        List<string> messages = new();

        // Validator messages for a bad value of every kind of setting, and for
        // no value at all.
        foreach (SettingDefinition setting in SettingsCatalog.All)
        {
            foreach (
                JsonNode? bad in new JsonNode?[]
                {
                    null,
                    JsonValue.Create("x"),
                    JsonValue.Create(-5),
                    JsonValue.Create(1_000_000_000),
                    new JsonArray(JsonValue.Create(1)),
                    new JsonObject(),
                }
            )
            {
                Result<JsonNode?> result = SettingValidator.Validate(
                    setting,
                    bad,
                    []
                );
                if (result.IsFailure)
                {
                    messages.Add(result.Error.Message);
                    messages.AddRange(
                        result.Error.FieldErrors?.Values.SelectMany(texts =>
                            texts
                        ) ?? []
                    );
                }
            }

            // Service messages: a refused save of every setting (read-only,
            // coming soon, no ETag, a stale one, confirmation).
            foreach (
                SettingsEdit edit in new[]
                {
                    new SettingsEdit("o", _owner, setting.Key, null),
                    new SettingsEdit("o", _owner, setting.Key, "\"stale\"")
                    {
                        Confirm = false,
                    },
                    new SettingsEdit(
                        "o",
                        new HashSet<Role> { Role.Editor },
                        setting.Key,
                        "\"default\""
                    ),
                }
            )
            {
                Result<SettingState> saved = await service.SaveAsync(
                    edit,
                    JsonValue.Create(1),
                    CancellationToken.None
                );
                Result<SettingState> reset = await service.ResetAsync(
                    edit,
                    CancellationToken.None
                );
                messages.AddRange(
                    new[] { saved, reset }
                        .Where(result => result.IsFailure)
                        .Select(result => result.Error!)
                        .SelectMany(error =>
                            new[] { error.Message }.Concat(
                                error.FieldErrors?.Values.SelectMany(texts =>
                                    texts
                                ) ?? []
                            )
                        )
                );
            }
        }

        // Confirmation messages (alarms, zones, lowering the delay, the
        // hold-back at 0) and the unknown-setting message.
        IReadOnlyList<SettingDefinition> wired =
            SettingsServiceFacts.WiredAlarmCatalog;
        SettingsService confirming = new(
            store,
            new SettingsReader(store, time),
            new InMemoryAuditLog(),
            [],
            [
                new Tiles(),
                new Tiles(SettingsCatalog.GeoNamesChoiceSource),
                new Tiles(SettingsCatalog.SeamapChoiceSource),
            ],
            time,
            wired
        );
        foreach (
            (string key, JsonNode value) in new (string, JsonNode)[]
            {
                (SettingKeys.AlertWindKnots, JsonValue.Create(40m)),
                (SettingKeys.PublicHoldBackNm, JsonValue.Create(0m)),
            }
        )
        {
            Result<SettingState> asked = await confirming.SaveAsync(
                new SettingsEdit("o", _owner, key, "\"default\""),
                value,
                CancellationToken.None
            );
            messages.AddRange(
                asked.Error?.FieldErrors?.Values.SelectMany(texts => texts)
                    ?? []
            );
        }

        Result<SettingState> unknown = await service.GetAsync(
            _owner,
            "Nasha:No:Such",
            CancellationToken.None
        );
        messages.Add(unknown.Error!.Message);

        Assert.NotEmpty(messages);
        AssertNoReferences(messages, "message");
    }

    private sealed class Tiles(
        string name = SettingsCatalog.BasemapTilesChoiceSource
    ) : ISettingChoiceSource
    {
        public string Name => name;

        public Task<IReadOnlyList<string>> ListAsync(
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyList<string>>([
                "maptiles-20261209.pmtiles",
            ]);
    }

    private sealed class People : IPeopleDirectory
    {
        public Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyList<PortalPerson>>([
                new PortalPerson("p1", "Test Person", ["owner"]),
            ]);
    }
}
