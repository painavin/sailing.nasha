/*
 * Module Name
 *
 *      LogbookApiFixture.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *
 * Abstract
 *
 *      A LogbookApi over the in-memory store and audit log, with a fixed clock,
 *      callers for every role, and seeded records on both vessels, for the
 *      Logbook*Facts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Readings;

namespace NashaLib.Tests;

// Guest is someone signed in without an app role; Anonymous is not signed in at
// all.
public enum LogbookCaller
{
    Anonymous,
    Guest,
    Lookout,
    Crew,
    Editor,
    Owner,
}

internal sealed record LogbookSeed(
    Versioned<Project> Project,
    Versioned<ProjectTask> Task,
    Versioned<ProjectNote> Note
)
{
    public ProjectRef ProjectRef =>
        new(Project.Value.VesselId, Project.Value.Id);

    public TaskRef TaskRef =>
        new(Task.Value.VesselId, Task.Value.ProjectId, Task.Value.Id);

    public NoteRef NoteRef =>
        new(Note.Value.VesselId, Note.Value.ProjectId, Note.Value.Id);
}

internal sealed class ThrowingAuditLog : IAuditLog
{
    public Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    ) =>
        throw new InvalidOperationException(
            "The audit container refused the append."
        );
}

// Like the blob client: a cancelled token fails the append, so a test shows
// which token the API passed.
internal sealed class CancellationRespectingAuditLog : IAuditLog
{
    public InMemoryAuditLog Inner { get; } = new();

    public Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Inner.AppendAsync(entry, cancellationToken);
    }
}

// Stands in for the people list: its people can change mid-test, and it can
// fail as the store would.
internal sealed class FakePeopleDirectory(IEnumerable<PortalPerson> people)
    : IPeopleDirectory
{
    public List<PortalPerson> People { get; } = [.. people];

    public bool Fails { get; set; }

    public int Calls { get; private set; }

    public Task<IReadOnlyList<PortalPerson>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        Calls++;
        if (Fails)
        {
            throw new HttpRequestException("The people store answered 503.");
        }

        return Task.FromResult<IReadOnlyList<PortalPerson>>([.. People]);
    }
}

internal sealed class LogbookApiFixture
{
    public static readonly DateTimeOffset Now = new(
        2026,
        12,
        8,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public static readonly Guid OwnerId = new(
        "bbbbbbbb-0000-4000-8000-000000000001"
    );
    public static readonly Guid EditorId = new(
        "bbbbbbbb-0000-4000-8000-000000000002"
    );
    public static readonly Guid CrewId = new(
        "bbbbbbbb-0000-4000-8000-000000000003"
    );
    public static readonly Guid ShoreId = new(
        "bbbbbbbb-0000-4000-8000-000000000004"
    );
    public static readonly Guid NoRoleId = new(
        "bbbbbbbb-0000-4000-8000-000000000005"
    );

    // An editor the directory doesn't list, so their notes are signed "Editor".
    public static readonly Guid UnlistedEditorId = new(
        "bbbbbbbb-0000-4000-8000-000000000006"
    );

    public const string UnknownVessel = "atlantis";

    public const string ReceiptId = "aaaaaaaa000040008000000000000001";

    public const string PhotoId = "aaaaaaaa000040008000000000000002";

    public const string PendingId = "aaaaaaaa000040008000000000000003";

    // Somewhere in Florida; only Owner and Editors may ever see it.
    public static readonly AttachmentCapture SeededCapture = new(
        Now.AddDays(-9),
        26.12345,
        -80.54321
    );

    // The first bytes a real file of that type begins with, then zeros up to
    // the size.
    public static byte[] FileBytes(string contentType, int size)
    {
        byte[] bytes = new byte[size];
        byte[] head = contentType switch
        {
            MediaFiles.JpegType => [0xFF, 0xD8, 0xFF, 0xE0],
            MediaFiles.WebpType => [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8],
            _ => [.. "%PDF-1.7"u8],
        };
        head.CopyTo(bytes, 0);
        return bytes;
    }

    public const decimal SeededBudget = 4321.5m;

    public LogbookApiFixture(
        IAuditLog? auditLog = null,
        ILogbookStore? store = null
    )
    {
        Store = store ?? new InMemoryLogbookStore();
        ReadingsStore = new InMemoryReadingsStore(Clock);
        Readings = new ReadingsReader(ReadingsStore);
        Media = new InMemoryMediaStore(
            Clock,
            new TestOptionsMonitor<MediaOptions>(MediaSettings)
        );
        Api = new LogbookApi(
            Store,
            Media,
            new TestOptionsMonitor<MediaOptions>(MediaSettings),
            auditLog ?? Audit,
            Directory,
            new RoleGuard(),
            new TestOptionsMonitor<LogbookOptions>(Settings),
            Clock,
            Limiter,
            Readings,
            Logger
        );
    }

    // Roles as Entra app role values; Lookout isn't assignable by default, so
    // isn't in the settings' assignees.
    public FakePeopleDirectory Directory { get; } =
        new([
            new(OwnerId.ToString("D"), "Navin", ["owner"]),
            new(
                EditorId.ToString("D").ToUpperInvariant(),
                "Shannon",
                ["editor"]
            ),
            new(CrewId.ToString("D"), "Alex Crew", ["crew"]),
            new(ShoreId.ToString("D"), "Sam Shore", ["lookout"]),
        ]);

    public static string KeyOf(Guid objectId) =>
        PersonKeys.For(IdentityKey.ForObjectId(objectId));

    public ILogbookStore Store { get; }

    public InMemoryAuditLog Audit { get; } = new();

    public RateLimiter Limiter { get; } = TestRateLimiter.New();

    public FixedTimeProvider Clock { get; } = new(Now);

    public InMemoryReadingsStore ReadingsStore { get; }

    public ReadingsReader Readings { get; }

    public FakeLogger<LogbookApi> Logger { get; } = new();

    public LogbookOptions Settings { get; } = new();

    public MediaOptions MediaSettings { get; } = new();

    public InMemoryMediaStore Media { get; }

    public LogbookApi Api { get; }

    public static NashaPrincipal As(LogbookCaller caller) =>
        caller switch
        {
            LogbookCaller.Anonymous => NashaPrincipal.Anonymous,
            LogbookCaller.Guest => ApiHarness.SignedIn(NoRoleId),
            LogbookCaller.Lookout => ApiHarness.SignedIn(ShoreId, Role.Lookout),
            LogbookCaller.Crew => ApiHarness.SignedIn(CrewId, Role.Crew),
            LogbookCaller.Editor => ApiHarness.SignedIn(EditorId, Role.Editor),
            LogbookCaller.Owner => ApiHarness.SignedIn(OwnerId, Role.Owner),
            _ => throw new ArgumentOutOfRangeException(nameof(caller)),
        };

    public static NashaPrincipal Editor => As(LogbookCaller.Editor);

    public static NashaPrincipal Owner => As(LogbookCaller.Owner);

    public static NashaPrincipal Crew => As(LogbookCaller.Crew);

    public static ProjectRequest ProjectRequest(ProjectMoney? money = null) =>
        new(
            "Watermaker install",
            "Fit the 60 l/h unit under the saloon floor.",
            "Plumbing",
            ProjectPriority.High,
            ProjectStatus.Active,
            null,
            Now.AddDays(-3),
            null,
            Now.AddDays(20),
            money
        );

    // Assigned to Navin (the owner) by person key, unless told otherwise.
    public static ProjectTaskRequest TaskRequest(string? assignedTo) =>
        new(
            "Mount the membrane",
            ProjectTaskStatus.InProgress,
            Now.AddDays(2),
            assignedTo,
            "Check the bracket first."
        );

    public static ProjectTaskRequest TaskRequest() =>
        TaskRequest(KeyOf(OwnerId));

    public static UploadAttachmentRequest UploadRequest(long size = 1000) =>
        new(
            NoteAttachmentKind.Photo,
            "winch.jpg",
            MediaFiles.JpegType,
            size,
            false
        );

    public static ProjectNoteRequest NoteRequest(
        string text = "Membrane housing mounted."
    ) => new(text, null);

    public static AuditStamp Stamp(Guid actor, DateTimeOffset at) =>
        new(actor.ToString("D"), at, actor.ToString("D"), at);

    // Directly in the store, so the audit log starts empty. The note carries a
    // receipt (money) and a photo.
    public async Task<LogbookSeed> SeedAsync(string vesselId = Vessels.Nasha)
    {
        Project project = new(
            LogbookIds.NewId(),
            vesselId,
            "Rigging inspection",
            null,
            "Rigging",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            new ProjectMoney(SeededBudget),
            Stamp(OwnerId, Now.AddDays(-10))
        );
        Versioned<Project> storedProject = (
            await Store.CreateProjectAsync(project, CancellationToken.None)
        ).Value;

        ProjectTask task = new(
            LogbookIds.NewId(),
            vesselId,
            project.Id,
            "Book the rigger",
            ProjectTaskStatus.ToDo,
            null,
            EditorId.ToString("D"),
            null,
            Stamp(EditorId, Now.AddDays(-10))
        );
        Versioned<ProjectTask> storedTask = (
            await Store.CreateTaskAsync(task, CancellationToken.None)
        ).Value;

        // Real files: the receipt (money) and the photo are Ready with their
        // bytes stored, the other photo is Pending with its bytes uploaded.
        IReadOnlyList<NoteAttachment> attachments =
        [
            new(
                ReceiptId,
                NoteAttachmentKind.Document,
                "rigger-quote.pdf",
                "application/pdf",
                2048,
                IsMoney: true,
                NoteAttachmentStatus.Ready
            ),
            new(
                PhotoId,
                NoteAttachmentKind.Photo,
                "chainplate.jpg",
                "image/jpeg",
                4096,
                IsMoney: false,
                NoteAttachmentStatus.Ready
            )
            {
                Caption = "Chainplate before",
                Capture = SeededCapture,
            },
            new(
                PendingId,
                NoteAttachmentKind.Photo,
                "turnbuckle.jpg",
                "image/jpeg",
                1000,
                IsMoney: false,
                NoteAttachmentStatus.Pending
            )
            {
                RequestedAt = Now.AddMinutes(-5),
            },
        ];
        ProjectNote note = new(
            LogbookIds.NewId(),
            vesselId,
            project.Id,
            "Quote in from the rigger.",
            Now.AddDays(-9),
            attachments,
            Role.Owner,
            Stamp(OwnerId, Now.AddDays(-9))
        );
        Versioned<ProjectNote> storedNote = (
            await Store.CreateNoteAsync(note, CancellationToken.None)
        ).Value;
        Media.Put(
            NoteMedia.BlobName(vesselId, note.Id, ReceiptId),
            FileBytes(MediaFiles.PdfType, 2048)
        );
        Media.Put(
            NoteMedia.BlobName(vesselId, note.Id, PhotoId),
            FileBytes(MediaFiles.JpegType, 4096)
        );
        Media.Put(
            NoteMedia.BlobName(vesselId, note.Id, PendingId),
            FileBytes(MediaFiles.JpegType, 1000)
        );

        return new LogbookSeed(storedProject, storedTask, storedNote);
    }
}

internal static class ProjectListExtensions
{
    // Every item of every section, for tests that don't care which section a
    // project is in.
    public static IReadOnlyList<ProjectListItemResponse> AllItems(
        this ProjectListResponse list
    ) => [.. list.Sections.SelectMany(section => section.Items)];
}
