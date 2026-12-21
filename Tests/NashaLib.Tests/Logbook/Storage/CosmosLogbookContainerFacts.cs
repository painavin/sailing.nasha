/*
 * Module Name
 *
 *      CosmosLogbookContainerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      The queries the Cosmos store sends: fixed text with parameters, notes
 *      newest first on the composite index cosmos.bicep defines, and projects
 *      being deleted left out.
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
using System.Text.Json.Nodes;
using Microsoft.Azure.Cosmos;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class CosmosLogbookContainerFacts
{
    [Fact]
    public void ADocumentWithoutAnETagIsRefusedOutsideTheSweep()
    {
        JsonObject withoutETag = new()
        {
            ["id"] = "task:p1:t1",
            ["type"] = "task",
        };

        Assert.Throws<InvalidDataException>(() =>
            CosmosLogbookContainer.ToStoredDocument(
                withoutETag,
                LogbookQueryKind.Tasks
            )
        );
        Assert.Throws<InvalidDataException>(() =>
            CosmosLogbookContainer.ToStoredDocument(
                new JsonObject { ["id"] = "x", ["_etag"] = "" },
                LogbookQueryKind.Notes
            )
        );
        Assert.Equal(
            string.Empty,
            CosmosLogbookContainer
                .ToStoredDocument(withoutETag, LogbookQueryKind.Children)
                .ETag
        );
        Assert.Equal(
            "\"e1\"",
            CosmosLogbookContainer
                .ToStoredDocument(
                    new JsonObject { ["_etag"] = "\"e1\"" },
                    LogbookQueryKind.Projects
                )
                .ETag
        );
    }

    [Fact]
    public void LiveFactsRefuseAnyAccountNamedLikeProduction()
    {
        Assert.True(
            LiveCosmosLogbookStoreContractFacts.IsRefused(
                new Uri("https://svnasha-cosmos.documents.azure.com:443/")
            )
        );
        Assert.True(
            LiveCosmosLogbookStoreContractFacts.IsRefused(
                new Uri("https://svnasha-cosmos-eastus2.documents.azure.com/")
            )
        );
        Assert.True(
            LiveCosmosLogbookStoreContractFacts.IsRefused(
                new Uri("https://SVNASHA-COSMOS-TEST.documents.azure.com/")
            )
        );
        Assert.False(
            LiveCosmosLogbookStoreContractFacts.IsRefused(
                new Uri("https://nasha-scratch.documents.azure.com/")
            )
        );
    }

    [Fact]
    public void NotesAreQueriedNewestFirstWithTheLaterIdFirstOnATie()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.Notes, "p1")
        );

        Assert.EndsWith(
            "ORDER BY c.recordedAt DESC, c.id DESC",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(query.GetQueryParameters(), parameter =>
            parameter.Name == "@projectId" && (string)parameter.Value == "p1"
        );
        Assert.Contains(query.GetQueryParameters(), parameter =>
            parameter.Name == "@type" && (string)parameter.Value == "note"
        );
    }

    [Fact]
    public void ProjectsBeingDeletedAreNeverListed()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.Projects)
        );

        Assert.Contains(
            "NOT IS_DEFINED(c.deleting)",
            query.QueryText,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheAllQueryReadsOnePartitionWithNoParameters()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.All)
        );

        Assert.Equal("SELECT * FROM c ORDER BY c.id", query.QueryText);
        Assert.Empty(query.GetQueryParameters());
    }

    [Fact]
    public void ProjectIdsArriveAsParametersNeverAsText()
    {
        const string Hostile = "p1' OR 1=1 --";

        foreach (
            LogbookQueryKind kind in new[]
            {
                LogbookQueryKind.Tasks,
                LogbookQueryKind.Notes,
                LogbookQueryKind.Children,
            }
        )
        {
            QueryDefinition query = CosmosLogbookContainer.BuildQuery(
                new LogbookQuery(kind, Hostile)
            );
            Assert.DoesNotContain(
                Hostile,
                query.QueryText,
                StringComparison.Ordinal
            );
            Assert.Contains(query.GetQueryParameters(), parameter =>
                (string)parameter.Value == Hostile
            );
        }

        Assert.DoesNotContain(
            Hostile,
            CosmosLogbookContainer
                .BuildCountQuery(
                    new LogbookQuery(LogbookQueryKind.Tasks, Hostile)
                )
                .QueryText,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ChildQueriesNeedAProject()
    {
        Assert.Throws<ArgumentException>(() =>
            CosmosLogbookContainer.BuildQuery(
                new LogbookQuery(LogbookQueryKind.Children)
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CosmosLogbookContainer.BuildCountQuery(
                new LogbookQuery(LogbookQueryKind.People)
            )
        );
    }

    [Fact]
    public void TheSweepAsksOnlyForIds()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.Children, "p1")
        );

        Assert.StartsWith(
            "SELECT c.id FROM c",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Equal(
            ["@task", "@note", "@projectId"],
            query.GetQueryParameters().Select(parameter => parameter.Name)
        );
    }

    // No query the page uses orders by more than one property, so none needs a
    // composite index.
    [Fact]
    public void NoSectionQueryNeedsACompositeIndex()
    {
        ProjectFilter filter = ProjectSections.FilterOf(ProjectSection.Planned);
        LogbookQuery[] queries = new[]
        {
            new LogbookQuery(LogbookQueryKind.Projects) { Filter = filter },
            new LogbookQuery(LogbookQueryKind.ProjectRows) { Filter = filter },
            new LogbookQuery(LogbookQueryKind.ProjectsByIds)
            {
                ProjectIds = ["p1", "p2"],
            },
            new LogbookQuery(LogbookQueryKind.TasksOfProjects)
            {
                ProjectIds = ["p1"],
            },
            new LogbookQuery(LogbookQueryKind.NoteTallies)
            {
                ProjectIds = ["p1"],
            },
            new LogbookQuery(LogbookQueryKind.TasksDueBefore)
            {
                Before = DateTimeOffset.UnixEpoch,
            },
        };

        foreach (
            QueryDefinition? query in queries.Select(
                CosmosLogbookContainer.BuildQuery
            )
        )
        {
            int orderBy = query.QueryText.IndexOf(
                "ORDER BY",
                StringComparison.Ordinal
            );
            Assert.True(
                orderBy < 0
                    || !query
                        .QueryText[orderBy..]
                        .Contains(',', StringComparison.Ordinal),
                query.QueryText
            );
        }
    }

    [Fact]
    public void AProjectFilterAlsoReadsAnOlderDocumentWithNoKind()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.ProjectRows)
            {
                Filter = ProjectFilter.Any,
            }
        );

        Assert.Contains(
            "(NOT IS_DEFINED(c.kind) OR c.kind = @kind)",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(query.GetQueryParameters(), parameter =>
            parameter.Name == "@kind" && (string)parameter.Value == "Project"
        );
    }

    [Fact]
    public void AMaintenanceFilterNamesTheKindAndTheSeriesAsParameters()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.ProjectRows)
            {
                Filter = ProjectFilter.Any with
                {
                    Kind = ProjectKind.Maintenance,
                    SeriesId = "s1",
                },
            }
        );

        Assert.Contains(" AND c.kind = @kind", query.QueryText);
        Assert.DoesNotContain("IS_DEFINED(c.kind)", query.QueryText);
        Assert.Contains(
            " AND c.maintenance.seriesId = @series",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(query.GetQueryParameters(), parameter =>
            parameter.Name == "@kind"
            && (string)parameter.Value == "Maintenance"
        );
        Assert.Contains(query.GetQueryParameters(), parameter =>
            parameter.Name == "@series" && (string)parameter.Value == "s1"
        );
    }

    [Fact]
    public void AMeterFilterNamesTheMeterAsAParameter()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.Projects)
            {
                Filter = ProjectFilter.Any with
                {
                    Kind = ProjectKind.Maintenance,
                    MeterId = "m-aaaaaaaa",
                },
            }
        );

        Assert.Contains(
            " AND c.maintenance.meterId = @meter",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(query.GetQueryParameters(), parameter =>
            parameter.Name == "@meter"
            && (string)parameter.Value == "m-aaaaaaaa"
        );
    }

    [Fact]
    public void NoFilterReadsEveryKind()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.Projects)
        );

        Assert.DoesNotContain("c.kind", query.QueryText);
    }

    [Fact]
    public void AStatusFilterMatchesOnlyTheNamedStatuses()
    {
        QueryDefinition query = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.ProjectRows)
            {
                Filter = new ProjectFilter([
                    ProjectStatus.Active,
                    ProjectStatus.Blocked,
                ]),
            }
        );

        Assert.Contains(
            "c.status IN (@s0, @s1)",
            query.QueryText,
            StringComparison.Ordinal
        );
        Assert.Equal(
            ["Active", "Blocked"],
            query
                .GetQueryParameters()
                .Where(parameter =>
                    parameter.Name.StartsWith("@s", StringComparison.Ordinal)
                )
                .Select(parameter => (string)parameter.Value)
        );
    }

    [Fact]
    public void TheFilterAndTheIdsArriveAsParametersNeverAsText()
    {
        string[] hostile = new[] { "p1' OR 1=1 --", "p2" };
        ProjectFilter filter = new([
            ProjectStatus.Planned,
            ProjectStatus.Blocked,
        ])
        {
            Only = ProjectPriority.High,
        };

        QueryDefinition rows = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.ProjectRows) { Filter = filter }
        );
        QueryDefinition byIds = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.ProjectsByIds)
            {
                ProjectIds = hostile,
            }
        );
        QueryDefinition count = CosmosLogbookContainer.BuildCountQuery(
            new LogbookQuery(LogbookQueryKind.Projects)
            {
                Filter = new ProjectFilter([])
                {
                    Except = ProjectPriority.High,
                },
            }
        );

        Assert.Contains(
            "c.status IN (@s0, @s1) AND c.priority = @only",
            rows.QueryText,
            StringComparison.Ordinal
        );
        Assert.True(
            rows.GetQueryParameters()
                .Select(parameter => parameter.Name)
                .ToHashSet()
                .SetEquals(["@type", "@kind", "@s0", "@s1", "@only"])
        );
        Assert.DoesNotContain(
            "OR 1=1",
            byIds.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "c.projectId IN (@p0, @p1)",
            byIds.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(byIds.GetQueryParameters(), parameter =>
            (string)parameter.Value == hostile[0]
        );
        Assert.StartsWith(
            "SELECT VALUE COUNT(1)",
            count.QueryText,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "c.priority != @except",
            count.QueryText,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ProjectionsCarryNoETag()
    {
        Assert.True(
            CosmosLogbookContainer.IsProjection(LogbookQueryKind.ProjectRows)
        );
        Assert.True(
            CosmosLogbookContainer.IsProjection(LogbookQueryKind.NoteTallies)
        );
        Assert.True(
            CosmosLogbookContainer.IsProjection(LogbookQueryKind.TasksDueBefore)
        );
        Assert.False(
            CosmosLogbookContainer.IsProjection(LogbookQueryKind.ProjectsByIds)
        );
        Assert.False(
            CosmosLogbookContainer.IsProjection(
                LogbookQueryKind.TasksOfProjects
            )
        );
    }
}
