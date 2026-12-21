/*
 * Module Name
 *
 *      PostKinds.cs
 *
 * Reference
 *
 *      docs/architecture/content/posts.md section 3
 *
 * Abstract
 *
 *      The kinds of post: a plain list of names with one rule each. No kind has
 *      fields of its own; adding a kind is one entry here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Content;

public static class PostKinds
{
    public const string Blog = "blog";

    public const string Journal = "journal";

    public const string Recipe = "recipe";

    public const string Guide = "guide";

    private static readonly string[] _all = [Blog, Journal, Recipe, Guide];

    public static IReadOnlyCollection<string> All => _all;

    public static bool IsKnown(string? kind) =>
        kind is not null && Array.IndexOf(_all, kind) >= 0;
}
