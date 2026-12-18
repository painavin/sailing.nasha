/*
 * Module Name
 *
 *      SiteFilesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *
 * Abstract
 *
 *      The logbook's static pages are served with the same Cache-Control as
 *      staticwebapp.config.json.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.AspNetCore.Http;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public class SiteFilesFacts
{
    [Theory]
    [InlineData("/logbook", true)]
    [InlineData("/logbook/", true)]
    [InlineData("/Logbook/project/", true)]
    [InlineData("/logbooks/", false)]
    [InlineData("/account/", false)]
    [InlineData("/", false)]
    public void Logbook_pages_are_revalidated_and_private_everything_else_is_plain_no_cache(
        string path,
        bool logbook
    )
    {
        Assert.Equal(logbook, SiteFiles.IsLogbookPath(new PathString(path)));
        Assert.Equal("private, no-cache", SiteFiles.LogbookCacheControl);
    }
}
