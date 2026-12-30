# Boat check-in contract

> Feature: [Boat check-in](../../features.md#boat-check-in), [Remote commands and boat state](../../features.md#remote-commands-and-boat-state).
> Last updated: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-21 (earlier: 2026-12-15, moved here from the architecture overview: the contract, the token checks and renewal, and the device credentials).
> The server defines this contract and the boat is built to meet it. The roles and the other security rules are in [security](../common/security.md).

## 1. Boat check-in contract

The server defines this contract; the gateway is built to meet it ([server first](../../../.claude/CLAUDE.md#communication-style)). Version `1`.

**Endpoint:** `POST https://www.svnasha.com/api/boat/checkin`, TLS 1.2+, header `Authorization: Bearer <Entra access token>`.
JSON, UTF-8, gzip allowed.

### Request

```json
{
  "contract": 1,
  "batchId": "3f7c…",                     // unique per request; a retried request reuses it
  "sentAt": "2026-12-07T23:59:58.120Z",
  "deltas": [ /* Signal K delta messages, SI units, each update with its own timestamp */ ],
  "commandResults": [
    { "commandId": "c-…", "status": "done|rejected|failed|expired", "completedAt": "…", "detail": "…" }
  ],
  "status": { "uptimeSeconds": 0, "bufferedDeltas": 0, "offlineOnPurposeUntil": null }
}
```

### Response `200`

```json
{
  "contract": 1,
  "serverTime": "…",
  "nextCheckInSeconds": 10,                // the server sets the pace; placeholder until trial 4
  "commands": [
    { "commandId": "c-…", "path": "navigation.anchor.…", "value": {}, "issuedAt": "…", "expiresAt": "…" }
  ],
  "config": { "recordedPathsVersion": 3 }  // the gateway fetches the new list when this changes
}
```

### Rules

1. **Idempotent and order-tolerant:**
   - A repeated `batchId` is acknowledged without storing anything twice.
   - Each value is keyed by (device, path, source, timestamp), so duplicates are discarded and late or out-of-order data is accepted with its original timestamp.
   - After an outage the gateway sends its buffer oldest first, in batches.
2. **Commands:** created only by an Editor or the Owner, checked by role on the server for every request; every command has an id, an `expiresAt`, and an audit entry.
   - The server sends a command until the gateway reports a result or it expires.
   - The gateway executes each `commandId` at most once and never after `expiresAt`.
   - The gateway checks it against its own allow-list and safety limits, and reports the result in a later check-in.
   - Expired commands are reported as `expired`, never run late.
3. **Heartbeat:** every check-in is a heartbeat.
   The watchdog raises "boat gone silent" when check-ins stop for longer than its threshold, unless "offline on purpose" is active.
4. **Errors:**
   - `400` malformed (the gateway logs and drops that batch).
   - `401` token missing or expired (get a new token and retry once).
   - `403` token valid but the device isn't allowed (stop and alert locally).
   - `413` batch too large (send smaller).
   - `429` too fast (wait `Retry-After`).
   - `5xx` retry with backoff, keeping the buffer.
5. **What's recorded:** deltas for paths not in the recorded list are discarded on arrival.
6. **Cameras** use the same device identity but their own endpoints, defined when the cameras are built.

## 2. How the boat's token is checked and renewed

Each device is an Entra app registration with a certificate credential: the boat signs a JWT (`PS256`, `x5t#S256`; MSAL's `WithCertificate()` does it) and asks for a token for `svnasha-api`.

Whether the Static Web Apps proxy passes `Authorization: Bearer` to `svnasha-fn` unchanged is **not documented and not yet confirmed** (the boat side isn't built); if it replaces it, the boat sends the same token in **`X-Boat-Authorization`**, which `BoatTrialApi` also reads. Requests are cut at 45 seconds ([apis-overview](https://learn.microsoft.com/azure/static-web-apps/apis-overview#api-constraints)).

`Libs/NashaApi/Common/Auth/BoatTokenValidator.cs` uses Microsoft.IdentityModel (`JsonWebTokenHandler` and the OpenID Connect `ConfigurationManager`; NashaApi stays host-independent) and returns `Result<DeviceIdentity>`, Forbidden for every token fault:

| Check | Rule |
|---|---|
| Header | `Bearer <token>`, scheme case-insensitive, at most `BoatTokenValidator.MaxHeaderLength` (16 KB) |
| Signature | RS256, a key from the tenant's published signing keys, cached and refreshed when an unknown key ID turns up, so Entra's key rollover needs no deploy |
| Issuer | exactly `https://login.microsoftonline.com/{tenant}/v2.0` (v2 tokens only) |
| Audience | the `svnasha-api` client ID (a v2 token's `aud` is the client ID, not the App ID URI) |
| Lifetime | `nbf` and `exp` against the injected `TimeProvider`, with `BoatTokenValidator.ClockSkew` (1 minute) |
| App-only | no `scp` claim of any type (a user token is refused), and `idtyp` must be `app`: an optional access-token claim that `svnasha-api` requests in `Infra/entra/boatIdentity.bicep` |
| Role | `roles` contains `Boat.CheckIn` |
| Device | `azp` is in `Nasha:Boat:AllowedClientIds`; removing a client ID revokes that device on its next request |
| Identity | `oid` (the device's service principal) is present |

An Entra metadata outage **throws** (a 500, logged) instead of refusing the boat, so it is a visible fault, not a false "boat refused".
Configuration is the `Nasha:Boat` section (`BoatAuthOptions`: `TenantId`, `Audience`, `AllowedClientIds`); malformed values stop the host at startup, and an empty section refuses every boat and logs an error on each attempt.
Tests: `Tests/NashaLib.Tests/Boat/BoatTokenValidatorFacts.cs`, `BoatAuthOptionsFacts.cs`, `BoatTrialApiFacts.cs`.

**Token lifetime and the boat's refresh rule (contract):** Entra tokens last a random 60 to 90 minutes and client credentials give no refresh token ([access tokens](https://learn.microsoft.com/entra/identity-platform/access-tokens#token-lifetime)).
- The boat gets a token through MSAL (`AcquireTokenForClient`) before every check-in and lets MSAL's cache and `refresh_in` (about half the lifetime) renew it in the background; if Entra returns no `refresh_in`, renew once less than half the lifetime remains.
- A token that fails to renew is still used until it expires, and a failed renewal is never reported as the server being down.
- The watchdog allows at least one token lifetime plus the clock skew before it counts a refused boat as silent, and raises a separate "boat can't sign in" alarm when check-ins arrive but are refused.

The registrations and settings are made as in [dev-setup §5b](../../guides/dev-setup.md#5b-boat-sign-in-the-entra-registrations-and-settings).
The Microsoft Graph Bicep extension (`microsoftgraph/v1.0:1.0.0`) supports applications, service principals, `appRoleAssignedTo` and certificate `keyCredentials` (not passwords) but has no `what-if`, so it lives in its own file, `Infra/entra/boatIdentity.bicep`, deployed by hand.

## 3. Device credentials

- **Device credentials:** each device is an Entra app registration **in the workforce tenant** (client credentials in an External ID tenant are a paid add-on, billed per token) with a certificate credential (private key on the device only) and the app role `Boat.CheckIn`.
  - The device registry in `boat` lists each device's client id and status.
  - NashaApi validates every token with Microsoft.IdentityModel (`JsonWebTokenHandler` with the tenant's OpenID Connect metadata, `Libs/NashaApi/Common/Auth/BoatTokenValidator.cs`): issuer, audience, expiry, role, and a client id that's registered and not revoked.
  - Revoking = removing the credential in Entra and marking the device revoked.
  - `NashaApp device add/revoke` manages both.
  - The boat refreshes its token well before it expires, so a short Entra outage doesn't stop check-ins.
