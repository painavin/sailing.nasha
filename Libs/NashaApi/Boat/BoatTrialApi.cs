/*
 * Module Name
 *
 *      BoatTrialApi.cs
 *
 * Abstract
 *
 *      POST /api/boat/trial-echo (trial 1): proves a boat's Entra token reaches
 *      our code through the Static Web Apps proxy and is checked there. Returns
 *      the device identity, or a bare 403.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NashaApi.Helpers;
using NashaLib.Boat;
using NashaLib.Common;

namespace NashaApi.Apis;

public sealed record BoatTrialEchoResponse(
    string ClientId,
    string ServicePrincipalId,
    DateTimeOffset ExpiresAt,
    string TokenHeader
);

public sealed partial class BoatTrialApi(
    BoatTokenValidator validator,
    ILogger<BoatTrialApi> logger
)
{
    public const string Route = "boat/trial-echo";

    // The trial finds out whether the proxy keeps Authorization; if it doesn't,
    // the boat uses this header instead.
    public const string BoatAuthorizationHeader = "X-Boat-Authorization";

    private static readonly string[] _tokenHeaders =
    [
        "Authorization",
        BoatAuthorizationHeader,
    ];

    public async Task<Result<BoatTrialEchoResponse>> EchoAsync(
        HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        // Fail loudly: with no tenant configured every boat is refused, and
        // that is a fault, not a refusal.
        if (!validator.IsConfigured)
        {
            LogNotConfigured(logger, BoatAuthOptions.SectionName);
        }

        Error? lastError = null;
        foreach (string header in _tokenHeaders)
        {
            string value = request.Headers[header].ToString();
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            Result<DeviceIdentity> result = await validator
                .ValidateAsync(value, cancellationToken)
                .ConfigureAwait(false);
            if (result.IsSuccess)
            {
                DeviceIdentity device = result.Value;
                LogAccepted(logger, device.ClientId, header);
                return new BoatTrialEchoResponse(
                    device.ClientId,
                    device.ServicePrincipalId,
                    device.ExpiresAt,
                    header
                );
            }

            // Unverified issuer and audience, for the log only: shows whether
            // the proxy replaced the header.
            LogRefused(
                logger,
                header,
                result.Error.Message,
                DescribeUnverified(value)
            );
            lastError = result.Error;
        }

        return lastError ?? Error.Forbidden("No bearer token was presented.");
    }

    private static string DescribeUnverified(string headerValue)
    {
        string token = headerValue.StartsWith(
            "Bearer ",
            StringComparison.OrdinalIgnoreCase
        )
            ? headerValue[7..].Trim()
            : headerValue;
        JsonWebTokenHandler handler = new();
        if (!handler.CanReadToken(token))
        {
            return "not a JWT";
        }

        try
        {
            JsonWebToken jwt = handler.ReadJsonWebToken(token);
            return $"iss={UntrustedText.ForLog(jwt.Issuer)} aud={UntrustedText.ForLog(string.Join(',', jwt.Audiences))}";
        }
        catch (Exception ex)
            when (ex is ArgumentException or SecurityTokenException)
        {
            return "unreadable JWT";
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "No Entra tenant is configured in {Section}; every boat request is refused."
    )]
    private static partial void LogNotConfigured(
        ILogger logger,
        string section
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Boat token in {Header} refused: {Reason} ({Unverified})"
    )]
    private static partial void LogRefused(
        ILogger logger,
        string header,
        string reason,
        string unverified
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Boat token accepted from {ClientId} in {Header}"
    )]
    private static partial void LogAccepted(
        ILogger logger,
        string clientId,
        string header
    );
}
