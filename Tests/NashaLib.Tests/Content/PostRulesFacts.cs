/*
 * Module Name
 *
 *      PostRulesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 2
 *      docs/architecture/content/post-api.md section 4.1
 *      docs/architecture/content/post-api.md section 6
 *
 * Abstract
 *
 *      The pure post rules: ids, the audience ceiling, the state table, the
 *      media scan, the half-hour read link expiry and the slug.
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
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class PostRulesFacts
{
    [Theory]
    [InlineData("01JF3K8Z4Q0000000000000001", true)]
    [InlineData("71JF3K8Z4Q0000000000000001", true)]
    [InlineData("81JF3K8Z4Q0000000000000001", false)]
    [InlineData("01JF3K8Z4Q000000000000001", false)]
    [InlineData("01JF3K8Z4Q00000000000000011", false)]
    [InlineData("01JF3K8Z4I0000000000000001", false)]
    [InlineData(null, false)]
    public void APostIdIsAnUpperCaseCrockfordUlid(string? id, bool expected) =>
        Assert.Equal(expected, PostRules.IsUlid(id));

    [Theory]
    [InlineData("sailing-with-us", true)]
    [InlineData("float-plan", true)]
    [InlineData("emergency-information", true)]
    [InlineData("abc", true)]
    [InlineData("a1-b2-c3", true)]
    [InlineData("ab", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("-abc", false)]
    [InlineData("abc-", false)]
    [InlineData("ab--cd", false)]
    [InlineData("Float-plan", false)]
    [InlineData("float_plan", false)]
    [InlineData("float plan", false)]
    [InlineData("float/plan", false)]
    [InlineData("float.plan", false)]
    [InlineData("caf\u00e9-menu", false)]
    [InlineData("0123456789012345678901234567890123456789", true)]
    [InlineData("01234567890123456789012345678901234567890", false)]
    public void AGuideNameIsLowerCaseWordsJoinedBySingleHyphens(
        string? id,
        bool expected
    )
    {
        Assert.Equal(expected, PostRules.IsGuideName(id));
        Assert.Equal(expected, PostRules.IsPostId(id));
    }

    [Fact]
    public void AGuideNameIsNeverAUlidAndAUlidIsNeverAGuideName()
    {
        string ulid = "01JF3K8Z4Q0000000000000001";

        Assert.True(PostRules.IsUlid(ulid));
        Assert.False(PostRules.IsGuideName(ulid));
        Assert.False(PostRules.IsUlid("sailing-with-us"));
        Assert.False(PostRules.IsUlid(new string('a', 26)));
        Assert.True(PostRules.IsGuideName(new string('a', 26)));
    }

    [Theory]
    [InlineData("guide", true)]
    [InlineData("blog", false)]
    [InlineData("journal", false)]
    [InlineData("recipe", false)]
    public void AGuideNameIsAllowedOnAGuideOnly(string kind, bool allowed)
    {
        Assert.Equal(
            allowed,
            PostRules.CheckIdForKind("float-plan", kind).IsSuccess
        );
        Assert.True(
            PostRules
                .CheckIdForKind("01JF3K8Z4Q0000000000000001", kind)
                .IsSuccess
        );
    }

    [Fact]
    public void TheCeilingIsTheHighestRoleAndOnlyGuestReadsPublicOnly()
    {
        Assert.Equal(
            PostAudience.Public,
            PostRules.CeilingOf(new HashSet<Role>())
        );
        Assert.Equal(
            PostAudience.Public,
            PostRules.CeilingOf(new HashSet<Role> { Role.Guest })
        );
        Assert.Equal(
            PostAudience.Crew,
            PostRules.CeilingOf(new HashSet<Role> { Role.Lookout })
        );
        Assert.Equal(
            PostAudience.Crew,
            PostRules.CeilingOf(new HashSet<Role> { Role.Crew })
        );
        Assert.Equal(
            PostAudience.Crew,
            PostRules.CeilingOf(new HashSet<Role> { Role.Lookout, Role.Crew })
        );
        Assert.Equal(
            PostAudience.Editor,
            PostRules.CeilingOf(new HashSet<Role> { Role.Editor })
        );
        Assert.Equal(
            PostAudience.Owner,
            PostRules.CeilingOf(new HashSet<Role> { Role.Editor, Role.Owner })
        );
    }

    [Theory]
    [InlineData(null, PostState.Draft, PostWriteAction.Save)]
    [InlineData(null, PostState.Published, PostWriteAction.Publish)]
    [InlineData(PostState.Draft, PostState.Published, PostWriteAction.Publish)]
    [InlineData(
        PostState.Published,
        PostState.Unpublished,
        PostWriteAction.Unpublish
    )]
    [InlineData(
        PostState.Unpublished,
        PostState.Unpublished,
        PostWriteAction.Save
    )]
    [InlineData(PostState.Unpublished, PostState.Draft, PostWriteAction.Save)]
    public void TheStateTableGivesTheActionForAllowedRows(
        PostState? current,
        PostState wanted,
        PostWriteAction expected
    ) => Assert.Equal(expected, PostRules.Transition(current, wanted).Value);

    [Theory]
    [InlineData(null, PostState.Unpublished, ErrorKind.Validation)]
    [InlineData(PostState.Draft, PostState.Unpublished, ErrorKind.Validation)]
    [InlineData(PostState.Published, PostState.Draft, ErrorKind.Busy)]
    public void TheStateTableRefusesTheOtherRows(
        PostState? current,
        PostState wanted,
        ErrorKind kind
    ) => Assert.Equal(kind, PostRules.Transition(current, wanted).Error?.Kind);

    [Theory]
    [InlineData(200_000, true)]
    [InlineData(200_001, false)]
    public void TheBodyLimitIsExactlyTwoHundredThousandCharacters(
        int length,
        bool accepted
    )
    {
        PostFields fields = new(
            PostKinds.Blog,
            new string('b', length),
            PostAudience.Public,
            PostState.Draft
        );

        Assert.Equal(accepted, PostRules.CheckShape(fields).IsSuccess);
    }

    [Fact]
    public void ABodyThatIsNotJsonOrMarkdownPassesThePublishChecks()
    {
        PostFields fields = new(
            PostKinds.Blog,
            "{ not json ![](media:x) <b>",
            PostAudience.Public,
            PostState.Published
        );

        Assert.True(
            PostRules.CheckPublish(fields, [], PostAudience.Owner).IsSuccess
        );
    }

    [Fact]
    public void ACoverThatIsNotReadyIsRefusedAndAReadyOneIsAccepted()
    {
        PostMedia pending = new(
            "one",
            PostMediaStatus.Pending,
            "a.jpg",
            "image/jpeg",
            1
        );
        PostMedia ready = new(
            "two",
            PostMediaStatus.Ready,
            "b.jpg",
            "image/jpeg",
            1
        );
        PostFields fields = new(
            PostKinds.Blog,
            "Body",
            PostAudience.Public,
            PostState.Published
        );

        Assert.Contains(
            "coverMediaId",
            PostRules
                .CheckPublish(
                    fields with
                    {
                        CoverMediaId = "one",
                    },
                    [pending, ready],
                    PostAudience.Owner
                )
                .Error!.FieldErrors!.Keys
        );
        Assert.True(
            PostRules
                .CheckPublish(
                    fields with
                    {
                        CoverMediaId = "two",
                    },
                    [pending, ready],
                    PostAudience.Owner
                )
                .IsSuccess
        );
    }

    [Theory]
    [InlineData("2026-12-16T12:00:00Z", "2026-12-16T12:30:00Z")]
    [InlineData("2026-12-16T12:19:59Z", "2026-12-16T12:30:00Z")]
    [InlineData("2026-12-16T12:20:00Z", "2026-12-16T12:30:00Z")]
    [InlineData("2026-12-16T12:20:01Z", "2026-12-16T13:00:00Z")]
    [InlineData("2026-12-16T12:50:00Z", "2026-12-16T13:00:00Z")]
    [InlineData("2026-12-16T23:50:01Z", "2026-12-17T00:30:00Z")]
    public void TheReadLinkExpiresOnAHalfHourBoundaryAtLeastTenMinutesAway(
        string now,
        string expected
    )
    {
        DateTimeOffset start = DateTimeOffset.Parse(
            now,
            System.Globalization.CultureInfo.InvariantCulture
        );

        DateTimeOffset expiry = PostRules.ReadLinkExpiry(start);

        Assert.Equal(
            DateTimeOffset.Parse(
                expected,
                System.Globalization.CultureInfo.InvariantCulture
            ),
            expiry
        );
        Assert.True(expiry - start >= TimeSpan.FromMinutes(10));
        Assert.True(expiry - start <= TimeSpan.FromMinutes(40));
    }

    [Fact]
    public void TheSameWindowGivesTheSameExpiryAndSoTheSameAddress()
    {
        DateTimeOffset early = new(2026, 12, 16, 12, 1, 0, TimeSpan.Zero);
        DateTimeOffset late = new(2026, 12, 16, 12, 19, 0, TimeSpan.Zero);

        Assert.Equal(
            PostRules.ReadLinkExpiry(early),
            PostRules.ReadLinkExpiry(late)
        );
    }
}
