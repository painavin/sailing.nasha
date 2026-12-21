/*
 * Module Name
 *
 *      GuideFacts.cs
 *
 * Reference
 *
 *      docs/architecture/site/locker.md section 7
 *      docs/architecture/content/posts.md section 3.4
 *      docs/architecture/content/post-media.md section 6
 *
 * Abstract
 *
 *      The Captain's Locker on the server: guide is an allowed kind and an
 *      unknown one is still refused, the Journal read leaves guides out on
 *      request, a Draft or Unpublished guide and a guide above the caller's
 *      audience never reach a reader, a PDF read link follows the post's
 *      audience, a PDF is not a cover, and the checks of a PDF upload.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class GuideFacts
{
    private const string PdfId = "pdf00000000000000001";

    private static PostMedia Pdf() =>
        new(
            PdfId,
            PostMediaStatus.Ready,
            "manual.pdf",
            "application/pdf",
            5000
        );

    private static IReadOnlyList<string> Kinds(
        Result<JournalReadResult> result
    ) => [.. result.Value.Page.Posts.Select(post => post.Kind)];

    [Fact]
    public void GuideIsAKnownKindAndAnUnknownOneIsStillRefused()
    {
        Assert.True(PostKinds.IsKnown("guide"));
        Assert.Contains("guide", PostKinds.All);
        Assert.False(PostKinds.IsKnown("guides"));
        Assert.False(PostKinds.IsKnown(null));
        PostFields guide = new(
            PostKinds.Guide,
            "body",
            PostAudience.Public,
            PostState.Draft
        );
        PostFields unknown = guide with { Kind = "page" };

        Assert.True(PostRules.CheckShape(guide).IsSuccess);
        Assert.Contains(
            "kind",
            PostRules.CheckShape(unknown).Error!.FieldErrors!.Keys
        );
    }

    [Fact]
    public async Task ASavedGuideIsStoredWithItsKind()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> saved = await fixture.SaveAsync(
            ContentApiFixture.As(LogbookCaller.Editor),
            ContentApiFixture.PostId(1),
            ContentApiFixture.Write(create: true, kind: PostKinds.Guide)
        );

        Assert.True(saved.IsSuccess);
        Assert.Equal(
            PostKinds.Guide,
            fixture.Store.Find(ContentApiFixture.PostId(1))!.Kind
        );
    }

    [Fact]
    public async Task ExcludingGuidesLeavesThemOutAndTheKindFilterFindsOnlyThem()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, kind: PostKinds.Blog);
        fixture.Seed(2, kind: PostKinds.Guide);
        fixture.Seed(3, kind: PostKinds.Journal);

        Result<JournalReadResult> journal = await fixture.ReadAsync(
            NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { ExcludeKind = "guide" }
        );
        Result<JournalReadResult> guides = await fixture.ReadAsync(
            NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Kind = "guide" }
        );
        Result<JournalReadResult> everything = await fixture.ReadAsync(
            NashaPrincipal.Anonymous
        );

        Assert.DoesNotContain("guide", Kinds(journal));
        Assert.Equal(2, journal.Value.Page.Posts.Count);
        Assert.Equal(["guide"], Kinds(guides));
        Assert.Equal(3, everything.Value.Page.Posts.Count);
    }

    [Fact]
    public async Task AnUnknownExcludedKindIsRefusedByField()
    {
        ContentApiFixture fixture = new();

        Result<JournalReadResult> result = await fixture.ReadAsync(
            NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { ExcludeKind = "page" }
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("excludeKind", result.Error.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 1)]
    [InlineData(LogbookCaller.Guest, 1)]
    [InlineData(LogbookCaller.Lookout, 1)]
    [InlineData(LogbookCaller.Crew, 2)]
    [InlineData(LogbookCaller.Editor, 3)]
    [InlineData(LogbookCaller.Owner, 4)]
    public async Task TheLockerListHoldsOnlyPublishedGuidesUpToTheCallersAudience(
        LogbookCaller caller,
        int expected
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, kind: PostKinds.Guide);
        fixture.Seed(2, kind: PostKinds.Guide, audience: PostAudience.Crew);
        fixture.Seed(3, kind: PostKinds.Guide, audience: PostAudience.Editor);
        fixture.Seed(4, kind: PostKinds.Guide, audience: PostAudience.Owner);
        fixture.Seed(5, PostState.Draft, kind: PostKinds.Guide);
        fixture.Seed(6, PostState.Unpublished, kind: PostKinds.Guide);

        Result<JournalReadResult> result = await fixture.ReadAsync(
            ContentApiFixture.As(caller),
            new JournalQuery(Vessels.Nasha) { Kind = "guide" }
        );

        Assert.Equal(expected, result.Value.Page.Posts.Count);
        Assert.All(result.Value.Page.Posts, post =>
            Assert.Equal(PostState.Published, post.State)
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ADraftGuideAndAnOwnerGuideByIdAreNotFoundBelowEditor(
        LogbookCaller caller
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, kind: PostKinds.Guide);
        fixture.Seed(2, kind: PostKinds.Guide, audience: PostAudience.Owner);

        foreach (int number in new[] { 1, 2 })
        {
            Result<JournalReadResult> result = await fixture.ReadAsync(
                ContentApiFixture.As(caller),
                new JournalQuery(Vessels.Nasha)
                {
                    PostId = ContentApiFixture.PostId(number),
                }
            );

            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        }
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ADraftOrUnpublishedNamedGuideIsNotFoundBelowEditor(
        LogbookCaller caller
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            kind: PostKinds.Guide,
            postId: "float-plan"
        );
        fixture.Seed(
            2,
            PostState.Unpublished,
            kind: PostKinds.Guide,
            postId: "sailing-with-us"
        );

        foreach (string name in new[] { "float-plan", "sailing-with-us" })
        {
            Result<JournalReadResult> result = await fixture.ReadAsync(
                ContentApiFixture.As(caller),
                new JournalQuery(Vessels.Nasha) { PostId = name }
            );

            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        }
    }

    [Fact]
    public async Task APublishedNamedGuideIsFoundByNameAndAnEditorSeesADraftOne()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, kind: PostKinds.Guide, postId: "sailing-with-us");
        fixture.Seed(
            2,
            PostState.Draft,
            kind: PostKinds.Guide,
            postId: "float-plan"
        );

        Result<JournalReadResult> anyone = await fixture.ReadAsync(
            NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { PostId = "sailing-with-us" }
        );
        Result<JournalReadResult> editor = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha) { PostId = "float-plan" }
        );

        Assert.Equal("sailing-with-us", anyone.Value.Page.Posts[0].PostId);
        Assert.Equal("float-plan", editor.Value.Page.Posts[0].PostId);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, PostAudience.Public, true)]
    [InlineData(LogbookCaller.Anonymous, PostAudience.Crew, false)]
    [InlineData(LogbookCaller.Crew, PostAudience.Crew, true)]
    [InlineData(LogbookCaller.Crew, PostAudience.Owner, false)]
    [InlineData(LogbookCaller.Owner, PostAudience.Owner, true)]
    public async Task APdfReadLinkIsMadeOnlyForAGuideTheCallerMayRead(
        LogbookCaller caller,
        PostAudience audience,
        bool linked
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            kind: PostKinds.Guide,
            audience: audience,
            media: [Pdf()]
        );

        Result<JournalReadResult> result = await fixture.ReadAsync(
            ContentApiFixture.As(caller),
            new JournalQuery(Vessels.Nasha) { Kind = "guide" }
        );

        PostResponse? post = result.Value.Page.Posts.SingleOrDefault();
        Assert.Equal(linked, post is not null);
        if (post is not null)
        {
            Assert.NotNull(post.Media.Single().Url);
        }
    }

    [Fact]
    public async Task ADraftGuidesPdfLinkIsOnlyForEditorAndOwner()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, kind: PostKinds.Guide, media: [Pdf()]);

        Result<JournalReadResult> editor = await fixture.ReadAsync(
            ContentApiFixture.As(LogbookCaller.Editor),
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(1),
            }
        );
        Result<JournalReadResult> crew = await fixture.ReadAsync(
            ContentApiFixture.As(LogbookCaller.Crew),
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(1),
            }
        );

        Assert.NotNull(editor.Value.Page.Posts.Single().Media.Single().Url);
        Assert.Equal(ErrorKind.NotFound, crew.Error!.Kind);
    }

    [Fact]
    public async Task APdfCannotBeTheCoverOfAPublishedPost()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, kind: PostKinds.Guide, media: [Pdf()]);

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.As(LogbookCaller.Editor),
            ContentApiFixture.PostId(1),
            ContentApiFixture.Write(
                PostState.Published,
                kind: PostKinds.Guide
            ) with
            {
                CoverMediaId = PdfId,
            }
        );

        Assert.Contains("coverMediaId", result.Error!.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData("application/pdf", 1, true)]
    [InlineData("application/pdf", 52_428_800, true)]
    [InlineData("application/pdf", 52_428_801, false)]
    [InlineData("application/pdf", 0, false)]
    [InlineData("APPLICATION/PDF", 1000, true)]
    [InlineData("image/jpeg", 1_000_001, false)]
    [InlineData("image/jpeg", 1_000_000, true)]
    public void ThePostMediaSizeLimitFollowsTheType(
        string type,
        long size,
        bool accepted
    )
    {
        string? problem = MediaFiles.PostMediaSizeProblem(
            type,
            size,
            new MediaOptions().Limits
        );

        Assert.Equal(accepted, problem is null);
    }

    [Theory]
    [InlineData("application/pdf", true)]
    [InlineData("image/jpeg", true)]
    [InlineData("image/webp", true)]
    [InlineData("image/png", false)]
    [InlineData("application/zip", false)]
    [InlineData(null, false)]
    public void APostTakesPhotosAndPdfsOnly(string? type, bool accepted)
    {
        Assert.Equal(accepted, MediaFiles.PostMediaTypeProblem(type) is null);
    }

    [Theory]
    [InlineData("/locker/")]
    [InlineData("/locker/guide/")]
    public void TheLockerPagesAreOnTheVisitAllowList(string page)
    {
        Assert.Equal(page, NashaLib.Common.Visits.VisitPaths.Classify(page));
        Assert.Contains(page, NashaLib.Common.Visits.VisitPaths.Pages);
    }
}
