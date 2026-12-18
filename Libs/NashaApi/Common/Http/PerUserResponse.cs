/*
 * Module Name
 *
 *      PerUserResponse.cs
 *
 * Abstract
 *
 *      Marks a response that depends on who is asking, so no cache keeps or
 *      shares it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.AspNetCore.Http;

namespace NashaApi.Helpers;

public static class PerUserResponse
{
    // Roles change on revoke and Crew expiry; a cached answer would outlive
    // them (security review finding 4).
    public const string CacheControl = "no-store";

    public static void MarkNoStore(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }
}
