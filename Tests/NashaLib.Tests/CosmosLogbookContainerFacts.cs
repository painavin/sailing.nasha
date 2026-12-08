/*
 * Module Name
 *
 *      CosmosLogbookContainerFacts.cs
 *
 * Abstract
 *
 *      The queries the Cosmos store sends: fixed text with parameters, notes newest first on the composite
 *      index cosmos.bicep defines, and projects being deleted left out.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

using NashaLib.Storage;

using Xunit;

namespace NashaLib.Tests;

public class CosmosLogbookContainerFacts
{
    [Fact]
    public void ADocumentWithoutAnETagIsRefusedOutsideTheSweep()
    {
        var withoutETag = new JsonObject { ["id"] = "task:p1:t1", ["type"] = "task" };

        Assert.Throws<InvalidDataException>(() => CosmosLogbookContainer.ToStoredDocument(withoutETag, LogbookQueryKind.Tasks));
        Assert.Throws<InvalidDataException>(
            () => CosmosLogbookContainer.ToStoredDocument(new JsonObject { ["id"] = "x", ["_etag"] = "" }, LogbookQueryKind.Notes));
        Assert.Equal(string.Empty, CosmosLogbookContainer.ToStoredDocument(withoutETag, LogbookQueryKind.Children).ETag);
        Assert.Equal("\"e1\"", CosmosLogbookContainer.ToStoredDocument(new JsonObject { ["_etag"] = "\"e1\"" }, LogbookQueryKind.Projects).ETag);
    }

    [Fact]
    public void LiveFactsRefuseAnyAccountNamedLikeProduction()
    {
        Assert.True(LiveCosmosLogbookStoreContractFacts.IsRefused(new Uri("https://svnasha-cosmos.documents.azure.com:443/")));
        Assert.True(LiveCosmosLogbookStoreContractFacts.IsRefused(new Uri("https://svnasha-cosmos-eastus2.documents.azure.com/")));
        Assert.True(LiveCosmosLogbookStoreContractFacts.IsRefused(new Uri("https://SVNASHA-COSMOS-TEST.documents.azure.com/")));
        Assert.False(LiveCosmosLogbookStoreContractFacts.IsRefused(new Uri("https://nasha-scratch.documents.azure.com/")));
    }

    [Fact]
    public void NotesAreQueriedNewestFirstWithTheLaterIdFirstOnATie()
    {
        var query = CosmosLogbookContainer.BuildQuery(new LogbookQuery(LogbookQueryKind.Notes, "p1"));

        Assert.EndsWith("ORDER BY c.recordedAt DESC, c.id DESC", query.QueryText, StringComparison.Ordinal);
        Assert.Contains(query.GetQueryParameters(), parameter => parameter.Name == "@projectId" && (string)parameter.Value == "p1");
        Assert.Contains(query.GetQueryParameters(), parameter => parameter.Name == "@type" && (string)parameter.Value == "note");
    }

    [Fact]
    public void ProjectsBeingDeletedAreNeverListed()
    {
        var query = CosmosLogbookContainer.BuildQuery(new LogbookQuery(LogbookQueryKind.Projects));

        Assert.Contains("NOT IS_DEFINED(c.deleting)", query.QueryText, StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectIdsArriveAsParametersNeverAsText()
    {
        const string Hostile = "p1' OR 1=1 --";

        foreach (var kind in new[] { LogbookQueryKind.Tasks, LogbookQueryKind.Notes, LogbookQueryKind.Children })
        {
            var query = CosmosLogbookContainer.BuildQuery(new LogbookQuery(kind, Hostile));
            Assert.DoesNotContain(Hostile, query.QueryText, StringComparison.Ordinal);
            Assert.Contains(query.GetQueryParameters(), parameter => (string)parameter.Value == Hostile);
        }

        Assert.DoesNotContain(Hostile, CosmosLogbookContainer.BuildCountQuery(new LogbookQuery(LogbookQueryKind.Tasks, Hostile)).QueryText, StringComparison.Ordinal);
    }

    [Fact]
    public void ChildQueriesNeedAProject()
    {
        Assert.Throws<ArgumentException>(() => CosmosLogbookContainer.BuildQuery(new LogbookQuery(LogbookQueryKind.Children)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CosmosLogbookContainer.BuildCountQuery(new LogbookQuery(LogbookQueryKind.Projects)));
    }

    [Fact]
    public void TheSweepAsksOnlyForIds()
    {
        var query = CosmosLogbookContainer.BuildQuery(new LogbookQuery(LogbookQueryKind.Children, "p1"));

        Assert.StartsWith("SELECT c.id FROM c", query.QueryText, StringComparison.Ordinal);
        Assert.Equal(["@task", "@note", "@projectId"], query.GetQueryParameters().Select(parameter => parameter.Name));
    }
}
