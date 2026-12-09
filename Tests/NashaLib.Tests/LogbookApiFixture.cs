/*
 * Module Name
 *
 *      LogbookApiFixture.cs
 *
 * Abstract
 *
 *      A LogbookApi over the in-memory store and audit log, with a fixed clock, callers for every role,
 *      and seeded records on both vessels, for the Logbook*Facts.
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

using NashaLib.Directory;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.InMemory;

namespace NashaLib.Tests;

// Public is someone signed in without an app role; Anonymous isn't signed in at all.
public enum LogbookCaller
{
    Anonymous,
    Public,
    ShoreContact,
    Crew,
    Editor,
    Owner,
}

internal sealed record LogbookSeed(Versioned<Project> Project, Versioned<ProjectTask> Task, Versioned<ProjectNote> Note)
{
    public ProjectRef ProjectRef => new(Project.Value.VesselId, Project.Value.Id);

    public TaskRef TaskRef => new(Task.Value.VesselId, Task.Value.ProjectId, Task.Value.Id);

    public NoteRef NoteRef => new(Note.Value.VesselId, Note.Value.ProjectId, Note.Value.Id);
}

internal sealed class ThrowingAuditLog : IAuditLog
{
    public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The audit container refused the append.");
}

// Like the blob client: a cancelled token fails the append, so a test shows which token the API passed.
internal sealed class CancellationRespectingAuditLog : IAuditLog
{
    public InMemoryAuditLog Inner { get; } = new();

    public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Inner.AppendAsync(entry, cancellationToken);
    }
}

// Stands in for the people list (decision #43): its people can change mid-test, and it can fail as the store would.
internal sealed class FakePeopleDirectory(IEnumerable<PortalPerson> people) : IPeopleDirectory
{
    public List<PortalPerson> People { get; } = [.. people];

    public bool Fails { get; set; }

    public int Calls { get; private set; }

    public Task<IReadOnlyList<PortalPerson>> ListAsync(CancellationToken cancellationToken)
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
    public static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    public static readonly Guid OwnerId = new("bbbbbbbb-0000-4000-8000-000000000001");
    public static readonly Guid EditorId = new("bbbbbbbb-0000-4000-8000-000000000002");
    public static readonly Guid CrewId = new("bbbbbbbb-0000-4000-8000-000000000003");
    public static readonly Guid ShoreId = new("bbbbbbbb-0000-4000-8000-000000000004");
    public static readonly Guid NoRoleId = new("bbbbbbbb-0000-4000-8000-000000000005");

    // An editor the directory doesn't list, so their notes are signed "Editor".
    public static readonly Guid UnlistedEditorId = new("bbbbbbbb-0000-4000-8000-000000000006");

    public const string UnknownVessel = "atlantis";

    public const decimal SeededBudget = 4321.5m;

    public LogbookApiFixture(IAuditLog? auditLog = null)
    {
        Api = new LogbookApi(
            Store, auditLog ?? Audit, Directory, new RoleGuard(), Microsoft.Extensions.Options.Options.Create(Settings), Clock, Logger);
    }

    // Roles as Entra app role values; ShoreContact isn't assignable by default, so isn't in the settings' assignees.
    public FakePeopleDirectory Directory { get; } = new(
    [
        new(OwnerId.ToString("D"), "Navin", ["owner"]),
        new(EditorId.ToString("D").ToUpperInvariant(), "Shannon", ["editor"]),
        new(CrewId.ToString("D"), "Alex Crew", ["crew"]),
        new(ShoreId.ToString("D"), "Sam Shore", ["shorecontact"]),
    ]);

    public static string KeyOf(Guid objectId) => PersonKeys.For(IdentityKey.ForObjectId(objectId));

    public InMemoryLogbookStore Store { get; } = new();

    public InMemoryAuditLog Audit { get; } = new();

    public FixedTimeProvider Clock { get; } = new(Now);

    public FakeLogger<LogbookApi> Logger { get; } = new();

    public LogbookOptions Settings { get; } = new();

    public LogbookApi Api { get; }

    public static NashaPrincipal As(LogbookCaller caller) => caller switch
    {
        LogbookCaller.Anonymous => NashaPrincipal.Anonymous,
        LogbookCaller.Public => ApiHarness.SignedIn(NoRoleId),
        LogbookCaller.ShoreContact => ApiHarness.SignedIn(ShoreId, Role.ShoreContact),
        LogbookCaller.Crew => ApiHarness.SignedIn(CrewId, Role.Crew),
        LogbookCaller.Editor => ApiHarness.SignedIn(EditorId, Role.Editor),
        LogbookCaller.Owner => ApiHarness.SignedIn(OwnerId, Role.Owner),
        _ => throw new ArgumentOutOfRangeException(nameof(caller)),
    };

    public static NashaPrincipal Editor => As(LogbookCaller.Editor);

    public static NashaPrincipal Owner => As(LogbookCaller.Owner);

    public static NashaPrincipal Crew => As(LogbookCaller.Crew);

    public static ProjectRequest ProjectRequest(ProjectMoney? money = null) =>
        new("Watermaker install", "Fit the 60 l/h unit under the saloon floor.", "Plumbing", ProjectPriority.High,
            ProjectStatus.InProgress, null, Now.AddDays(-3), null, Now.AddDays(20), money);

    // Assigned to Navin (the owner) by person key, unless told otherwise.
    public static ProjectTaskRequest TaskRequest(string? assignedTo) =>
        new("Mount the membrane", ProjectTaskStatus.InProgress, Now.AddDays(2), assignedTo, "Check the bracket first.");

    public static ProjectTaskRequest TaskRequest() => TaskRequest(KeyOf(OwnerId));

    public static ProjectNoteRequest NoteRequest(string text = "Membrane housing mounted.") => new(text, null);

    public static AuditStamp Stamp(Guid actor, DateTimeOffset at) => new(actor.ToString("D"), at, actor.ToString("D"), at);

    // Directly in the store, so the audit log starts empty. The note carries a receipt (money) and a photo.
    public async Task<LogbookSeed> SeedAsync(string vesselId = Vessels.Nasha)
    {
        var project = new Project(
            LogbookIds.NewId(), vesselId, "Rigging inspection", null, "Rigging", ProjectPriority.Normal, ProjectStatus.Planned,
            null, null, null, null, new ProjectMoney(SeededBudget, 120m),
            Stamp(OwnerId, Now.AddDays(-10)));
        var storedProject = (await Store.CreateProjectAsync(project, CancellationToken.None)).Value;

        var task = new ProjectTask(
            LogbookIds.NewId(), vesselId, project.Id, "Book the rigger", ProjectTaskStatus.ToDo, null, EditorId.ToString("D"), null,
            Stamp(EditorId, Now.AddDays(-10)));
        var storedTask = (await Store.CreateTaskAsync(task, CancellationToken.None)).Value;

        IReadOnlyList<NoteAttachment> attachments =
        [
            new("receipt", NoteAttachmentKind.Document, "rigger-quote.pdf", "application/pdf", 2048, IsMoney: true, NoteAttachmentStatus.Ready),
            new("photo", NoteAttachmentKind.Photo, "chainplate.jpg", "image/jpeg", 4096, IsMoney: false, NoteAttachmentStatus.Ready),
        ];
        var note = new ProjectNote(
            LogbookIds.NewId(), vesselId, project.Id, "Quote in from the rigger.", Now.AddDays(-9), attachments, Role.Owner,
            Stamp(OwnerId, Now.AddDays(-9)));
        var storedNote = (await Store.CreateNoteAsync(note, CancellationToken.None)).Value;

        return new LogbookSeed(storedProject, storedTask, storedNote);
    }
}

internal static class ProjectListExtensions
{
    // Every item of every section, for tests that don't care which section a project is in.
    public static IReadOnlyList<ProjectListItemResponse> AllItems(this ProjectListResponse list) =>
        [.. list.Sections.SelectMany(section => section.Items)];
}
