/*
 * Module Name
 *
 *      PostDocumentFacts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 2
 *      docs/architecture/content/post-storage.md section 4
 *      docs/architecture/content/post-storage.md section 7
 *
 * Abstract
 *
 *      The stored document (envelope, epoch milliseconds, enum names, sortAt,
 *      Cosmos's own properties skipped), the page cursor, and the text of the
 *      Cosmos list query (audience names in the query, parameters only).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Azure.Cosmos;
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class PostDocumentFacts
{
    [Fact]
    public void ADocumentHasTheEnvelopeEnumNamesEpochMillisecondsAndSortAt()
    {
        Post post = PostFixtures.Published("A1", PostAudience.Crew, minutes: 5);

        JsonObject document = PostDocumentMapping.ToDocument(post);

        Assert.Equal("post:A1", (string?)document["id"]);
        Assert.Equal("post", (string?)document["type"]);
        Assert.Equal("A1", (string?)document["postId"]);
        Assert.Equal("Published", (string?)document["state"]);
        Assert.Equal("Crew", (string?)document["audience"]);
        Assert.Equal(
            post.PublishedAt!.Value.ToUnixTimeMilliseconds(),
            (long?)document["publishedAt"]
        );
        Assert.Equal(
            post.PublishedAt!.Value.ToUnixTimeMilliseconds(),
            (long?)document["sortAt"]
        );
    }

    [Theory]
    [InlineData('x')]
    [InlineData('"')]
    [InlineData('北')]
    [InlineData('\u0001')]
    public void ABodyAtTheLimitOfTheWorstCharacterStaysUnderTheCosmosItemLimit(
        char character
    )
    {
        Post post = PostFixtures.Draft("A1") with
        {
            Body = new string(character, PostRules.MaxBodyLength),
        };

        int bytes = System.Text.Encoding.UTF8.GetByteCount(
            PostDocumentMapping.ToDocument(post).ToJsonString()
        );

        // Cosmos refuses an item over 2 MB; even the worst character (a control
        // character, six bytes escaped) must leave room.
        Assert.True(bytes < 1_500_000, $"{bytes} bytes");
    }

    [Fact]
    public void TheStoredBodyIsTheSameTextAsTheRequestedOne()
    {
        string body = "{\"a\":\"北 \\\" 🐙\"}";
        Post post = PostFixtures.Draft("A1") with { Body = body };

        Assert.Equal(
            body,
            PostDocumentMapping
                .ToPost(PostDocumentMapping.ToDocument(post))
                .Body
        );
    }

    [Fact]
    public void ADraftSortsByUpdatedAt()
    {
        Post draft = PostFixtures.Draft("A1", minutes: 7);

        Assert.Equal(
            draft.UpdatedAt.ToUnixTimeMilliseconds(),
            (long?)PostDocumentMapping.ToDocument(draft)["sortAt"]
        );
    }

    [Fact]
    public void TheDocumentReadsBackAsTheSamePostAndSkipsCosmosOwnProperties()
    {
        Post post = PostFixtures.Published("A1") with
        {
            Media =
            [
                new PostMedia(
                    "M1",
                    PostMediaStatus.Pending,
                    "a.jpg",
                    "image/jpeg",
                    5
                ),
            ],
        };
        JsonObject document = PostDocumentMapping.ToDocument(post);
        document["_etag"] = "\"x\"";
        document["_ts"] = 1;

        Post read = PostDocumentMapping.ToPost(document);

        Assert.Equal(post.Body, read.Body);
        Assert.Equal(post.PublishedAt, read.PublishedAt);
        Assert.Equal(PostMediaStatus.Pending, read.Media[0].Status);
    }

    [Fact]
    public void ADocumentThatIsNotAPostIsRefused()
    {
        JsonObject document = PostDocumentMapping.ToDocument(
            PostFixtures.Draft("A1")
        );
        document["type"] = "page";

        Assert.Throws<System.IO.InvalidDataException>(() =>
            PostDocumentMapping.ToPost(document)
        );
    }

    [Theory]
    [InlineData("01JF3K8Z4QXR7T2M9V5WB6NHPD", true)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a?b", false)]
    [InlineData("a#b", false)]
    [InlineData("a:b", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void OnlyAnIdCosmosAcceptsIsValid(string id, bool valid) =>
        Assert.Equal(valid, PostDocumentMapping.IsValidId(id));

    [Fact]
    public void AnIdOfOneHundredCharactersIsValidAndOneMoreIsNot()
    {
        Assert.True(PostDocumentMapping.IsValidId(new string('a', 100)));
        Assert.False(PostDocumentMapping.IsValidId(new string('a', 101)));
    }

    [Fact]
    public void ACursorRoundTrips()
    {
        PostCursor cursor = new(PostFixtures.Start, "A1");

        Assert.True(PostCursor.TryRead(cursor.Build(), out PostCursor? read));
        Assert.Equal(cursor, read);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("!!!")]
    [InlineData("e30")]
    public void WhatIsNotACursorIsNotRead(string? text) =>
        Assert.False(PostCursor.TryRead(text, out _));

    [Fact]
    public void ACursorOfAnotherVersionIsNotRead()
    {
        string other = Convert
            .ToBase64String("{\"v\":2,\"t\":1,\"p\":\"A\"}"u8.ToArray())
            .TrimEnd('=');

        Assert.False(PostCursor.TryRead(other, out _));
    }

    [Fact]
    public void TheDefaultListQueryAsksForPublishedPostsAtOrBelowTheCeilingByAudienceName()
    {
        QueryDefinition query = CosmosPostContainer.BuildQuery(
            new PostQuery("nasha", PostAudience.Crew),
            null,
            11
        );

        Assert.Contains(
            "SELECT TOP 11 * FROM c WHERE c.type = @type",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "(c.state = @state1 AND c.audience IN (@audience0, @audience1))",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "ORDER BY c.sortAt DESC, c.postId DESC",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Equal(
            ["Public", "Crew"],
            Parameters(query, "@audience0", "@audience1")
        );
        Assert.Equal("Published", Parameters(query, "@state1").Single());
    }

    [Fact]
    public void ADraftIsNeverCutByTheCeilingInTheQuery()
    {
        QueryDefinition query = CosmosPostContainer.BuildQuery(
            new PostQuery("nasha", PostAudience.Public)
            {
                States = [PostState.Draft, PostState.Published],
            },
            null,
            11
        );

        Assert.Contains(
            "(c.state = @state0 OR (c.state = @state1 AND c.audience IN (@audience0)))",
            query.QueryText,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AReadByPostIdHasNoStateOrAudienceClause()
    {
        QueryDefinition query = CosmosPostContainer.BuildQuery(
            new PostQuery("nasha", PostAudience.Public) { PostId = "A1" },
            null,
            2
        );

        Assert.Contains(
            "c.postId = @postId",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "c.state",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "c.audience",
            query.QueryText,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheCursorIsAKeysetOnSortAtThenPostIdAndNothingIsInTheText()
    {
        PostCursor cursor = new(PostFixtures.Start, "A'; DROP");
        QueryDefinition query = CosmosPostContainer.BuildQuery(
            new PostQuery("nasha", PostAudience.Public)
            {
                Kind = "x' OR 1=1",
                PostId = "s",
            },
            cursor,
            11
        );

        Assert.Contains(
            "(c.sortAt < @sortAt OR (c.sortAt = @sortAt AND c.postId < @after))",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "DROP",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("1=1", query.QueryText, StringComparison.Ordinal);
        Assert.Equal("A'; DROP", Parameters(query, "@after").Single());
    }

    private static string[] Parameters(
        QueryDefinition query,
        params string[] names
    ) =>
        [
            .. names.Select(name =>
                query
                    .GetQueryParameters()
                    .Single(parameter => parameter.Name == name)
                    .Value?.ToString()
                ?? string.Empty
            ),
        ];
}
