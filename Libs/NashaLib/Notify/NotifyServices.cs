/*
 * Module Name
 *
 *      NotifyServices.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 8
 *
 * Abstract
 *
 *      DI registration for alarm delivery: the Pushover client over an
 *      HttpClient with the standard resilience handler (retries only for 5xx
 *      and timeouts, never a 4xx and never the send), the alarm email, and
 *      the test alarm service.
 *      The API hosts call this; the alert recipients seam (IAlertRecipients) is
 *      registered with the people stores.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using Polly;
using Polly.Retry;
using Polly.Timeout;

namespace NashaLib.Notify;

public static class NotifyServices
{
    // A send has no idempotency key: a retry after an unknown outcome could
    // ring twice, so only the caller's cancel by tag follows it.
    private static bool ShouldRetry(
        RetryPredicateArguments<HttpResponseMessage> arguments
    ) =>
        !IsSend(arguments.Context)
        && (
            arguments.Outcome.Exception
                is HttpRequestException
                    or TimeoutRejectedException
            || arguments.Outcome.Result
                is { StatusCode: >= HttpStatusCode.InternalServerError }
        );

    private static bool IsSend(ResilienceContext context) =>
        context.GetRequestMessage() is { } request
        && request.Options.TryGetValue(PushoverClient.NoRetry, out bool noRetry)
        && noRetry;

    public static IServiceCollection AddNashaNotify(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<PushoverOptions>()
            .Bind(configuration.GetSection(PushoverOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<PushoverOptions>,
                PushoverOptionsValidator
            >()
        );

        IHttpClientBuilder pushover = services.AddHttpClient<
            IPushoverClient,
            PushoverClient
        >(
            (provider, client) =>
            {
                client.BaseAddress = provider
                    .GetRequiredService<IOptions<PushoverOptions>>()
                    .Value.BaseAddress;
                // The resilience handler's timeouts apply; this only has to be
                // longer than all of them.
                client.Timeout = TimeSpan.FromSeconds(
                    PushoverLimits.TotalTimeoutSeconds + 30
                );
            }
        );

        // The receipt call carries the token in its query, so the factory's
        // request logging (which prints the address) is removed.
        pushover.RemoveAllLoggers();
        pushover.AddStandardResilienceHandler(options =>
        {
            options.Retry.MaxRetryAttempts = PushoverLimits.RetryAttempts;
            options.Retry.Delay = TimeSpan.FromSeconds(
                PushoverLimits.RetryDelaySeconds
            );
            options.Retry.BackoffType = DelayBackoffType.Constant;
            options.Retry.UseJitter = false;
            options.Retry.ShouldHandle = arguments =>
                ValueTask.FromResult(ShouldRetry(arguments));
            options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(
                PushoverLimits.AttemptTimeoutSeconds
            );
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(
                PushoverLimits.TotalTimeoutSeconds
            );
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(
                2 * PushoverLimits.TotalTimeoutSeconds
            );
            // An alarm must never be refused by a breaker that opened on
            // earlier failures.
            options.CircuitBreaker.MinimumThroughput = 10_000;
        });

        services
            .AddOptions<AlertMailOptions>()
            .Bind(configuration.GetSection(AlertMailOptions.SectionName));
        // Local never reaches Azure (design rule 2), so its alarm email stays
        // in memory.
        bool local =
            NashaEnvironments.TryParse(
                configuration[NashaOptions.EnvironmentKey],
                out NashaEnvironment environment
            )
            && environment == NashaEnvironment.Local;
        if (local)
        {
            services.TryAddSingleton<InMemoryAlertMailer>();
            services.TryAddSingleton<IAlertMailer>(provider =>
                provider.GetRequiredService<InMemoryAlertMailer>()
            );
        }
        else
        {
            services.TryAddSingleton<IAlertMailer>(
                provider => new AcsAlertMailer(
                    provider.GetRequiredService<IOptions<AlertMailOptions>>(),
                    provider.GetRequiredService<TokenCredential>()
                )
            );
        }

        services.TryAddSingleton<TestAlarmService>();
        return services;
    }
}
