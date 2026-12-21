/*
 * Module Name
 *
 *      CosmosPostContainer.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 4
 *      docs/architecture/content/post-storage.md section 5
 *      docs/architecture/content/post-storage.md section 7
 *
 * Abstract
 *
 *      IPostDocuments over the Cosmos SDK's stream API: expected answers (404,
 *      409, 412) become a PostWriteStatus, anything else throws. The version is
 *      the document's own _etag, sent as IfMatchEtag and never shown to a
 *      caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Content;

internal sealed class CosmosPostContainer : IPostDocuments
{
    private readonly Container _container;

    public CosmosPostContainer(Container container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    public async Task<StoredPostDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        using ResponseMessage response = await _container.ReadItemStreamAsync(
            id,
            new PartitionKey(vesselId),
            cancellationToken: cancellationToken
        );
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        JsonObject body =
            await JsonNode.ParseAsync(
                response.Content,
                cancellationToken: cancellationToken
            ) as JsonObject
            ?? throw new InvalidDataException(
                $"Post document {id} isn't a JSON object."
            );
        return new StoredPostDocument(
            body,
            response.Headers.ETag
                ?? throw new InvalidDataException(
                    $"Post document {id} came back without an ETag."
                )
        );
    }

    public async Task<PostWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream content = ToStream(document);
        using ResponseMessage response = await _container.CreateItemStreamAsync(
            content,
            new PartitionKey(vesselId),
            new ItemRequestOptions { EnableContentResponseOnWrite = false },
            cancellationToken
        );
        return Status(
            response,
            HttpStatusCode.Conflict,
            PostWriteStatus.AlreadyExists
        );
    }

    public async Task<PostWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    )
    {
        string id = document[PostDocumentMapping.IdProperty]?.GetValue<string>()
            ?? throw new ArgumentException(
                "A post document needs an id.",
                nameof(document)
            );
        using MemoryStream content = ToStream(document);
        using ResponseMessage response =
            await _container.ReplaceItemStreamAsync(
                content,
                id,
                new PartitionKey(vesselId),
                new ItemRequestOptions
                {
                    IfMatchEtag = version,
                    EnableContentResponseOnWrite = false,
                },
                cancellationToken
            );
        return Status(
            response,
            HttpStatusCode.PreconditionFailed,
            PostWriteStatus.VersionChanged
        );
    }

    public async Task<PostWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        using ResponseMessage response = await _container.DeleteItemStreamAsync(
            id,
            new PartitionKey(vesselId),
            cancellationToken: cancellationToken
        );
        return Status(response, null, PostWriteStatus.Ok);
    }

    public async Task<IReadOnlyList<JsonObject>> QueryAsync(
        PostQuery query,
        PostCursor? after,
        int take,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> documents = [];
        using FeedIterator iterator = _container.GetItemQueryStreamIterator(
            BuildQuery(query, after, take),
            requestOptions: new QueryRequestOptions
            {
                PartitionKey = new PartitionKey(query.VesselId),
                MaxItemCount = take,
            }
        );
        while (iterator.HasMoreResults && documents.Count < take)
        {
            using ResponseMessage page = await iterator.ReadNextAsync(
                cancellationToken
            );
            page.EnsureSuccessStatusCode();
            JsonNode? parsed = await JsonNode.ParseAsync(
                page.Content,
                cancellationToken: cancellationToken
            );
            JsonArray items =
                parsed?["Documents"] as JsonArray
                ?? throw new InvalidDataException(
                    "A post query page had no Documents."
                );
            documents.AddRange(
                items
                    .Select(item =>
                        item as JsonObject
                        ?? throw new InvalidDataException(
                            "A post query returned something other than a document."
                        )
                    )
                    .Select(item => (JsonObject)item.DeepClone())
            );
        }

        return documents;
    }

    // Fixed text chosen by the query's shape; every value is a parameter, so
    // nothing a caller sends can change it.
    internal static QueryDefinition BuildQuery(
        PostQuery query,
        PostCursor? after,
        int take
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        StringBuilder text = new(
            $"SELECT TOP {take} * FROM c WHERE c.type = @type"
        );
        List<(string Name, object Value)> parameters =
        [
            ("@type", PostDocumentMapping.PostType),
        ];

        if (query.Kind is not null)
        {
            text.Append(" AND c.kind = @kind");
            parameters.Add(("@kind", query.Kind));
        }

        if (query.ExcludeKind is not null)
        {
            text.Append(" AND c.kind != @excludeKind");
            parameters.Add(("@excludeKind", query.ExcludeKind));
        }

        if (query.PostId is not null)
        {
            // One post by id: any state and audience (the API decides who may
            // see it).
            text.Append(" AND c.postId = @postId");
            parameters.Add(("@postId", query.PostId));
        }
        else
        {
            List<string> clauses = [];
            foreach (PostState state in query.States.Distinct())
            {
                string stateName = $"@state{(int)state}";
                parameters.Add((stateName, state.ToString()));
                if (state != PostState.Published)
                {
                    clauses.Add($"c.state = {stateName}");
                    continue;
                }

                // Names, because the stored audience is the enum's name and a
                // name does not compare by its number.
                List<string> allowed = Enum.GetValues<PostAudience>()
                    .Where(audience => audience <= query.Ceiling)
                    .Select(audience => audience.ToString())
                    .ToList();
                IEnumerable<string> audienceNames = allowed.Select(
                    (_, audienceIdx) => $"@audience{audienceIdx}"
                );
                clauses.Add(
                    $"(c.state = {stateName} AND c.audience IN ({string.Join(", ", audienceNames)}))"
                );
                parameters.AddRange(
                    allowed.Select(
                        (name, audienceIdx) =>
                            ($"@audience{audienceIdx}", (object)name)
                    )
                );
            }

            text.Append(" AND (").AppendJoin(" OR ", clauses).Append(')');
        }

        if (after is not null)
        {
            text.Append(
                " AND (c.sortAt < @sortAt OR (c.sortAt = @sortAt AND c.postId < @after))"
            );
            parameters.Add(("@sortAt", after.SortAt.ToUnixTimeMilliseconds()));
            parameters.Add(("@after", after.PostId));
        }

        text.Append(" ORDER BY c.sortAt DESC, c.postId DESC");

        QueryDefinition definition = new(text.ToString());
        foreach ((string name, object value) in parameters)
        {
            definition = definition.WithParameter(name, value);
        }

        return definition;
    }

    private static MemoryStream ToStream(JsonObject document) =>
        new(JsonSerializer.SerializeToUtf8Bytes(document), writable: false);

    private static PostWriteStatus Status(
        ResponseMessage response,
        HttpStatusCode? expected,
        PostWriteStatus meaning
    )
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return PostWriteStatus.NotFound;
        }

        if (response.StatusCode == expected)
        {
            return meaning;
        }

        response.EnsureSuccessStatusCode();
        return PostWriteStatus.Ok;
    }
}
