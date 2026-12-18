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
 *      Links on a project note: the address rules, YouTube id extraction, the
 *      attachment limit, creating and editing links through LogbookApi, files
 *      sent with the note still refused, visibility and audit.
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
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookNoteLinkFacts
{
    private const string VideoId = "dQw4w9WgXcQ";

    private static CancellationToken None => CancellationToken.None;

    private static Result<IReadOnlyList<NoteAttachment>> Build(
        string? url,
        string? title = null,
        int others = 0
    ) => NoteLinks.Build([new NoteLinkInput(url, title)], others);

    [Theory]
    [InlineData("https://example.com/boat", "https://example.com/boat")]
    [InlineData("  HTTPS://Example.COM/a%20b", "https://example.com/a%20b")]
    [InlineData(
        "https://example.com:8443/x?y=1#z",
        "https://example.com:8443/x?y=1#z"
    )]
    public void AnHttpsAddressIsAccepted(string url, string stored)
    {
        NoteAttachment link = Assert.Single(Build(url).Value);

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
        Result<IReadOnlyList<NoteAttachment>> result = Build(url);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("links[0].url", result.Error!.FieldErrors!.Keys);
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
            Assert
                .Single(Build("https://example.com", "  Rig survey ").Value)
                .Title
        );
        Assert.Null(
            Assert.Single(Build("https://example.com", "   ").Value).Title
        );
        Assert.True(
            Build(
                "https://example.com",
                new string('t', LogbookLimits.MaxLinkTitleLength)
            ).IsSuccess
        );

        Result<IReadOnlyList<NoteAttachment>> tooLong = Build(
            "https://example.com",
            new string('t', LogbookLimits.MaxLinkTitleLength + 1)
        );
        Assert.Contains("links[0].title", tooLong.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public void EveryBadLinkIsReportedByItsPosition()
    {
        Result<IReadOnlyList<NoteAttachment>> result = NoteLinks.Build(
            [
                new("https://example.com", null),
                new("http://example.com", null),
                new("https://example.org", new string('t', 121)),
            ],
            0
        );

        Assert.Equal(
            ["links[1].url", "links[2].title"],
            result.Error!.FieldErrors!.Keys.Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [InlineData(0, LogbookLimits.MaxAttachmentsPerNote, true)]
    [InlineData(0, LogbookLimits.MaxAttachmentsPerNote + 1, false)]
    [InlineData(4, LogbookLimits.MaxAttachmentsPerNote - 4, true)]
    [InlineData(4, LogbookLimits.MaxAttachmentsPerNote - 3, false)]
    public void AFileAndLinkTogetherMakeAtMostTheLimitOfAttachments(
        int files,
        int links,
        bool allowed
    )
    {
        List<NoteLinkInput?> inputs = Enumerable
            .Range(0, links)
            .Select(linkIdx => new NoteLinkInput(
                $"https://example.com/{linkIdx}",
                null
            ))
            .ToList<NoteLinkInput?>();

        Result<IReadOnlyList<NoteAttachment>> result = NoteLinks.Build(
            inputs,
            files
        );

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Contains("links", result.Error!.FieldErrors!.Keys);
        }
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
        NoteAttachment link = Assert.Single(Build(url).Value);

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
        NoteAttachment link = Assert.Single(Build(url).Value);

        Assert.Equal(NoteAttachmentKind.Link, link.Kind);
        Assert.Null(link.VideoId);
    }

    [Fact]
    public async Task ANoteIsCreatedWithLinksAndTheServerSetsTheKind()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteRequest request = F.NoteRequest() with
        {
            Links =
            [
                new("https://youtu.be/" + VideoId, " Install video "),
                new("https://example.com/manual.pdf", null),
            ],
        };

        ProjectNoteResponse created = (
            await fixture.Api.CreateNoteAsync(
                F.Editor,
                new CreateNoteCommand(seed.ProjectRef, request),
                None
            )
        ).Value;

        Assert.Equal(
            [NoteAttachmentKind.YouTube, NoteAttachmentKind.Link],
            created.Attachments.Select(attachment => attachment.Kind)
        );
        Assert.Equal(VideoId, created.Attachments[0].VideoId);
        Assert.Equal("Install video", created.Attachments[0].Title);
        Assert.Equal(
            "https://example.com/manual.pdf",
            created.Attachments[1].Url
        );
        ProjectNote stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                created.Id,
                None
            )
        )
            .Value
            .Value;
        Assert.Equal(2, stored.Attachments.Count);
        Assert.Contains("links", fixture.Audit.Entries[^1].ChangedFields);
    }

    [Fact]
    public async Task LinksCanBeReadByCrewWhoSeeNotes()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(
                seed.ProjectRef,
                F.NoteRequest() with
                {
                    Links = [new("https://example.com", null)],
                }
            ),
            None
        );

        ProjectNoteListResponse asCrew = (
            await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None)
        ).Value;

        Assert.Contains(asCrew.Notes, note =>
            note.Attachments.Any(attachment =>
                attachment.Url == "https://example.com/"
            )
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    public async Task SomeoneWhoCannotReadTheNoteNeverGetsItsLinks(
        LogbookCaller caller
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(
                seed.ProjectRef,
                F.NoteRequest() with
                {
                    Links = [new("https://example.com", null)],
                }
            ),
            None
        );

        Result<ProjectNoteListResponse> result =
            await fixture.Api.ListNotesAsync(
                F.As(caller),
                seed.ProjectRef,
                None
            );

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task AnInvalidLinkRefusesTheWholeNote()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteRequest request = F.NoteRequest() with
        {
            Links =
            [
                new("https://example.com", null),
                new("javascript:alert(1)", null),
            ],
        };

        Result<ProjectNoteResponse> result = await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, request),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("links[1].url", result.Error!.FieldErrors!.Keys);
        Assert.Single(
            (
                await fixture.Store.ListNotesAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task FilesSentWithTheNoteAreRefusedWithAMessagePointingToTheUploadRoute()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteRequest request = new(
            "Text",
            [new(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 10, false)]
        )
        {
            Links = [new("https://example.com", null)],
        };

        Result<ProjectNoteResponse> result = await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(seed.ProjectRef, request),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("upload route", result.Error!.Message);
        Assert.Contains("attachments", result.Error.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AFileRequestCannotSmuggleInALinkKind()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteRequest request = new(
            "Text",
            [new(NoteAttachmentKind.YouTube, "x", "x", 1, false)]
        );

        Result<ProjectNoteResponse> result = await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(seed.ProjectRef, request),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task EditingReplacesTheLinksAndKeepsFilesWhileOmittingLinksChangesNothing()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = (
            await fixture.Api.CreateNoteAsync(
                F.Editor,
                new CreateNoteCommand(
                    seed.ProjectRef,
                    F.NoteRequest() with
                    {
                        Links = [new("https://example.com/one", null)],
                    }
                ),
                None
            )
        ).Value;

        ProjectNoteResponse untouched = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    new NoteRef(
                        Vessels.Nasha,
                        seed.Project.Value.Id,
                        created.Id
                    ),
                    new ProjectNoteUpdateRequest("Edited"),
                    created.Etag
                ),
                None
            )
        ).Value;
        Assert.Equal(
            "https://example.com/one",
            Assert.Single(untouched.Attachments).Url
        );
        Assert.DoesNotContain("links", fixture.Audit.Entries[^1].ChangedFields);

        ProjectNoteResponse replaced = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    new NoteRef(
                        Vessels.Nasha,
                        seed.Project.Value.Id,
                        created.Id
                    ),
                    new ProjectNoteUpdateRequest("Edited")
                    {
                        Links = [new("https://youtu.be/" + VideoId, "Video")],
                    },
                    untouched.Etag
                ),
                None
            )
        ).Value;
        Assert.Equal(
            NoteAttachmentKind.YouTube,
            Assert.Single(replaced.Attachments).Kind
        );
        Assert.Contains("links", fixture.Audit.Entries[^1].ChangedFields);

        ProjectNoteResponse cleared = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    new NoteRef(
                        Vessels.Nasha,
                        seed.Project.Value.Id,
                        created.Id
                    ),
                    new ProjectNoteUpdateRequest("Edited") { Links = [] },
                    replaced.Etag
                ),
                None
            )
        ).Value;
        Assert.Empty(cleared.Attachments);
    }

    [Fact]
    public async Task EditingKeepsStoredFilesAndCountsThemAgainstTheLimit()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        List<NoteAttachment> files = Enumerable
            .Range(0, 4)
            .Select(fileIdx => new NoteAttachment(
                $"f{fileIdx}",
                NoteAttachmentKind.Photo,
                "a.jpg",
                "image/jpeg",
                10,
                false,
                NoteAttachmentStatus.Ready
            ))
            .ToList();
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        Versioned<ProjectNote> withFiles = (
            await fixture.Store.ReplaceNoteAsync(
                stored.Value with
                {
                    Attachments = files,
                },
                stored.ETag,
                None
            )
        ).Value;
        NoteRef noteRef = new(
            Vessels.Nasha,
            seed.Project.Value.Id,
            seed.Note.Value.Id
        );

        Result<ProjectNoteResponse> tooMany = await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                noteRef,
                new ProjectNoteUpdateRequest("x")
                {
                    Links =
                    [
                        .. Enumerable
                            .Range(0, LogbookLimits.MaxAttachmentsPerNote - 3)
                            .Select(linkIdx => new NoteLinkRequest(
                                $"https://example.com/{linkIdx}",
                                null
                            )),
                    ],
                },
                withFiles.ETag
            ),
            None
        );
        Result<ProjectNoteResponse> allowed = await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                noteRef,
                new ProjectNoteUpdateRequest("x")
                {
                    Links =
                    [
                        .. Enumerable
                            .Range(0, LogbookLimits.MaxAttachmentsPerNote - 4)
                            .Select(linkIdx => new NoteLinkRequest(
                                $"https://example.com/{linkIdx}",
                                null
                            )),
                    ],
                },
                withFiles.ETag
            ),
            None
        );

        Assert.Equal(ErrorKind.Validation, tooMany.Error?.Kind);
        Assert.Equal(
            LogbookLimits.MaxAttachmentsPerNote,
            allowed.Value.Attachments.Count
        );
        Assert.Equal(
            4,
            allowed.Value.Attachments.Count(attachment =>
                attachment.Kind == NoteAttachmentKind.Photo
            )
        );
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
        NoteAttachment good = Assert.Single(Build("https://example.com").Value);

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
