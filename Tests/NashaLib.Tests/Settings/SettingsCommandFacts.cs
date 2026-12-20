/*
 * Module Name
 *
 *      SettingsCommandFacts.cs
 *
 * Abstract
 *
 *      Tests: settings command.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about the NashaApp settings verbs: the audit actor, the ETag check,
// --file for lists and no echo of a bad value.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsCommandFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemorySettingsStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeConsole _console = new(false);

    private SettingsCommand Command(
        NashaEnvironment environment = NashaEnvironment.Local,
        string? owner = null,
        bool checkable = true
    )
    {
        FakeTimeProvider time = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        SettingsReader reader = new(_store, time);
        SettingsService service = new(
            _store,
            reader,
            _audit,
            [],
            [],
            time,
            SettingsServiceFacts.WiredAlarmCatalog,
            checkable ? SubscribedPeople.CheckOver(reader, time) : null
        );
        return new SettingsCommand(
            service,
            _console,
            Options.Create(new NashaOptions { Environment = environment }),
            Options.Create(new ProductionGuardOptions { OwnerObjectId = owner })
        );
    }

    private async Task<Result> SetAlertListAsync(
        string id,
        bool apply,
        bool checkable = true
    )
    {
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, $"[\"{id}\"]", None);
            return await Command(checkable: checkable)
                .SetAsync(
                    SettingKeys.AlertRecipients,
                    null,
                    new FileInfo(path),
                    apply,
                    SettingsCodec.DefaultETag,
                    None
                );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SettingTheAlertListToSomeoneNotSubscribedIsRefusedOnDryRunAndApply()
    {
        foreach (bool apply in new[] { false, true })
        {
            Result refused = await SetAlertListAsync(
                SubscribedPeople.NotSubscribed,
                apply
            );

            Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
            Assert.Equal(
                AlertRecipientsCheck.NotSubscribedMessage,
                refused.Error.Message
            );
        }

        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task SettingTheAlertListToASubscribedPersonIsSaved()
    {
        Result applied = await SetAlertListAsync(
            SubscribedPeople.First,
            apply: true
        );

        Assert.True(applied.IsSuccess, applied.ToString());
    }

    [Fact]
    public async Task SettingTheAlertListIsRefusedWhenNothingCanCheckIt()
    {
        Result refused = await SetAlertListAsync(
            SubscribedPeople.First,
            apply: true,
            checkable: false
        );

        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ADryRunWritesNothingAndPrintsTheETagTheApplyNeedsBack()
    {
        Result result = await Command()
            .SetAsync(
                SettingKeys.PublicDelayMinutes,
                "2160",
                null,
                apply: false,
                null,
                None
            );

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "--if-match \"default\"",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyNeedsTheETagAndAStaleOneIsAConflict()
    {
        Result missing = await Command()
            .SetAsync(
                SettingKeys.PublicDelayMinutes,
                "2160",
                null,
                apply: true,
                null,
                None
            );
        Assert.Equal(ErrorKind.Validation, missing.Error!.Kind);

        Result applied = await Command()
            .SetAsync(
                SettingKeys.PublicDelayMinutes,
                "2160",
                null,
                apply: true,
                SettingsCodec.DefaultETag,
                None
            );
        Assert.True(applied.IsSuccess, applied.ToString());

        Result stale = await Command()
            .SetAsync(
                SettingKeys.PublicDelayMinutes,
                "2880",
                null,
                apply: true,
                SettingsCodec.DefaultETag,
                None
            );
        Assert.Equal(ErrorKind.Conflict, stale.Error!.Kind);
    }

    [Fact]
    public async Task TheAuditActorIsTheLocalUserLocallyAndTheOwnersObjectIdOnProd()
    {
        await Command()
            .SetAsync(
                SettingKeys.PublicDelayMinutes,
                "2160",
                null,
                apply: true,
                SettingsCodec.DefaultETag,
                None
            );
        Assert.All(_audit.Entries, entry =>
            Assert.Equal($"local:{Environment.UserName}", entry.Actor)
        );

        string etag = SettingsCodec.ETagOf(
            System.Text.Json.Nodes.JsonValue.Create(2160)
        );
        await Command(
                NashaEnvironment.Prod,
                "00000000-0000-4000-8000-00000000d001"
            )
            .SetAsync(
                SettingKeys.PublicDelayMinutes,
                "2880",
                null,
                apply: true,
                etag,
                None
            );
        Assert.Equal(
            "00000000-0000-4000-8000-00000000d001",
            _audit.Entries.Last().Actor
        );
        Assert.DoesNotContain(_audit.Entries, entry =>
            entry.Actor == "nashaapp"
        );
    }

    [Fact]
    public async Task AProdWriteWithNoOwnerObjectIdFailsLoudly()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Command(NashaEnvironment.Prod, owner: null)
                .SetAsync(
                    SettingKeys.PublicDelayMinutes,
                    "2160",
                    null,
                    apply: true,
                    SettingsCodec.DefaultETag,
                    None
                )
        );
    }

    [Fact]
    public async Task ABadValueIsDescribedNeverEchoed()
    {
        Result result = await Command()
            .SetAsync(
                SettingKeys.PublicHoldBackNm,
                "secret-123-value",
                null,
                apply: false,
                null,
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.DoesNotContain(
            "secret",
            result.Error.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "secret",
            _console.OutWriter.ToString(),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task AListValueComesFromAFileNotTheArgument()
    {
        Result inline = await Command()
            .SetAsync(
                SettingKeys.PublicPrivacyZones,
                "[]",
                null,
                apply: false,
                null,
                None
            );
        Assert.Contains(
            "--file",
            inline.Error!.Message,
            StringComparison.Ordinal
        );

        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(
                path,
                "[{\"name\":\"Test zone\",\"lat\":10,\"lon\":20,\"radiusNm\":25}]",
                None
            );
            Result applied = await Command()
                .SetAsync(
                    SettingKeys.PublicPrivacyZones,
                    null,
                    new FileInfo(path),
                    apply: true,
                    SettingsCodec.DefaultETag,
                    None
                );
            Assert.True(applied.IsSuccess, applied.ToString());

            // A zone is never printed, only counted.
            await Command().GetAsync(SettingKeys.PublicPrivacyZones, None);
            Assert.Contains(
                "1 entries (hidden)",
                _console.OutWriter.ToString(),
                StringComparison.Ordinal
            );
            Assert.DoesNotContain(
                "Test zone",
                _console.OutWriter.ToString(),
                StringComparison.Ordinal
            );

            await File.WriteAllTextAsync(
                path,
                new string(' ', SettingsCommands.MaxFileBytes + 1),
                None
            );
            Result big = await Command()
                .SetAsync(
                    SettingKeys.PublicPrivacyZones,
                    null,
                    new FileInfo(path),
                    apply: false,
                    null,
                    None
                );
            Assert.Equal(ErrorKind.Validation, big.Error!.Kind);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
