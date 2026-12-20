/*
 * Module Name
 *
 *      CrossSiteCheck.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 6
 *
 * Abstract
 *
 *      Refuses a state-changing browser request that the browser says came
 *      from another site: Fetch Metadata (Sec-Fetch-Site) first, the Origin
 *      header when that is absent. A request with neither is not a browser
 *      and is allowed. Never used on the boat's bearer-token routes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaApi.Helpers;

public sealed class CrossSiteCheck(IOptionsMonitor<SiteOptions> site)
{
    public const string FetchSite = "Sec-Fetch-Site";

    public const string Refused = "cross-site request refused";

    // The same answer whoever calls, so a refusal says nothing about the
    // caller being signed in.
    public static ProblemDetails Problem() =>
        ApiProblems.ToProblemDetails(Error.Forbidden(Refused), signedIn: true);

    public Result Check(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Allows(
            request.Headers[FetchSite].Count,
            request.Headers[FetchSite].ToString(),
            request.Headers.Origin.Count,
            request.Headers.Origin.ToString(),
            site.CurrentValue.PublicUrl,
            $"{request.Scheme}://{request.Host}"
        )
            ? Result.Success()
            : Result.Failure(Error.Forbidden(Refused));
    }

    // same-site is refused: a sibling subdomain is same-site and carries the
    // cookie, and our own pages are same-origin.
    // A header seen more than once, or with a value we do not know, is
    // refused rather than guessed at.
    internal static bool Allows(
        int fetchSiteCount,
        string fetchSite,
        int originCount,
        string origin,
        Uri publicUrl,
        string requestOrigin
    )
    {
        if (fetchSiteCount > 0)
        {
            return fetchSiteCount == 1
                && (
                    fetchSite.Equals(
                        "same-origin",
                        StringComparison.OrdinalIgnoreCase
                    )
                    || fetchSite.Equals(
                        "none",
                        StringComparison.OrdinalIgnoreCase
                    )
                );
        }

        if (originCount == 0)
        {
            return true;
        }

        return originCount == 1
            && (
                SameOrigin(origin, publicUrl.GetLeftPart(UriPartial.Authority))
                || SameOrigin(origin, requestOrigin)
            );
    }

    private static bool SameOrigin(string origin, string expected) =>
        Uri.TryCreate(origin, UriKind.Absolute, out Uri? parsed)
        && Uri.TryCreate(expected, UriKind.Absolute, out Uri? known)
        && parsed.AbsolutePath == "/"
        && !origin.EndsWith('/')
        && parsed
            .GetLeftPart(UriPartial.Authority)
            .Equals(
                known.GetLeftPart(UriPartial.Authority),
                StringComparison.OrdinalIgnoreCase
            );
}
