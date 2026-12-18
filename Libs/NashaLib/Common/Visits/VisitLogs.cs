/*
 * Module Name
 *
 *      VisitLogs.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The one way visit queries reach the Log Analytics workspace behind
 *      Application Insights, through the Log Analytics query client with the
 *      host's managed identity (Log Analytics Reader on the workspace).
 *      Local has no workspace: the source says so and is never queried. A
 *      failed or partial query is an exception, never an empty answer.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.Monitor.Query.Logs;
using Azure.Monitor.Query.Logs.Models;
using Microsoft.Extensions.Options;

namespace NashaLib.Common.Visits;

public sealed class VisitsOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Visits";

    // The workspace's id (a GUID, not a secret): svnasha-log's customerId.
    // Required outside Local.
    public string? WorkspaceId { get; set; }
}

public sealed class VisitsOptionsValidator : IValidateOptions<VisitsOptions>
{
    public ValidateOptionsResult Validate(string? name, VisitsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return
            string.IsNullOrEmpty(options.WorkspaceId)
            || Guid.TryParse(options.WorkspaceId, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{VisitsOptions.SectionName}:WorkspaceId must be the "
                    + "workspace's id (a GUID)."
            );
    }
}

public interface IVisitLogs
{
    // False in Local: there is no workspace to query.
    bool IsAvailable { get; }

    // Each row is its column names and values; dates come back as
    // DateTimeOffset and numbers as long or double.
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        string query,
        CancellationToken cancellationToken
    );
}

internal sealed class UnavailableVisitLogs : IVisitLogs
{
    public bool IsAvailable => false;

    public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        string query,
        CancellationToken cancellationToken
    ) =>
        throw new InvalidOperationException(
            "There is no visit data in Local: nothing is queried."
        );
}

internal sealed class AzureVisitLogs(
    IOptions<VisitsOptions> options,
    TokenCredential credential
) : IVisitLogs
{
    private readonly Lazy<LogsQueryClient> _client = new(() =>
        new LogsQueryClient(credential)
    );

    public bool IsAvailable => true;

    public async Task<
        IReadOnlyList<IReadOnlyDictionary<string, object?>>
    > QueryAsync(string query, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        string workspaceId = options.Value.WorkspaceId
            ?? throw new InvalidOperationException(
                $"{VisitsOptions.SectionName}:WorkspaceId is not set, so "
                    + "the visit data cannot be read."
            );
        Response<LogsQueryResult> response =
            await _client.Value.QueryWorkspaceAsync(
                workspaceId,
                query,
                LogsQueryTimeRange.All,
                cancellationToken: cancellationToken
            );
        LogsQueryResult result = response.Value;
        if (result.Status != LogsQueryResultStatus.Success)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The visit query did not complete ({result.Status}): "
                        + $"{result.Error?.Message}"
                )
            );
        }

        List<IReadOnlyDictionary<string, object?>> rows = [];
        foreach (LogsTableRow row in result.Table.Rows)
        {
            Dictionary<string, object?> values = new(StringComparer.Ordinal);
            for (
                int columnIdx = 0;
                columnIdx < result.Table.Columns.Count;
                columnIdx++
            )
            {
                values[result.Table.Columns[columnIdx].Name] = row[columnIdx];
            }

            rows.Add(values);
        }

        return rows;
    }
}

public static class VisitRow
{
    // An empty text is no place at all, so a missing country and an empty
    // one share one row.
    public static string? Text(
        IReadOnlyDictionary<string, object?> row,
        string column
    ) =>
        Cell(row, column) is { } value
        && Convert.ToString(value, CultureInfo.InvariantCulture)
            is { Length: > 0 } text
            ? text
            : null;

    public static long Long(
        IReadOnlyDictionary<string, object?> row,
        string column
    ) =>
        Convert.ToInt64(
            Math.Round(Double(row, column)),
            CultureInfo.InvariantCulture
        );

    public static double Double(
        IReadOnlyDictionary<string, object?> row,
        string column
    ) =>
        Cell(row, column) is { } value
            ? Convert.ToDouble(value, CultureInfo.InvariantCulture)
            : 0;

    public static bool Bool(
        IReadOnlyDictionary<string, object?> row,
        string column
    ) =>
        Cell(row, column) is { } value
        && Convert.ToBoolean(value, CultureInfo.InvariantCulture);

    public static DateTimeOffset Time(
        IReadOnlyDictionary<string, object?> row,
        string column
    ) =>
        Cell(row, column) is DateTimeOffset at
            ? at
            : throw new InvalidOperationException(
                $"The visit query row has no time in '{column}'."
            );

    private static object? Cell(
        IReadOnlyDictionary<string, object?> row,
        string column
    ) => row.TryGetValue(column, out object? value) ? value : null;
}
