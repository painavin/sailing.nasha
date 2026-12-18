/*
 * Module Name
 *
 *      FakeTokenCredential.cs
 *
 * Abstract
 *
 *      A TokenCredential for tests: a token whose oid is the given id, or a
 *      failing or hanging one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;

namespace NashaLib.Tests;

// A null object id stands for a credential that fails, as when nobody ran 'az
// login'.
internal sealed class FakeTokenCredential(string? objectId) : TokenCredential
{
    public int Calls { get; private set; }

    // Never answers until cancelled, like an az CLI that stalls.
    public bool Hang { get; init; }

    public Action? OnCall { get; init; }

    public override AccessToken GetToken(
        TokenRequestContext requestContext,
        CancellationToken cancellationToken
    ) =>
        GetTokenAsync(requestContext, cancellationToken)
            .AsTask()
            .GetAwaiter()
            .GetResult();

    public override async ValueTask<AccessToken> GetTokenAsync(
        TokenRequestContext requestContext,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        OnCall?.Invoke();
        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (objectId is null)
        {
            throw new InvalidOperationException("no sign-in");
        }

        static string Part(object value) =>
            Convert
                .ToBase64String(
                    Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))
                )
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        return new AccessToken(
            $"{Part(new { alg = "none", typ = "JWT" })}.{Part(new { oid = objectId })}.",
            DateTimeOffset.UtcNow.AddHours(1)
        );
    }
}
