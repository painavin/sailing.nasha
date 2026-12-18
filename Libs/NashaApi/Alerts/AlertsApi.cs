/*
 * Module Name
 *
 *      AlertsApi.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      The alarm channel routes. Self service for Crew, Lookout, Editor and
 *      Owner: subscribe to or leave Pushover, the return from Pushover, and the
 *      status. Owner only: the people on the alert list, their alert email,
 *      removing a subscriber, checking every stored key, and the write-only
 *      Pushover token. Every call checks the role first and nothing is cached.
 *      A key, the token and an unmasked email are never in an answer. Flow:
 *      alarm-delivery.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaApi.Apis;

public static class AlertsRoutes
{
    public const string PersonIdParameter = "personId";

    public const string PushoverMe = "alerts/pushover/me";

    public const string PushoverSubscribe = "alerts/pushover/subscribe";

    public const string PushoverUnsubscribe = "alerts/pushover/unsubscribe";

    public const string PushoverReturn = "alerts/pushover/return";

    public const string People = "alerts/people";

    public const string PersonEmail = "alerts/people/{personId}/email";

    public const string PersonPushover = "alerts/people/{personId}/pushover";

    public const string CheckSubscribers = "alerts/check-subscribers";

    public const string PushoverToken = "alerts/pushover-token";

    // The calls that take no body refuse one over this unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the alarm routes that need none accept",
        "bytes"
    )]
    public const int MaxEmptyBodyBytes = 256;

    // A random value of 22 characters, a 30 character key and three flags.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the Pushover return call accepts",
        "bytes"
    )]
    public const int MaxReturnBytes = 1024;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the alert email call accepts",
        "bytes"
    )]
    public const int MaxEmailBytes = 512;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the Pushover token call accepts",
        "bytes"
    )]
    public const int MaxTokenBytes = 256;
}

// Where to send the browser: Pushover's own subscribe page, with the return
// links in it.
public sealed record PushoverRedirectResponse(string Url);

// Every field is as Pushover's redirect gave it; the server decides what it
// means.
public sealed record PushoverReturnRequest(
    string? Rand,
    string? PushoverUserKey,
    bool? Unsubscribed,
    bool? Declined
);

// Outcome is subscribed, unsubscribed or declined.
public sealed record PushoverReturnResponse(string Outcome);

public sealed record AlertEmailRequest(string? Email);

public sealed record AlertSubscriberRemovedResponse(
    string Message,
    AlertPersonView Person
);

// The token is only ever sent to the server, never back.
public sealed record PushoverTokenRequest(string? Token);

public sealed class AlertsApi(
    PushoverSubscriptions subscriptions,
    AlertPeopleAdmin admin,
    RoleGuard roleGuard
)
{
    // Self service: the four working roles. The person is whoever is signed in,
    // never someone named in the request.
    public Result<IReadOnlySet<Role>> CheckSelfAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireLocationAccess(principal);
    }

    public Result<IReadOnlySet<Role>> CheckOwnerAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner);
    }

    public async Task<Result<PushoverStatus>> GetStatusAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<string> self = Self(principal);
        return self.IsFailure
            ? self.Error
            : await subscriptions.StatusAsync(self.Value, cancellationToken);
    }

    public Task<Result<PushoverRedirectResponse>> SubscribeAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    ) =>
        BeginAsync(principal, PendingPushoverKind.Subscribe, cancellationToken);

    public Task<Result<PushoverRedirectResponse>> UnsubscribeAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    ) =>
        BeginAsync(
            principal,
            PendingPushoverKind.Unsubscribe,
            cancellationToken
        );

    public async Task<Result<PushoverReturnResponse>> ReturnAsync(
        NashaPrincipal principal,
        PushoverReturnRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<string> self = Self(principal);
        if (self.IsFailure)
        {
            return self.Error;
        }

        if (request is null)
        {
            return Error.Validation(PushoverSubscriptions.InvalidLinkMessage);
        }

        Result<PushoverReturnOutcome> done = await subscriptions.CompleteAsync(
            self.Value,
            new PushoverReturn(
                request.Rand,
                request.PushoverUserKey,
                request.Unsubscribed == true,
                request.Declined == true
            ),
            cancellationToken
        );
        return done.IsFailure
            ? done.Error
            : new PushoverReturnResponse(
                done.Value.ToString().ToLowerInvariant()
            );
    }

    public async Task<Result<AlertPeopleResponse>> ListPeopleAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckOwnerAccess(principal);
        return access.IsFailure
            ? access.Error
            : await admin.ListAsync(cancellationToken);
    }

    public async Task<Result<AlertPersonView>> SetEmailAsync(
        NashaPrincipal principal,
        string? personId,
        AlertEmailRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<(string Actor, string Person)> ids = OwnerAndPerson(
            principal,
            personId
        );
        if (ids.IsFailure)
        {
            return ids.Error;
        }

        return request is null
            ? Error.Validation("The request needs a JSON body.")
            : await admin.SetEmailAsync(
                ids.Value.Actor,
                ids.Value.Person,
                request.Email,
                cancellationToken
            );
    }

    public async Task<Result<AlertPersonView>> ClearEmailAsync(
        NashaPrincipal principal,
        string? personId,
        CancellationToken cancellationToken
    )
    {
        Result<(string Actor, string Person)> ids = OwnerAndPerson(
            principal,
            personId
        );
        return ids.IsFailure
            ? ids.Error
            : await admin.ClearEmailAsync(
                ids.Value.Actor,
                ids.Value.Person,
                cancellationToken
            );
    }

    public async Task<
        Result<AlertSubscriberRemovedResponse>
    > RemoveSubscriberAsync(
        NashaPrincipal principal,
        string? personId,
        CancellationToken cancellationToken
    )
    {
        Result<(string Actor, string Person)> ids = OwnerAndPerson(
            principal,
            personId
        );
        if (ids.IsFailure)
        {
            return ids.Error;
        }

        Result<AlertPersonView> removed = await admin.RemoveSubscriberAsync(
            ids.Value.Actor,
            ids.Value.Person,
            cancellationToken
        );
        return removed.IsFailure
            ? removed.Error
            : new AlertSubscriberRemovedResponse(
                AlertPeopleAdmin.KeyClearedMessage,
                removed.Value
            );
    }

    public async Task<Result<SubscriberChecksResponse>> CheckSubscribersAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckOwnerAccess(principal);
        return access.IsFailure
            ? access.Error
            : await admin.CheckSubscribersAsync(cancellationToken);
    }

    public async Task<Result<PushoverTokenStatus>> GetTokenAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckOwnerAccess(principal);
        return access.IsFailure
            ? access.Error
            : await admin.GetTokenAsync(cancellationToken);
    }

    public async Task<Result<PushoverTokenStatus>> SetTokenAsync(
        NashaPrincipal principal,
        PushoverTokenRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<(string Actor, string Person)> ids = OwnerAndPerson(
            principal,
            null,
            needPerson: false
        );
        if (ids.IsFailure)
        {
            return ids.Error;
        }

        return request is null
            ? Error.Validation("The request needs a JSON body.")
            : await admin.SetTokenAsync(
                ids.Value.Actor,
                request.Token,
                cancellationToken
            );
    }

    private async Task<Result<PushoverRedirectResponse>> BeginAsync(
        NashaPrincipal principal,
        PendingPushoverKind kind,
        CancellationToken cancellationToken
    )
    {
        Result<string> self = Self(principal);
        if (self.IsFailure)
        {
            return self.Error;
        }

        Result<string> url = await subscriptions.BeginAsync(
            self.Value,
            kind,
            cancellationToken
        );
        return url.IsFailure
            ? url.Error
            : new PushoverRedirectResponse(url.Value);
    }

    private Result<string> Self(NashaPrincipal principal)
    {
        Result<IReadOnlySet<Role>> access = CheckSelfAccess(principal);
        return access.IsFailure
            ? access.Error
            : principal.User?.Value
                ?? throw new InvalidOperationException(
                    "An alarm channel call reached the service without a signed-in person."
                );
    }

    // The Owner's id, and the person named in the address (an object id;
    // anything else is not a person).
    private Result<(string Actor, string Person)> OwnerAndPerson(
        NashaPrincipal principal,
        string? personId,
        bool needPerson = true
    )
    {
        Result<IReadOnlySet<Role>> access = CheckOwnerAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        string actor = principal.User?.Value
            ?? throw new InvalidOperationException(
                "An alarm channel change reached the service without a signed-in actor."
            );
        if (!needPerson)
        {
            return (actor, string.Empty);
        }

        return IdentityKey.TryParse(personId, out IdentityKey? key)
            ? (actor, key.Value)
            : Error.NotFound("There is no such person.");
    }
}
