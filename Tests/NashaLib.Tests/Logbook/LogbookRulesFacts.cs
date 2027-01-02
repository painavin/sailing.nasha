/*
 * Module Name
 *
 *      LogbookRulesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      The pure logbook rules: validation at every limit's exact boundary,
 *      dates in UTC and in order, note authors, money attachments and the
 *      dashboard panels.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class LogbookRulesFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        8,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly AuditStamp _stamp = new(
        "actor",
        _now,
        "actor",
        _now
    );

    private static readonly LogbookOptions _options = new();

    private static Project ValidProject() =>
        new(
            "0193a0b0c0d07000800000000000000a",
            Vessels.Nasha,
            "Watermaker install",
            null,
            "Plumbing",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            null,
            _stamp
        );

    private static ProjectTask ValidTask() =>
        new(
            "t1",
            Vessels.Nasha,
            "p1",
            "Mount the membrane",
            ProjectTaskStatus.ToDo,
            null,
            "cccccccc-0000-4000-8000-000000000001",
            null,
            _stamp
        );

    private static NoteAttachment Photo(
        long size = 1024,
        bool isMoney = false
    ) =>
        new(
            LogbookIds.NewId(),
            NoteAttachmentKind.Photo,
            "photo.jpg",
            "image/jpeg",
            size,
            isMoney,
            NoteAttachmentStatus.Ready
        );

    private static NoteAttachment Pdf(bool isMoney = false) =>
        new(
            LogbookIds.NewId(),
            NoteAttachmentKind.Document,
            "receipt.pdf",
            "application/pdf",
            2048,
            isMoney,
            NoteAttachmentStatus.Ready
        );

    private static ProjectNote ValidNote(params NoteAttachment[] attachments) =>
        new(
            "n1",
            Vessels.Nasha,
            "p1",
            "Membrane mounted.",
            _now,
            attachments,
            Role.Editor,
            _stamp
        );

    private static void AssertInvalid(Result result) =>
        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);

    // ---- ValidateProject ----

    [Fact]
    public void AValidProjectPasses() =>
        Assert.True(
            LogbookRules.ValidateProject(ValidProject(), _options).IsSuccess
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AProjectNeedsATitle(string? title) =>
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Title = title!,
                },
                _options
            )
        );

    [Theory]
    [InlineData(LogbookLimits.MaxTitleLength, true)]
    [InlineData(LogbookLimits.MaxTitleLength + 1, false)]
    public void TheTitleIsLimitedExactly(int length, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Title = new string('t', length),
                    },
                    _options
                )
                .IsSuccess
        );

    [Theory]
    [InlineData(LogbookLimits.MaxDescriptionLength, true)]
    [InlineData(LogbookLimits.MaxDescriptionLength + 1, false)]
    public void TheDescriptionIsLimitedExactly(int length, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Description = new string('d', length),
                    },
                    _options
                )
                .IsSuccess
        );

    [Theory]
    [InlineData("Plumbing", true)]
    [InlineData("plumbing", false)]
    [InlineData("Plumbing ", false)]
    [InlineData("Sails", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheCategoryIsOneFromSettingsExactly(
        string? category,
        bool valid
    ) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Category = category!,
                    },
                    _options
                )
                .IsSuccess
        );

    [Fact]
    public void ConfiguredCategoriesReplaceTheDefaults()
    {
        LogbookOptions options = new() { Categories = ["Sails"] };

        Assert.True(
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Category = "Sails",
                    },
                    options
                )
                .IsSuccess
        );
        AssertInvalid(LogbookRules.ValidateProject(ValidProject(), options));
    }

    [Fact]
    public void AnUndefinedStatusOrPriorityIsRefused()
    {
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Status = (ProjectStatus)99,
                },
                _options
            )
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Priority = (ProjectPriority)(-1),
                },
                _options
            )
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ABlockedProjectMustSayWhy(string? reason) =>
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Status = ProjectStatus.Blocked,
                    BlockedReason = reason,
                },
                _options
            )
        );

    [Theory]
    [InlineData(1, true)]
    [InlineData(LogbookLimits.MaxBlockedReasonLength, true)]
    [InlineData(LogbookLimits.MaxBlockedReasonLength + 1, false)]
    public void TheBlockedReasonIsLimitedExactly(int length, bool valid)
    {
        Project project = ValidProject() with
        {
            Status = ProjectStatus.Blocked,
            BlockedReason = new string('r', length),
        };

        Assert.Equal(
            valid,
            LogbookRules.ValidateProject(project, _options).IsSuccess
        );
    }

    [Theory]
    [InlineData(ProjectStatus.Planned)]
    [InlineData(ProjectStatus.Active)]
    [InlineData(ProjectStatus.Complete)]
    [InlineData(ProjectStatus.Cancelled)]
    public void OnlyABlockedProjectHasABlockedReason(ProjectStatus status)
    {
        Assert.True(
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Status = status,
                        BlockedReason = null,
                    },
                    _options
                )
                .IsSuccess
        );
        Assert.True(
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Status = status,
                        BlockedReason = string.Empty,
                    },
                    _options
                )
                .IsSuccess
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Status = status,
                    BlockedReason = "Waiting for parts",
                },
                _options
            )
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Status = status,
                    BlockedReason = " ",
                },
                _options
            )
        );
    }

    [Fact]
    public void CompletedAndDueDatesMayEqualTheStartButNotPrecedeIt()
    {
        DateTimeOffset start = _now;
        Project project = ValidProject() with { StartDate = start };

        Assert.True(
            LogbookRules
                .ValidateProject(
                    project with
                    {
                        CompletedDate = start,
                        DueDate = start,
                    },
                    _options
                )
                .IsSuccess
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                project with
                {
                    CompletedDate = start.AddTicks(-1),
                },
                _options
            )
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                project with
                {
                    DueDate = start.AddTicks(-1),
                },
                _options
            )
        );
    }

    [Fact]
    public void DatesWithoutAStartAreNotOrdered()
    {
        Project project = ValidProject() with
        {
            CompletedDate = _now,
            DueDate = _now.AddYears(-1),
        };

        Assert.True(LogbookRules.ValidateProject(project, _options).IsSuccess);
    }

    [Fact]
    public void ProjectDatesMustBeUtc()
    {
        DateTimeOffset eastern = new(
            2026,
            12,
            8,
            7,
            0,
            0,
            TimeSpan.FromHours(-5)
        );

        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    StartDate = eastern,
                },
                _options
            )
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    CompletedDate = eastern,
                },
                _options
            )
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    DueDate = eastern,
                },
                _options
            )
        );
        Assert.True(
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        DueDate = eastern.ToUniversalTime(),
                    },
                    _options
                )
                .IsSuccess
        );
    }

    [Fact]
    public void MoneyIsNotNegativeAndZeroIsFine()
    {
        Assert.True(
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Money = new ProjectMoney(0m),
                    },
                    _options
                )
                .IsSuccess
        );
        Assert.True(
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Money = new ProjectMoney(null),
                    },
                    _options
                )
                .IsSuccess
        );
        AssertInvalid(
            LogbookRules.ValidateProject(
                ValidProject() with
                {
                    Money = new ProjectMoney(-0.01m),
                },
                _options
            )
        );
    }

    [Theory]
    [InlineData("USD", true)]
    [InlineData("EUR", true)]
    [InlineData("usd", false)]
    [InlineData("US", false)]
    [InlineData("USDX", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheCurrencyIsAThreeLetterCode(string? currency, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateProject(
                    ValidProject() with
                    {
                        Money = new ProjectMoney(10m, currency!),
                    },
                    _options
                )
                .IsSuccess
        );

    // ---- ValidateTask ----

    [Fact]
    public void AValidTaskPasses() =>
        Assert.True(LogbookRules.ValidateTask(ValidTask()).IsSuccess);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ATaskNeedsAName(string? name) =>
        AssertInvalid(
            LogbookRules.ValidateTask(ValidTask() with { Name = name! })
        );

    [Theory]
    [InlineData(LogbookLimits.MaxTaskNameLength, true)]
    [InlineData(LogbookLimits.MaxTaskNameLength + 1, false)]
    public void TheTaskNameIsLimitedExactly(int length, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateTask(
                    ValidTask() with
                    {
                        Name = new string('n', length),
                    }
                )
                .IsSuccess
        );

    [Theory]
    [InlineData(LogbookLimits.MaxTaskNotesLength, true)]
    [InlineData(LogbookLimits.MaxTaskNotesLength + 1, false)]
    public void TaskNotesAreLimitedExactly(int length, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateTask(
                    ValidTask() with
                    {
                        Notes = new string('n', length),
                    }
                )
                .IsSuccess
        );

    // The stored assignee is an object id (the API resolves person keys first);
    // nothing else is stored.
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("cccccccc-0000-4000-8000-000000000002", true)]
    [InlineData("navin", false)]
    [InlineData("navin@example.com", false)]
    [InlineData("45LuSPl_uYhgfDoA", false)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public void TheStoredAssigneeIsAnObjectId(string? assignedTo, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateTask(ValidTask() with { AssignedTo = assignedTo })
                .IsSuccess
        );

    [Fact]
    public void ATaskDueDateMustBeUtcAndItsStatusKnown()
    {
        AssertInvalid(
            LogbookRules.ValidateTask(
                ValidTask() with
                {
                    DueDate = new DateTimeOffset(
                        2026,
                        12,
                        8,
                        7,
                        0,
                        0,
                        TimeSpan.FromHours(-5)
                    ),
                }
            )
        );
        AssertInvalid(
            LogbookRules.ValidateTask(
                ValidTask() with
                {
                    Status = (ProjectTaskStatus)7,
                }
            )
        );
        Assert.True(
            LogbookRules
                .ValidateTask(
                    ValidTask() with
                    {
                        DueDate = _now,
                        Status = ProjectTaskStatus.Blocked,
                    }
                )
                .IsSuccess
        );
    }

    // ---- ValidateNote ----

    [Fact]
    public void AValidNotePasses() =>
        Assert.True(
            LogbookRules.ValidateNote(ValidNote(Photo(), Pdf())).IsSuccess
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    public void ANoteNeedsText(string? text) =>
        AssertInvalid(
            LogbookRules.ValidateNote(ValidNote() with { Text = text! })
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    public void ANoteWithAnAttachmentNeedsNoText(string? text) =>
        Assert.True(
            LogbookRules
                .ValidateNote(ValidNote(Photo()) with { Text = text! })
                .IsSuccess
        );

    [Fact]
    public void ANoteWithoutTextOrAttachmentsIsRefusedUnlessFilesFollow()
    {
        ProjectNote empty = ValidNote() with { Text = "  " };

        AssertInvalid(LogbookRules.ValidateNote(empty));
        Assert.True(
            LogbookRules.ValidateNote(empty, filesFollow: true).IsSuccess
        );
        Assert.True(LogbookRules.IsEmpty(empty));
        Assert.False(
            LogbookRules.IsEmpty(empty with { Attachments = [Photo()] })
        );
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(LogbookLimits.MaxNoteTextLength, true)]
    [InlineData(LogbookLimits.MaxNoteTextLength + 1, false)]
    public void NoteTextIsLimitedExactly(int length, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateNote(
                    ValidNote() with
                    {
                        Text = new string('x', length),
                    }
                )
                .IsSuccess
        );

    [Fact]
    public void RecordedAtMustBeUtc() =>
        AssertInvalid(
            LogbookRules.ValidateNote(
                ValidNote() with
                {
                    RecordedAt = _now.ToOffset(TimeSpan.FromHours(-5)),
                }
            )
        );

    [Theory]
    [InlineData(Role.Editor, true)]
    [InlineData(Role.Owner, true)]
    [InlineData(Role.Crew, false)]
    [InlineData(Role.Lookout, false)]
    [InlineData(Role.Public, false)]
    public void OnlyEditorsAndTheOwnerWriteNotes(Role author, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateNote(ValidNote() with { AuthorRole = author })
                .IsSuccess
        );

    [Theory]
    [InlineData(LogbookLimits.MaxAttachmentsPerNote, true)]
    [InlineData(LogbookLimits.MaxAttachmentsPerNote + 1, false)]
    public void AttachmentsPerNoteAreLimitedExactly(int count, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateNote(
                    ValidNote([
                        .. Enumerable.Range(0, count).Select(_ => Photo()),
                    ])
                )
                .IsSuccess
        );

    [Theory]
    [InlineData(0L, false)]
    [InlineData(-1L, false)]
    [InlineData(1L, true)]
    [InlineData(MediaLimits.CeilingMaxPhotoBytes, true)]
    [InlineData(MediaLimits.CeilingMaxPhotoBytes + 1, false)]
    public void StoredPhotoSizeIsLimitedAtTheRangeEnd(long size, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules.ValidateNote(ValidNote(Photo(size))).IsSuccess
        );

    [Theory]
    [InlineData(0L, false)]
    [InlineData(1L, true)]
    [InlineData(MediaLimits.MaxAttachmentBytes, true)]
    [InlineData(MediaLimits.MaxAttachmentBytes + 1, false)]
    public void StoredPdfSizeIsLimitedAtTheRangeEnd(long size, bool valid) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateNote(ValidNote(Pdf() with { SizeBytes = size }))
                .IsSuccess
        );

    [Fact]
    public void AnAttachmentNeedsAFileNameAndAContentType()
    {
        AssertInvalid(
            LogbookRules.ValidateNote(
                ValidNote(Photo() with { FileName = " " })
            )
        );
        AssertInvalid(
            LogbookRules.ValidateNote(
                ValidNote(Photo() with { FileName = null! })
            )
        );
        AssertInvalid(
            LogbookRules.ValidateNote(
                ValidNote(Photo() with { ContentType = "" })
            )
        );
    }

    [Theory]
    [InlineData(NoteAttachmentKind.Photo, "image/jpeg", true)]
    [InlineData(NoteAttachmentKind.Photo, "IMAGE/WEBP", true)]
    [InlineData(NoteAttachmentKind.Photo, "image/heic", false)]
    [InlineData(NoteAttachmentKind.Photo, "image/png", false)]
    [InlineData(NoteAttachmentKind.Photo, "image/", false)]
    [InlineData(NoteAttachmentKind.Photo, "application/pdf", false)]
    [InlineData(NoteAttachmentKind.Photo, "text/image/png", false)]
    [InlineData(NoteAttachmentKind.Document, "application/pdf", true)]
    [InlineData(NoteAttachmentKind.Document, "Application/PDF", true)]
    [InlineData(NoteAttachmentKind.Document, "image/png", false)]
    [InlineData(NoteAttachmentKind.Document, "application/pdfx", false)]
    [InlineData((NoteAttachmentKind)9, "application/pdf", false)]
    public void TheContentTypeMatchesTheKind(
        NoteAttachmentKind kind,
        string contentType,
        bool valid
    ) =>
        Assert.Equal(
            valid,
            LogbookRules
                .ValidateNote(
                    ValidNote(
                        Photo() with
                        {
                            Kind = kind,
                            ContentType = contentType,
                        }
                    )
                )
                .IsSuccess
        );

    // ---- People: AuthorName, AssigneeOf, LogbookPeople ----

    private static readonly Guid _navinId = new(
        "cccccccc-0000-4000-8000-000000000001"
    );

    private static readonly Guid _shannonId = new(
        "cccccccc-0000-4000-8000-000000000002"
    );

    private static readonly Guid _shoreId = new(
        "cccccccc-0000-4000-8000-000000000003"
    );

    private static LogbookPeople People(params PortalPerson[] people) =>
        LogbookPeople.From(people, _options);

    // The directory's ids in another format and case, so matching has to
    // normalise.
    private static readonly LogbookPeople _people = People(
        new(_navinId.ToString("B").ToUpperInvariant(), "Navin", ["owner"]),
        new(_shannonId.ToString("N"), "Shannon", ["editor", "crew"]),
        new(_shoreId.ToString("D"), "Sam Shore", ["lookout"])
    );

    private static ProjectNote NoteBy(string createdBy, Role role) =>
        ValidNote() with
        {
            AuthorRole = role,
            Stamp = new AuditStamp(createdBy, _now, createdBy, _now),
        };

    [Fact]
    public void TheAuthorIsNamedFromTheDirectoryByObjectId()
    {
        Assert.Equal(
            "Navin",
            LogbookRules.AuthorName(
                NoteBy(_navinId.ToString("D"), Role.Owner),
                _people
            )
        );
        Assert.Equal(
            "Shannon",
            LogbookRules.AuthorName(
                NoteBy(_shannonId.ToString("D"), Role.Editor),
                _people
            )
        );
    }

    [Theory]
    [InlineData(Role.Owner, "Owner")]
    [InlineData(Role.Editor, "Editor")]
    public void AnAuthorTheDirectoryNoLongerListsIsNamedByRole(
        Role role,
        string expected
    )
    {
        Assert.Equal(
            expected,
            LogbookRules.AuthorName(
                NoteBy("cccccccc-0000-4000-8000-0000000000ff", role),
                _people
            )
        );
        Assert.Equal(
            expected,
            LogbookRules.AuthorName(NoteBy("not-an-object-id", role), _people)
        );
        Assert.Equal(
            expected,
            LogbookRules.AuthorName(
                NoteBy(_navinId.ToString("D"), role),
                People()
            )
        );
    }

    [Fact]
    public void OnlyAssignableRolesAreOfferedSortedByName()
    {
        Assert.Equal(
            ["Navin", "Shannon"],
            _people.Assignable.Select(person => person.Name)
        );
        Assert.Equal(
            PersonKeys.For(IdentityKey.ForObjectId(_navinId)),
            _people.Assignable[0].Key
        );
        Assert.Equal(
            IdentityKey.ForObjectId(_shannonId),
            _people.AssignableObjectId(
                PersonKeys.For(IdentityKey.ForObjectId(_shannonId))
            )
        );
        Assert.Null(
            _people.AssignableObjectId(
                PersonKeys.For(IdentityKey.ForObjectId(_shoreId))
            )
        );
        Assert.Null(_people.AssignableObjectId(null));
        Assert.Equal("Sam Shore", _people.NameOf(_shoreId.ToString("D")));
    }

    [Fact]
    public void BadOrRepeatedDirectoryEntriesAreSkippedAndBlankNamesStandIn()
    {
        LogbookPeople people = People(
            new("navin@example.com", "Email Person", ["owner"]),
            new(_navinId.ToString("D"), " ", ["owner"]),
            new(_navinId.ToString("N"), "Second Navin", ["owner"])
        );

        LogbookAssignable only = Assert.Single(people.Assignable);
        Assert.Equal(LogbookPeople.UnnamedMember, only.Name);
        Assert.Equal(
            LogbookPeople.UnnamedMember,
            people.NameOf(_navinId.ToString("D"))
        );
    }

    [Fact]
    public void ATasksAssigneeIsTheirKeyAndNameElseUnknownMember()
    {
        ProjectTask Assigned(string? to) =>
            ValidTask() with
            {
                AssignedTo = to,
            };

        Assert.Equal(
            (PersonKeys.For(IdentityKey.ForObjectId(_navinId)), "Navin"),
            LogbookRules.AssigneeOf(Assigned(_navinId.ToString("D")), _people)
        );
        Assert.Equal(
            (null, null),
            LogbookRules.AssigneeOf(Assigned(null), _people)
        );
        Guid gone = Guid.NewGuid();
        Assert.Equal(
            (
                PersonKeys.For(IdentityKey.ForObjectId(gone)),
                LogbookPeople.UnknownMember
            ),
            LogbookRules.AssigneeOf(Assigned(gone.ToString("D")), _people)
        );
        Assert.Equal(
            (null, LogbookPeople.UnknownMember),
            LogbookRules.AssigneeOf(Assigned("legacy-key"), _people)
        );
    }

    // ---- VisibleAttachments ----

    [Theory]
    [InlineData(new Role[0], false)]
    [InlineData(new[] { Role.Crew }, false)]
    [InlineData(new[] { Role.Lookout }, false)]
    [InlineData(new[] { Role.Editor }, true)]
    [InlineData(new[] { Role.Owner }, true)]
    [InlineData(new[] { Role.Crew, Role.Editor }, true)]
    public void MoneyAttachmentsOnlyForThoseWhoCanReadMoney(
        Role[] roles,
        bool seesMoney
    )
    {
        NoteAttachment receipt = Pdf(isMoney: true);
        NoteAttachment before = Photo();
        NoteAttachment manual = Pdf();
        NoteAttachment after = Photo();
        ProjectNote note = ValidNote(before, receipt, manual, after);

        IReadOnlyList<NoteAttachment> visible = LogbookRules.VisibleAttachments(
            note,
            roles.ToHashSet()
        );

        NoteAttachment[] expected = seesMoney
            ? [before, receipt, manual, after]
            : [before, manual, after];
        Assert.Equal(expected, visible);
    }

    // ---- CheckMoneyEdit ----

    // No role writes the Logbook without Money today, so the API can't reach
    // this refusal; the rule is tested here.
    [Theory]
    [InlineData(new Role[0], true, false)]
    [InlineData(new[] { Role.Crew }, true, false)]
    [InlineData(new[] { Role.Lookout }, true, false)]
    [InlineData(new[] { Role.Crew, Role.Lookout }, true, false)]
    [InlineData(new[] { Role.Editor }, true, true)]
    [InlineData(new[] { Role.Owner }, true, true)]
    [InlineData(new Role[0], false, true)]
    [InlineData(new[] { Role.Crew }, false, true)]
    public void MoneyIsRefusedFromAnyoneWhoCantEditIt(
        Role[] roles,
        bool carriesMoney,
        bool allowed
    )
    {
        Result result = LogbookRules.CheckMoneyEdit(
            carriesMoney,
            roles.ToHashSet()
        );

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            AssertInvalid(result);
        }
    }

    // ---- PanelsFor and IsOverdue ----

    private static Project ProjectWith(
        ProjectStatus status,
        ProjectPriority priority = ProjectPriority.Normal
    ) =>
        ValidProject() with
        {
            Status = status,
            Priority = priority,
            BlockedReason = status == ProjectStatus.Blocked ? "Parts" : null,
        };

    [Theory]
    [InlineData(ProjectStatus.Planned, new[] { DashboardPanel.Planned })]
    [InlineData(ProjectStatus.Active, new[] { DashboardPanel.Active })]
    [InlineData(ProjectStatus.Blocked, new[] { DashboardPanel.Blocked })]
    [InlineData(ProjectStatus.Complete, new[] { DashboardPanel.Completed })]
    [InlineData(ProjectStatus.Cancelled, new[] { DashboardPanel.Cancelled })]
    public void EachStatusHasItsPanelAndEveryProjectIsInRecentlyUpdated(
        ProjectStatus status,
        DashboardPanel[] expected
    ) =>
        Assert.Equal(
            expected.Append(DashboardPanel.RecentlyUpdated).ToHashSet(),
            LogbookRules.PanelsFor(ProjectWith(status), overdueTasks: 0)
        );

    [Theory]
    [InlineData(ProjectStatus.Planned, true)]
    [InlineData(ProjectStatus.Active, true)]
    [InlineData(ProjectStatus.Blocked, true)]
    [InlineData(ProjectStatus.Complete, false)]
    [InlineData(ProjectStatus.Cancelled, false)]
    public void HighPriorityCountsOnlyOpenProjects(
        ProjectStatus status,
        bool expected
    )
    {
        Assert.Equal(
            expected,
            LogbookRules
                .PanelsFor(ProjectWith(status, ProjectPriority.High), 0)
                .Contains(DashboardPanel.HighPriority)
        );
        Assert.DoesNotContain(
            DashboardPanel.HighPriority,
            LogbookRules.PanelsFor(
                ProjectWith(status, ProjectPriority.Normal),
                0
            )
        );
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    public void AProjectWithAnOverdueTaskIsInOverdueTasks(
        int overdue,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            LogbookRules
                .PanelsFor(ProjectWith(ProjectStatus.Active), overdue)
                .Contains(DashboardPanel.OverdueTasks)
        );

    [Fact]
    public void AProjectCanBeInSeveralPanels() =>
        Assert.Equal(
            new HashSet<DashboardPanel>
            {
                DashboardPanel.Blocked,
                DashboardPanel.HighPriority,
                DashboardPanel.OverdueTasks,
                DashboardPanel.RecentlyUpdated,
            },
            LogbookRules.PanelsFor(
                ProjectWith(ProjectStatus.Blocked, ProjectPriority.High),
                2
            )
        );

    private static readonly TimeZoneInfo _eastern =
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    // 7 December 2026, 23:30 on the boat (EST, UTC-5), which is already 8
    // December in UTC.
    private static readonly BoatCalendar _lateEvening = new(
        _eastern,
        new DateTimeOffset(2026, 12, 8, 4, 30, 0, TimeSpan.Zero)
    );

    private static ProjectTask DueAt(
        DateTimeOffset? due,
        ProjectTaskStatus status = ProjectTaskStatus.ToDo
    ) => ValidTask() with { DueDate = due, Status = status };

    [Fact]
    public void TheBoatsDayTurnsOverAtItsOwnMidnight() =>
        Assert.Equal(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero),
            _lateEvening.Today
        );

    [Fact]
    public void DueTodayOnTheBoatIsNotOverdueEvenAfterUtcMidnight()
    {
        DateTimeOffset dueThisMorningOnBoat = new(
            2026,
            12,
            7,
            14,
            0,
            0,
            TimeSpan.Zero
        );

        Assert.False(
            LogbookRules.IsOverdue(
                DueAt(dueThisMorningOnBoat),
                ProjectWith(ProjectStatus.Active),
                _lateEvening
            )
        );
    }

    [Fact]
    public void DueYesterdayOnTheBoatIsOverdueByAMinute()
    {
        // 23:59 on 6 December, boat time.
        DateTimeOffset lastMinuteOfYesterday = new(
            2026,
            12,
            7,
            4,
            59,
            0,
            TimeSpan.Zero
        );
        DateTimeOffset firstMinuteOfToday = new(
            2026,
            12,
            7,
            5,
            0,
            0,
            TimeSpan.Zero
        );

        Assert.True(
            LogbookRules.IsOverdue(
                DueAt(lastMinuteOfYesterday),
                ProjectWith(ProjectStatus.Active),
                _lateEvening
            )
        );
        Assert.False(
            LogbookRules.IsOverdue(
                DueAt(firstMinuteOfToday),
                ProjectWith(ProjectStatus.Active),
                _lateEvening
            )
        );
    }

    [Fact]
    public void DoneTasksTasksWithoutADueDateAndClosedProjectsAreNeverOverdue()
    {
        DateTimeOffset longAgo = _lateEvening.Now.AddYears(-1);

        Assert.False(
            LogbookRules.IsOverdue(
                DueAt(longAgo, ProjectTaskStatus.Done),
                ProjectWith(ProjectStatus.Active),
                _lateEvening
            )
        );
        Assert.False(
            LogbookRules.IsOverdue(
                DueAt(null),
                ProjectWith(ProjectStatus.Active),
                _lateEvening
            )
        );
        Assert.False(
            LogbookRules.IsOverdue(
                DueAt(longAgo),
                ProjectWith(ProjectStatus.Complete),
                _lateEvening
            )
        );
        Assert.False(
            LogbookRules.IsOverdue(
                DueAt(longAgo),
                ProjectWith(ProjectStatus.Cancelled),
                _lateEvening
            )
        );
        Assert.True(
            LogbookRules.IsOverdue(
                DueAt(longAgo, ProjectTaskStatus.Blocked),
                ProjectWith(ProjectStatus.Blocked),
                _lateEvening
            )
        );
    }

    // ---- Field errors (RFC 9457 "errors", keyed by wire names) ----

    private static IReadOnlyDictionary<string, string[]> FieldsOf(
        Result result
    ) =>
        Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(
            result.Error?.FieldErrors
        );

    [Fact]
    public void EveryProjectProblemIsReportedUnderItsField()
    {
        Project project = ValidProject() with
        {
            Title = "",
            Description = new string(
                'd',
                LogbookLimits.MaxDescriptionLength + 1
            ),
            Category = "Sails",
            Status = ProjectStatus.Planned,
            BlockedReason = "Parts",
            StartDate = _now,
            CompletedDate = _now.AddDays(-1),
            DueDate = _now.ToOffset(TimeSpan.FromHours(2)).AddDays(-1),
            Money = new ProjectMoney(-1m, "usd"),
        };

        IReadOnlyDictionary<string, string[]> fields = FieldsOf(
            LogbookRules.ValidateProject(project, _options)
        );

        Assert.Equal(
            [
                "title",
                "description",
                "category",
                "blockedReason",
                "dueDate",
                "completedDate",
                "money.budget",
                "money.currency",
            ],
            fields.Keys
        );
        Assert.Equal(2, fields["dueDate"].Length);
        Assert.Equal(
            fields["title"][0],
            LogbookRules.ValidateProject(project, _options).Error?.Message
        );
    }

    [Fact]
    public void EveryTaskProblemIsReportedUnderItsField()
    {
        ProjectTask task = ValidTask() with
        {
            Name = " ",
            Status = (ProjectTaskStatus)9,
            Notes = new string('n', LogbookLimits.MaxTaskNotesLength + 1),
            DueDate = _now.ToOffset(TimeSpan.FromHours(-5)),
            AssignedTo = "rigger",
        };

        Assert.Equal(
            ["name", "status", "notes", "dueDate", "assignedTo"],
            FieldsOf(LogbookRules.ValidateTask(task)).Keys
        );
    }

    [Fact]
    public void AttachmentProblemsNameTheirIndex()
    {
        ProjectNote note = ValidNote(
            Photo(),
            Photo(size: 0),
            Pdf() with
            {
                ContentType = "image/png",
            }
        ) with
        {
            Text = "",
        };

        Assert.Equal(
            ["attachments[1]", "attachments[2]"],
            FieldsOf(LogbookRules.ValidateNote(note)).Keys
        );
    }

    [Fact]
    public void RefusedMoneyIsReportedUnderMoney() =>
        Assert.Equal(
            ["money"],
            FieldsOf(
                LogbookRules.CheckMoneyEdit(
                    carriesMoney: true,
                    new HashSet<Role> { Role.Crew }
                )
            ).Keys
        );
}
