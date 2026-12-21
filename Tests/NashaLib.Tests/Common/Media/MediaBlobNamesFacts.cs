/*
 * Module Name
 *
 *      MediaBlobNamesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 6
 *
 * Abstract
 *
 *      Which blob names the media stores accept: a note's file and a post's
 *      photo, never a path that leaves its folder; and that the logbook's
 *      orphan scan still does not recognise (so never deletes) a post photo.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class MediaBlobNamesFacts
{
    private const string PostId = "01JF3K8Z4Q";

    [Fact]
    public void TheServerNamesANoteFileAndOnlyThatShapeIsAccepted()
    {
        string noteId = LogbookIds.NewId();
        string attachmentId = LogbookIds.NewId();

        string name = NoteMedia.BlobName(Vessels.Nasha, noteId, attachmentId);

        Assert.Equal($"nasha/{noteId}/{attachmentId}", name);
        Assert.True(MediaBlobNames.IsValid(name));
        Assert.StartsWith(
            NoteMedia.NotePrefix(Vessels.Nasha, noteId),
            name,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void APostPhotoNameFromTheContractIsAccepted()
    {
        string name = PostBlobNames.For(
            Vessels.Nasha,
            PostId,
            Guid.CreateVersion7().ToString("N")
        );

        Assert.True(MediaBlobNames.IsValid(name));
        Assert.StartsWith(
            PostBlobNames.PrefixOf(Vessels.Nasha, PostId),
            name,
            StringComparison.Ordinal
        );
        Assert.True(
            MediaBlobNames.IsValidPrefix(
                PostBlobNames.PrefixOf(Vessels.Nasha, PostId)
            )
        );
    }

    [Fact]
    public void APhotoOfANamedGuideIsAccepted()
    {
        string name = PostBlobNames.For(
            Vessels.Nasha,
            "float-plan",
            Guid.CreateVersion7().ToString("N")
        );

        Assert.True(MediaBlobNames.IsValid(name));
        Assert.True(
            MediaBlobNames.IsValidPrefix(
                PostBlobNames.PrefixOf(Vessels.Nasha, "float-plan")
            )
        );
        Assert.False(
            MediaBlobNames.IsValid(
                "nasha/posts/Float-plan/aaaaaaaa000040008000000000000002"
            )
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("nasha/../../etc/passwd")]
    [InlineData("nasha/aaaaaaaa000040008000000000000001")]
    [InlineData(
        "atlantis/aaaaaaaa000040008000000000000001/aaaaaaaa000040008000000000000002"
    )]
    [InlineData(
        "nasha/AAAAAAAA000040008000000000000001/aaaaaaaa000040008000000000000002"
    )]
    [InlineData(
        "nasha/aaaaaaaa000040008000000000000001/aaaaaaaa000040008000000000000002/extra"
    )]
    [InlineData("nasha//aaaaaaaa000040008000000000000002")]
    [InlineData("nasha/posts/01JF3K8Z4Q")]
    [InlineData("nasha/posts/../aaaaaaaa000040008000000000000002")]
    [InlineData("nasha/posts/01JF3K8Z4Q/..")]
    [InlineData("nasha/posts/ab/aaaaaaaa000040008000000000000002")]
    [InlineData("nasha/posts/01JF3K8Z4Q/a%2Fb12345")]
    [InlineData("nasha/posts//aaaaaaaa000040008000000000000002")]
    [InlineData("atlantis/posts/01JF3K8Z4Q/aaaaaaaa000040008000000000000002")]
    [InlineData(
        "nasha/posts/01JF3K8Z4Q/aaaaaaaa000040008000000000000002/extra"
    )]
    public void AnythingElseIsNotABlobName(string name) =>
        Assert.False(MediaBlobNames.IsValid(name));

    [Theory]
    [InlineData("nasha/")]
    [InlineData("../")]
    [InlineData("nasha/posts/")]
    [InlineData("nasha/posts/01JF3K8Z4Q")]
    public void APrefixThatIsNotANoteOrPostFolderIsNotAPrefix(string prefix) =>
        Assert.False(MediaBlobNames.IsValidPrefix(prefix));

    [Fact]
    public void TheLogbooksOrphanScanDoesNotRecogniseAPostPhotoSoItIsNeverDeletedAsAnOrphan()
    {
        string name = PostBlobNames.For(
            Vessels.Nasha,
            PostId,
            Guid.CreateVersion7().ToString("N")
        );

        Assert.False(NoteMedia.TryParseBlobName(name, out _, out _));
    }

    [Theory]
    [InlineData("01JF3K8Z4Q", true)]
    [InlineData("float-plan", true)]
    [InlineData("-float-plan", false)]
    [InlineData("float--plan", false)]
    [InlineData("ab", false)]
    [InlineData("a/b/c/d/e/f/g", false)]
    [InlineData("", false)]
    public void APostOrPhotoIdFromARequestIsCheckedBeforeStorageIsTouched(
        string id,
        bool valid
    ) => Assert.Equal(valid, MediaBlobNames.IsValidPostId(id));
}
