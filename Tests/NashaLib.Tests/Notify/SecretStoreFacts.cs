/*
 * Module Name
 *
 *      SecretStoreFacts.cs
 *
 * Abstract
 *
 *      One contract over the three secret stores (memory, the local SQLite
 *      table, Key Vault through a fake HTTP transport), plus the Key Vault
 *      store's own rules: a short cache that a save clears, a missing secret is
 *      a success with null, and a failure names the status and never the
 *      response body.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public abstract class SecretStoreContract : IDisposable
{
    protected abstract ISecretStore Create();

    public virtual void Dispose() { }

    [Fact]
    public async Task ASecretThatWasNeverSetIsASuccessWithNull()
    {
        Result<string?> read = await Create()
            .GetAsync(SecretNames.PushoverToken, CancellationToken.None);

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Null(read.Value);
    }

    [Fact]
    public async Task ASetSecretIsReadBackAndASecondSetReplacesIt()
    {
        ISecretStore store = Create();

        Result first = await store.SetAsync(
            SecretNames.PushoverToken,
            "first-value",
            CancellationToken.None
        );
        Result second = await store.SetAsync(
            SecretNames.PushoverToken,
            "second-value",
            CancellationToken.None
        );

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Equal(
            "second-value",
            (
                await store.GetAsync(
                    SecretNames.PushoverToken,
                    CancellationToken.None
                )
            ).Value
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad name")]
    [InlineData("a/b")]
    public async Task ABadNameIsAValidationFailureOnBothCalls(string name)
    {
        ISecretStore store = Create();

        Result<string?> read = await store.GetAsync(
            name,
            CancellationToken.None
        );
        Result write = await store.SetAsync(
            name,
            "value",
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, read.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, write.Error!.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyValueIsRefusedAndTheOldOneStays(string value)
    {
        ISecretStore store = Create();
        await store.SetAsync(
            SecretNames.PushoverToken,
            "kept",
            CancellationToken.None
        );

        Result write = await store.SetAsync(
            SecretNames.PushoverToken,
            value,
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, write.Error!.Kind);
        Assert.Equal(
            "kept",
            (
                await store.GetAsync(
                    SecretNames.PushoverToken,
                    CancellationToken.None
                )
            ).Value
        );
    }

    [Fact]
    public async Task OneSecretNeverShowsAnother()
    {
        ISecretStore store = Create();
        await store.SetAsync("one", "value-one", CancellationToken.None);

        Assert.Null(
            (await store.GetAsync("two", CancellationToken.None)).Value
        );
    }

    [Fact]
    public async Task AFailureNeverEchoesTheValueBeingSaved()
    {
        ISecretStore store = Create();

        Result write = await store.SetAsync(
            "bad name",
            "the-secret-value-xyz",
            CancellationToken.None
        );

        Assert.DoesNotContain(
            "the-secret-value-xyz",
            write.Error!.Message,
            StringComparison.Ordinal
        );
    }
}

public sealed class InMemorySecretStoreFacts : SecretStoreContract
{
    protected override ISecretStore Create() => new InMemorySecretStore();
}

public sealed class SqliteSecretStoreFacts : SecretStoreContract
{
    private readonly TempSqliteFile _file = new();

    protected override ISecretStore Create() =>
        new SqliteSecretStore(_file.NewDatabase(), TimeProvider.System);

    public override void Dispose() => _file.Dispose();

    [Fact]
    public async Task ASecretSurvivesANewStoreOverTheSameFile()
    {
        await Create()
            .SetAsync(
                SecretNames.PushoverToken,
                "kept-across-runs",
                CancellationToken.None
            );

        Assert.Equal(
            "kept-across-runs",
            (
                await Create()
                    .GetAsync(SecretNames.PushoverToken, CancellationToken.None)
            ).Value
        );
    }
}

public sealed class KeyVaultSecretStoreFacts : SecretStoreContract
{
    private readonly FakeVault _vault = new();

    private readonly FixedTimeProvider _time = new(
        new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero)
    );

    protected override ISecretStore Create() => Store(_vault, _time);

    private static KeyVaultSecretStore Store(FakeVault vault, TimeProvider time)
    {
        SecretClientOptions options = new()
        {
            Transport = new HttpClientTransport(new HttpClient(vault)),
            DisableChallengeResourceVerification = true,
        };
        options.Retry.MaxRetries = 0;
        return new KeyVaultSecretStore(
            new SecretClient(
                new Uri("https://svnasha-kv-test.vault.azure.net/"),
                new FakeTokenCredential("00000000-0000-0000-0000-000000000001"),
                options
            ),
            time
        );
    }

    [Fact]
    public async Task AReadIsCachedBrieflyAndASaveClearsTheCache()
    {
        ISecretStore store = Create();
        await store.SetAsync(
            SecretNames.PushoverToken,
            "v1",
            CancellationToken.None
        );

        await store.GetAsync(SecretNames.PushoverToken, CancellationToken.None);
        await store.GetAsync(SecretNames.PushoverToken, CancellationToken.None);
        int readsBeforeSave = _vault.Gets;
        await store.SetAsync(
            SecretNames.PushoverToken,
            "v2",
            CancellationToken.None
        );
        Result<string?> after = await store.GetAsync(
            SecretNames.PushoverToken,
            CancellationToken.None
        );

        Assert.Equal(1, readsBeforeSave);
        Assert.Equal(2, _vault.Gets);
        Assert.Equal("v2", after.Value);
    }

    [Fact]
    public async Task TheCacheExpiresAfterItsLifetimeAndAClockJumpBackCountsAsExpired()
    {
        ISecretStore store = Create();
        await store.SetAsync(
            SecretNames.PushoverToken,
            "v1",
            CancellationToken.None
        );
        await store.GetAsync(SecretNames.PushoverToken, CancellationToken.None);

        _time.Advance(
            TimeSpan.FromSeconds(KeyVaultSecretStore.CacheSeconds - 1)
        );
        await store.GetAsync(SecretNames.PushoverToken, CancellationToken.None);
        Assert.Equal(1, _vault.Gets);

        _time.Advance(TimeSpan.FromSeconds(1));
        await store.GetAsync(SecretNames.PushoverToken, CancellationToken.None);
        Assert.Equal(2, _vault.Gets);

        _time.Advance(TimeSpan.FromHours(-1));
        await store.GetAsync(SecretNames.PushoverToken, CancellationToken.None);
        Assert.Equal(3, _vault.Gets);
    }

    private sealed class SignInFails : TokenCredential
    {
        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => throw new CredentialUnavailableException("fake: no identity");

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => throw new CredentialUnavailableException("fake: no identity");
    }

    [Fact]
    public async Task AnIdentityThatCannotSignInIsAFailureResultOnBothCallsNotAThrow()
    {
        SecretClientOptions options = new()
        {
            Transport = new HttpClientTransport(new HttpClient(_vault)),
            DisableChallengeResourceVerification = true,
        };
        options.Retry.MaxRetries = 0;
        KeyVaultSecretStore store = new(
            new SecretClient(
                new Uri("https://svnasha-kv-test.vault.azure.net/"),
                new SignInFails(),
                options
            ),
            _time
        );

        Result<string?> read = await store.GetAsync(
            SecretNames.PushoverToken,
            CancellationToken.None
        );
        Result write = await store.SetAsync(
            SecretNames.PushoverToken,
            "value",
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Conflict, read.Error!.Kind);
        Assert.Contains(
            "could not sign in",
            read.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(ErrorKind.Conflict, write.Error!.Kind);
    }

    [Fact]
    public async Task AForbiddenReadIsAFailureNamingTheStatusAndNeverTheBody()
    {
        _vault.ForceStatus = HttpStatusCode.Forbidden;
        _vault.ForceBody =
            "{\"error\":{\"code\":\"Forbidden\",\"message\":\"Caller is not authorized: secret-body-text\"}}";

        Result<string?> read = await Create()
            .GetAsync(SecretNames.PushoverToken, CancellationToken.None);
        Result write = await Create()
            .SetAsync(
                SecretNames.PushoverToken,
                "value",
                CancellationToken.None
            );

        Assert.True(read.IsFailure);
        Assert.Contains("403", read.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "secret-body-text",
            read.Error.Message,
            StringComparison.Ordinal
        );
        Assert.True(write.IsFailure);
        Assert.Contains("403", write.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnreadableStoreIsNotCachedAsMissing()
    {
        ISecretStore store = Create();
        await store.SetAsync(
            SecretNames.PushoverToken,
            "v1",
            CancellationToken.None
        );
        _vault.ForceStatus = HttpStatusCode.InternalServerError;
        _vault.ForceBody = "{}";
        Result<string?> failed = await store.GetAsync(
            SecretNames.PushoverToken,
            CancellationToken.None
        );

        _vault.ForceStatus = null;
        Result<string?> recovered = await store.GetAsync(
            SecretNames.PushoverToken,
            CancellationToken.None
        );

        Assert.True(failed.IsFailure);
        Assert.Equal("v1", recovered.Value);
    }

    [Fact]
    public void TheVaultNameMustBeAKeyVaultName()
    {
        SecretStoreOptionsValidator validator = new();

        Assert.True(
            validator
                .Validate(
                    null,
                    new SecretStoreOptions { VaultName = "svnasha-kv" }
                )
                .Succeeded
        );
        Assert.True(
            validator
                .Validate(
                    null,
                    new SecretStoreOptions { VaultName = "svnasha-kv-test" }
                )
                .Succeeded
        );
        Assert.True(validator.Validate(null, new SecretStoreOptions()).Failed);
        Assert.True(
            validator
                .Validate(null, new SecretStoreOptions { VaultName = "ab" })
                .Failed
        );
        Assert.True(
            validator
                .Validate(
                    null,
                    new SecretStoreOptions { VaultName = "has space" }
                )
                .Failed
        );
        Assert.True(
            validator
                .Validate(
                    null,
                    new SecretStoreOptions
                    {
                        VaultName = "https://svnasha-kv.vault.azure.net/",
                    }
                )
                .Failed
        );
        Assert.True(
            validator
                .Validate(null, new SecretStoreOptions { VaultName = "-bad" })
                .Failed
        );
    }

    // Answers the two Key Vault calls the store makes, in the shape Key Vault
    // sends.
    private sealed class FakeVault : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _secrets = new(
            StringComparer.Ordinal
        );

        public int Gets { get; private set; }

        public HttpStatusCode? ForceStatus { get; set; }

        public string ForceBody { get; set; } = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (ForceStatus is { } forced)
            {
                return Json(forced, ForceBody);
            }

            // Key Vault's SDK first sends a body-less request and expects a
            // Bearer challenge before it sends the real one.
            if (request.Headers.Authorization is null)
            {
                HttpResponseMessage challenge = Json(
                    HttpStatusCode.Unauthorized,
                    "{}"
                );
                challenge.Headers.WwwAuthenticate.ParseAdd(
                    "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001\", resource=\"https://vault.azure.net\""
                );
                return challenge;
            }

            string name = request.RequestUri!.AbsolutePath.Split(
                '/',
                StringSplitOptions.RemoveEmptyEntries
            )[1];
            if (request.Method == HttpMethod.Put)
            {
                string body = await request.Content!.ReadAsStringAsync(
                    cancellationToken
                );
                string value = System
                    .Text.Json.JsonDocument.Parse(body)
                    .RootElement.GetProperty("value")
                    .GetString()!;
                _secrets[name] = value;
                return Json(HttpStatusCode.OK, Secret(name, value));
            }

            Gets++;
            return _secrets.TryGetValue(name, out string? stored)
                ? Json(HttpStatusCode.OK, Secret(name, stored))
                : Json(
                    HttpStatusCode.NotFound,
                    "{\"error\":{\"code\":\"SecretNotFound\",\"message\":\"not found\"}}"
                );
        }

        private static string Secret(string name, string value) =>
            $"{{\"value\":\"{value}\",\"id\":\"https://svnasha-kv-test.vault.azure.net/secrets/{name}/0123456789abcdef\",\"attributes\":{{\"enabled\":true}}}}";

        private static HttpResponseMessage Json(
            HttpStatusCode status,
            string body
        ) =>
            new(status)
            {
                Content = new StringContent(
                    body,
                    Encoding.UTF8,
                    "application/json"
                ),
            };
    }
}
