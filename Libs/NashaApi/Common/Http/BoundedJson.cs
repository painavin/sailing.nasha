/*
 * Module Name
 *
 *      BoundedJson.cs
 *
 *      Reads a JSON request body of at most a stated size, whatever the
 *      Content-Length says (a chunked body has none), and never parses more
 *      than that. The caller runs its role check first, so a stranger's body is
 *      never read at all.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace NashaApi.Helpers;

public enum BoundedBodyProblem
{
    None,
    NotJson,
    TooLarge,
    Invalid,
}

public sealed record BoundedBody<T>(T? Body, BoundedBodyProblem Problem)
    where T : class;

public static class BoundedJson
{
    private const int ChunkBytes = 8 * 1024;

    public static async Task<BoundedBody<T>> ReadAsync<T>(
        HttpRequest request,
        int maxBytes,
        JsonSerializerOptions options,
        CancellationToken cancellationToken
    )
        where T : class
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        if (!request.HasJsonContentType())
        {
            return new BoundedBody<T>(null, BoundedBodyProblem.NotJson);
        }

        if (request.ContentLength > maxBytes)
        {
            return new BoundedBody<T>(null, BoundedBodyProblem.TooLarge);
        }

        using MemoryStream buffer = new();
        byte[] chunk = new byte[ChunkBytes];
        int read;
        while (
            (read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0
        )
        {
            if (buffer.Length + read > maxBytes)
            {
                return new BoundedBody<T>(null, BoundedBodyProblem.TooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        try
        {
            T? body = JsonSerializer.Deserialize<T>(buffer.ToArray(), options);
            return body is null
                ? new BoundedBody<T>(null, BoundedBodyProblem.Invalid)
                : new BoundedBody<T>(body, BoundedBodyProblem.None);
        }
        catch (JsonException)
        {
            return new BoundedBody<T>(null, BoundedBodyProblem.Invalid);
        }
    }
}
