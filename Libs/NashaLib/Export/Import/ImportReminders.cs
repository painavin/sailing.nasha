/*
 * Module Name
 *
 *      ImportReminders.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 5
 *
 * Abstract
 *
 *      What a new site needs that the archive cannot carry, printed by
 *      every dry run as a reminder; it is not a script.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;

namespace NashaLib.Export;

internal static class ImportReminders
{
    public static IReadOnlyList<string> Lines { get; } =
    [
        "Not in the archive, so not restored (when this is another site, do them yourself):",
        "  - Azure infrastructure (Bicep) and DNS for the domain and email",
        "  - The Entra tenant: app registration, sign-in flow, app roles and every role assignment",
        "  - The Owner's data roles and the AI assistant connector's tenant and client ids",
        "  - Key Vault secrets (never exported) and the CI variables",
        "  - The basemap, and the boat's device enrollment (the boat must enroll again)",
        "  - Alert recipients and Pushover subscriptions are imported but point at the old person ids until mapped: review them before the site is armed",
        "  - Settings holding an address, a domain or an email, and content links to the old domain, are imported as they were",
        "  - The import creates each person's account disabled and with no role: enable (users enable) and give roles (users assign) to whoever should sign in",
        "See docs/architecture/export/sqlite-archive.md section 5.",
    ];
}
