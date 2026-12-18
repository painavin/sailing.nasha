/*
 * Module Name
 *
 *      PostStoreErrors.cs
 *
 * Reference
 *
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      The errors every IPostStore returns, so every store answers alike.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Common;

namespace NashaLib.Content;

public static class PostStoreErrors
{
    public static Error NotFound(string postId) =>
        Error.NotFound($"Post {postId} was not found.");

    // Several writes landed at once and the retries ran out; the API answers
    // 409 and the editor tries again.
    public static Error Busy() =>
        Error.Busy("Someone else is saving this post right now. Try again.");

    // A create over an existing id. The API answers 409.
    public static Error AlreadyExists(string postId) =>
        Error.Validation($"Post {postId} already exists.");
}
