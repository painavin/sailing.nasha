/*
 * Module Name
 *
 *      Areas.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Visibility by area and role: each area has a fixed list of roles that
 *      may read and edit it. The area table is in security section 1.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Common;

// Public is zero, so an unset area is the least protected one only for reading;
// editing Public still needs Editor.
public enum Area
{
    Public = 0,
    Logbook = 1,
    Money = 2,
    Documents = 3,
    CrewDocuments = 4,
    Admin = 5,

    // Blog and journal posts: anyone may read (the post's own audience
    // decides), Editor and Owner write.
    Content = 6,
}

public static class AreaRules
{
    public static Role ReadRole(Area area) =>
        area switch
        {
            Area.Public => Role.Public,
            Area.Logbook => Role.Crew,
            Area.Money => Role.Editor,
            Area.Documents => Role.Editor,
            Area.CrewDocuments => Role.Crew,
            Area.Admin => Role.Owner,
            Area.Content => Role.Public,
            _ => throw new ArgumentOutOfRangeException(
                nameof(area),
                area,
                "Unknown area."
            ),
        };

    public static Role EditRole(Area area) =>
        area == Area.Admin ? Role.Owner : Role.Editor;

    public static bool CanRead(IReadOnlySet<Role> effective, Area area) =>
        RoleRules.Satisfies(effective, ReadRole(area));

    public static bool CanEdit(IReadOnlySet<Role> effective, Area area) =>
        RoleRules.Satisfies(effective, EditRole(area));
}
