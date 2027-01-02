/*
 * Module Name
 *
 *      LogbookNoteLinkFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      A link attachment on a project note: the address rules, YouTube id
 *      extraction, adding one through the attachment route, its read address,
 *      title change, the shared limit, visibility and audit.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookNoteLinkFacts
{
    private const string VideoId = "dQw4w9WgXcQ";

    private static CancellationToken None => CancellationToken.None;

    private static Result<NoteAttachment> Build(
        string? url,
        string? title = null
    ) => NoteLinks.Create(new NoteLinkInput(url, title));

    [Theory]
    [InlineData("https://example.com/boat", "https://example.com/boat")]
    [InlineData("  HTTPS://Example.COM/a%20b", "https://example.com/a%20b")]
    [InlineData(
        "https://example.com:8443/x?y=1#z",
        "https://example.com:8443/x?y=1#z"
    )]
    public void AnHttpsAddressIsAccepted(string url, string stored)
    {
        NoteAttachment link = Build(url).Value;

        Assert.Equal(NoteAttachmentKind.Link, link.Kind);
        Assert.Equal(stored, link.Url);
        Assert.Null(link.VideoId);
        Assert.Equal(string.Empty, link.FileName);
        Assert.Equal(0, link.SizeBytes);
        Assert.False(link.IsMoney);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript://example.com/%0Aalert(1)")]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com")]
    [InlineData("//example.com")]
    [InlineData("example.com")]
    [InlineData("https:example.com")]
    [InlineData("https:/\\example.com")]
    [InlineData("https://user@example.com")]
    [InlineData("https://user:pw@example.com")]
    [InlineData("https://example.com\\@evil.com")]
    [InlineData("https://exa mple.com")]
    [InlineData("https://example.com/\nx")]
    [InlineData("https://")]
    public void AnythingButAPlainHttpsAddressIsRejected(string? url)
    {
        Result<NoteAttachment> result = Build(url);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("url", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public void TheAddressLengthLimitIsInclusive()
    {
        string prefix = "https://example.com/";
        string atLimit =
            prefix
            + new string('a', LogbookLimits.MaxLinkUrlLength - prefix.Length);

        Assert.True(Build(atLimit).IsSuccess);
        Assert.True(Build(atLimit + "a").IsFailure);
    }

    [Fact]
    public void TheTitleIsTrimmedBlankMeansNoneAndTheLimitIsInclusive()
    {
        Assert.Equal(
            "Rig survey",
            Build("https://example.com", "  Rig survey ").Value.Title
        );
        Assert.Null(Build("https://example.com", "   ").Value.Title);
        Assert.True(
            Build(
                "https://example.com",
                new string('t', LogbookLimits.MaxLinkTitleLength)
            ).IsSuccess
        );

        Result<NoteAttachment> tooLong = Build(
            "https://example.com",
            new string('t', LogbookLimits.MaxLinkTitleLength + 1)
        );
        Assert.Contains("title", tooLong.Error!.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=" + VideoId)]
    [InlineData("https://youtube.com/watch?v=" + VideoId)]
    [InlineData("https://m.youtube.com/watch?v=" + VideoId)]
    [InlineData(
        "https://www.youtube.com/watch?feature=share&v=" + VideoId + "&t=42s"
    )]
    [InlineData("https://youtu.be/" + VideoId)]
    [InlineData("https://youtu.be/" + VideoId + "?t=90")]
    [InlineData("https://www.youtube.com/embed/" + VideoId)]
    [InlineData("https://www.youtube.com/shorts/" + VideoId)]
    [InlineData("https://www.youtube.com/live/" + VideoId + "?si=abc")]
    [InlineData("https://YouTu.be/" + VideoId)]
    public void AYouTubeAddressGetsItsVideoId(string url)
    {
        NoteAttachment link = Build(url).Value;

        Assert.Equal(NoteAttachmentKind.YouTube, link.Kind);
        Assert.Equal(VideoId, link.VideoId);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://www.youtube.com/watch?v=short")]
    [InlineData("https://www.youtube.com/watch?v=" + VideoId + "x")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXc!")]
    [InlineData("https://www.youtube.com/@somechannel")]
    [InlineData("https://youtu.be/")]
    [InlineData("https://evil.com/watch?v=" + VideoId)]
    [InlineData("https://youtube.com.evil.com/watch?v=" + VideoId)]
    [InlineData("https://notyoutube.com/watch?v=" + VideoId)]
    [InlineData("https://music.youtube.com/watch?v=" + VideoId)]
    [InlineData("https://vimeo.com/" + VideoId)]
    public void ALinkWithoutAValidYouTubeIdIsAPlainLink(string url)
    {
        NoteAttachment link = Build(url).Value;

        Assert.Equal(NoteAttachmentKind.Link, link.Kind);
        Assert.Null(link.VideoId);
    }

    private static UploadAttachmentRequest LinkRequest(
        string url,
        string? title = null
    ) => new(NoteAttachmentKind.Link) { Url = url, Title = title };

    private static async Task<UploadAttachmentResponse> AddAsync(
        F fixture,
        LogbookSeed seed,
        UploadAttachmentRequest request,
        NashaPrincipal? caller = null
    ) =>
        (
            await fixture.Api.RequestUploadAsync(
                caller ?? F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, request),
                None
            )
        ).Value;

    [Fact]
    public async Task ALinkIsAddedReadyAtOnceWithNoUploadAndTheServerSetsTheKind()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        UploadAttachmentResponse plain = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com/manual.pdf")
        );
        UploadAttachmentResponse video = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://youtu.be/" + VideoId, " Install video ")
        );

        Assert.Null(plain.Upload);
        Assert.Equal(NoteAttachmentStatus.Ready, plain.Attachment.Status);
        Assert.Equal(NoteAttachmentKind.Link, plain.Attachment.Kind);
        Assert.Equal(NoteAttachmentKind.YouTube, video.Attachment.Kind);
        Assert.Equal(VideoId, video.Attachment.VideoId);
        Assert.Equal("Install video", video.Attachment.Title);
        ProjectNote stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        )
            .Value
            .Value;
        Assert.Equal(
            [plain.Attachment.Id, video.Attachment.Id],
            stored.Attachments.TakeLast(2).Select(link => link.Id)
        );
    }

    [Fact]
    public async Task AddingALinkIsAuditedOnceLikeAFile()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        await AddAsync(fixture, seed, LinkRequest("https://example.com", "T"));

        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.NoteAttachmentAdd, entry.Action);
        Assert.Contains("attachments", entry.ChangedFields);
    }

    [Fact]
    public async Task ALinkKeepsItsIdWhenTheNoteIsEditedAndItsOtherLinkChanges()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse added = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com/one")
        );

        ProjectNoteResponse edited = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    seed.NoteRef,
                    new ProjectNoteUpdateRequest("Edited"),
                    added.NoteEtag
                ),
                None
            )
        ).Value;

        NoteAttachmentResponse link = Assert.Single(
            edited.Attachments,
            attachment => attachment.Url is not null
        );
        Assert.Equal(added.Attachment.Id, link.Id);
        Assert.DoesNotContain("links", fixture.Audit.Entries[^1].ChangedFields);
    }

    [Fact]
    public async Task TheReadRouteAnswersWithTheLinksOwnAddressAndNoExpiry()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse added = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com/a?b=1")
        );

        AttachmentReadResponse read = (
            await fixture.Api.GetAttachmentReadAsync(
                F.Crew,
                new AttachmentRef(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Note.Value.Id,
                    added.Attachment.Id
                ),
                None
            )
        ).Value;

        Assert.Equal("https://example.com/a?b=1", read.Url);
        Assert.Null(read.ExpiresAt);
    }

    [Fact]
    public async Task ALinksTitleIsChangedThroughTheAttachmentRoute()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse added = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com", "Old")
        );
        AttachmentRef target = new(
            Vessels.Nasha,
            seed.Project.Value.Id,
            seed.Note.Value.Id,
            added.Attachment.Id
        );

        ProjectNoteResponse renamed = (
            await fixture.Api.UpdateAttachmentAsync(
                F.Editor,
                new UpdateAttachmentCommand(
                    target,
                    new UpdateAttachmentRequest { Title = "  New " }
                ),
                None
            )
        ).Value;
        Result<ProjectNoteResponse> withCaption =
            await fixture.Api.UpdateAttachmentAsync(
                F.Editor,
                new UpdateAttachmentCommand(
                    target,
                    new UpdateAttachmentRequest { Caption = "x" }
                ),
                None
            );
        ProjectNoteResponse cleared = (
            await fixture.Api.UpdateAttachmentAsync(
                F.Editor,
                new UpdateAttachmentCommand(
                    target,
                    new UpdateAttachmentRequest { Title = "" }
                ),
                None
            )
        ).Value;

        Assert.Equal(
            "New",
            renamed.Attachments.Single(a => a.Id == target.AttachmentId).Title
        );
        Assert.Equal(ErrorKind.Validation, withCaption.Error?.Kind);
        Assert.Null(
            cleared.Attachments.Single(a => a.Id == target.AttachmentId).Title
        );
        Assert.Equal(
            AuditActions.NoteAttachmentUpdate,
            fixture.Audit.Entries[^1].Action
        );
    }

    [Fact]
    public async Task AFilesCaptionIsChangedAndATitleIsRefusedForIt()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        AttachmentRef target = new(
            Vessels.Nasha,
            seed.Project.Value.Id,
            seed.Note.Value.Id,
            F.PhotoId
        );

        ProjectNoteResponse changed = (
            await fixture.Api.UpdateAttachmentAsync(
                F.Editor,
                new UpdateAttachmentCommand(
                    target,
                    new UpdateAttachmentRequest { Caption = " Bow " }
                ),
                None
            )
        ).Value;
        Result<ProjectNoteResponse> withTitle =
            await fixture.Api.UpdateAttachmentAsync(
                F.Editor,
                new UpdateAttachmentCommand(
                    target,
                    new UpdateAttachmentRequest { Title = "x" }
                ),
                None
            );

        Assert.Equal(
            "Bow",
            changed.Attachments.Single(a => a.Id == F.PhotoId).Caption
        );
        Assert.Equal(ErrorKind.Validation, withTitle.Error?.Kind);
    }

    [Theory]
    [InlineData("fileName")]
    [InlineData("contentType")]
    [InlineData("sizeBytes")]
    [InlineData("isMoney")]
    [InlineData("caption")]
    [InlineData("capture")]
    public async Task AFileFieldSentWithALinkIsRefused(string field)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentRequest request = field switch
        {
            "fileName" => LinkRequest("https://example.com") with
            {
                FileName = "a.jpg",
            },
            "contentType" => LinkRequest("https://example.com") with
            {
                ContentType = "image/jpeg",
            },
            "sizeBytes" => LinkRequest("https://example.com") with
            {
                SizeBytes = 5,
            },
            "isMoney" => LinkRequest("https://example.com") with
            {
                IsMoney = true,
            },
            "caption" => LinkRequest("https://example.com") with
            {
                Caption = "c",
            },
            _ => LinkRequest("https://example.com") with
            {
                Capture = F.SeededCapture,
            },
        };

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, request),
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(field, result.Error!.FieldErrors!.Keys);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ABadAddressRefusesTheLinkAndStoresNothing()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    LinkRequest("javascript:alert(1)")
                ),
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("url", result.Error!.FieldErrors!.Keys);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AUrlOrTitleSentWithAFileIsRefused()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    F.UploadRequest() with
                    {
                        Url = "https://example.com",
                    }
                ),
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("url", result.Error!.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Lookout)]
    public async Task ACallerBelowEditorCannotAddAndGetsNotFound(
        LogbookCaller caller
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.As(caller),
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    LinkRequest("https://example.com")
                ),
                None
            );

        // Signed out is refused as Forbidden (HTTP 401), the rest as 404.
        Assert.Equal(
            caller == LogbookCaller.Anonymous
                ? ErrorKind.Forbidden
                : ErrorKind.NotFound,
            result.Error?.Kind
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ALinkCountsAgainstTheLimitSharedWithFiles()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        List<NoteAttachment> files = Enumerable
            .Range(0, LogbookLimits.MaxAttachmentsPerNote - 1)
            .Select(fileIdx => new NoteAttachment(
                LogbookIds.NewId(),
                NoteAttachmentKind.Photo,
                "a.jpg",
                "image/jpeg",
                10,
                false,
                NoteAttachmentStatus.Ready
            ))
            .ToList();
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Attachments = files,
            },
            stored.ETag,
            None
        );

        Result<UploadAttachmentResponse> last =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    LinkRequest("https://example.com/last")
                ),
                None
            );
        Result<UploadAttachmentResponse> over =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    LinkRequest("https://example.com/over")
                ),
                None
            );

        Assert.True(last.IsSuccess, last.ToString());
        Assert.Equal(ErrorKind.Validation, over.Error?.Kind);
        Assert.Contains("attachments", over.Error!.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    public async Task SomeoneWhoCannotReadTheNoteNeverGetsItsLinks(
        LogbookCaller caller
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse added = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com")
        );

        Result<ProjectNoteListResponse> list = await fixture.Api.ListNotesAsync(
            F.As(caller),
            seed.ProjectRef,
            None
        );
        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.As(caller),
                new AttachmentRef(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Note.Value.Id,
                    added.Attachment.Id
                ),
                None
            );

        Assert.True(list.IsFailure);
        Assert.True(read.IsFailure);
    }

    [Fact]
    public async Task ALinkIsDeletedByIdLikeAFile()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse added = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com")
        );

        ProjectNoteResponse removed = (
            await fixture.Api.DeleteAttachmentAsync(
                F.Editor,
                new AttachmentRef(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Note.Value.Id,
                    added.Attachment.Id
                ),
                None
            )
        ).Value;

        Assert.DoesNotContain(removed.Attachments, attachment =>
            attachment.Id == added.Attachment.Id
        );
        Assert.Equal(
            AuditActions.NoteAttachmentRemove,
            fixture.Audit.Entries[^1].Action
        );
    }

    [Fact]
    public async Task EditingANoteNeverTouchesItsAttachments()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse added = await AddAsync(
            fixture,
            seed,
            LinkRequest("https://example.com")
        );
        ProjectNote before = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        )
            .Value
            .Value;

        await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                seed.NoteRef,
                new ProjectNoteUpdateRequest("Edited"),
                added.NoteEtag
            ),
            None
        );

        ProjectNote after = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        )
            .Value
            .Value;
        Assert.Equal(before.Attachments, after.Attachments);
    }

    [Fact]
    public async Task FilesSentWithTheNoteAreRefusedWithAMessagePointingToTheAttachmentRoute()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteRequest request = new(
            "Text",
            [new(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 10, false)]
        );

        Result<ProjectNoteResponse> result = await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(seed.ProjectRef, request),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("attachment route", result.Error!.Message);
        Assert.Contains("attachments", result.Error.FieldErrors!.Keys);
    }

    [Fact]
    public void AStoredLinkThatBreaksTheRulesFailsNoteValidation()
    {
        ProjectNote note = new(
            "n",
            "v",
            "p",
            "text",
            F.Now,
            [],
            Role.Editor,
            new AuditStamp("a", F.Now, "a", F.Now)
        );
        NoteAttachment good = Build("https://example.com").Value;

        Assert.True(
            LogbookRules
                .ValidateNote(note with { Attachments = [good] })
                .IsSuccess
        );
        Assert.True(
            LogbookRules
                .ValidateNote(
                    note with
                    {
                        Attachments =
                        [
                            good with
                            {
                                Url = "http://example.com",
                            },
                        ],
                    }
                )
                .IsFailure
        );
        Assert.True(
            LogbookRules
                .ValidateNote(
                    note with
                    {
                        Attachments = [good with { IsMoney = true }],
                    }
                )
                .IsFailure
        );
        Assert.True(
            LogbookRules
                .ValidateNote(
                    note with
                    {
                        Attachments =
                        [
                            good with
                            {
                                Kind = NoteAttachmentKind.YouTube,
                            },
                        ],
                    }
                )
                .IsFailure
        );
    }
}
