/*
 * Module Name
 *
 *      DeviceIdentity.cs
 *
 * Abstract
 *
 *      Who a boat request comes from, once its credential has been checked (T3, decision #32).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Boat;

// ClientId is the device's Entra app registration; removing it from the allow list revokes that device alone.
public sealed record DeviceIdentity(string ClientId, string ServicePrincipalId, DateTimeOffset ExpiresAt);
