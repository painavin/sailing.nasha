/*
 * Module Name
 *
 *      McpToolResults.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      An API Result as a tool result: the API's own record as JSON text, or the API's error message with isError. Nothing is added or filtered.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using NashaLib.Common;
using Result = NashaLib.Common.Result;

namespace NashaApi.Mcp;

public static class McpToolResults
{
    private static readonly JsonSerializerOptions _json = new(
        JsonSerializerDefaults.Web
    );

    public static CallToolResult From<T>(Result<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.IsSuccess ? Json(result.Value) : Failed(result.Error);
    }

    public static CallToolResult From(Result result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.IsSuccess
            ? Text("Done.", isError: false)
            : Failed(result.Error);
    }

    public static CallToolResult Json<T>(T value) =>
        Text(JsonSerializer.Serialize(value, _json), isError: false);

    public static CallToolResult Failed(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        // The API's refusal in full: the message, then the per-field errors
        // and (on a stale write) what is stored now, as its problem body has.
        string text = error.Message;
        if (error.FieldErrors is not null || error.Details is not null)
        {
            text +=
                "\n"
                + JsonSerializer.Serialize(
                    new { errors = error.FieldErrors, current = error.Details },
                    _json
                );
        }

        return Text(text, isError: true);
    }

    private static CallToolResult Text(string text, bool isError) =>
        new()
        {
            IsError = isError,
            Content = [new TextContentBlock { Text = text }],
        };
}
