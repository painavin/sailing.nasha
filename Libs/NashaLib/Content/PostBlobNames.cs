/*
 * Module Name
 *
 *      PostBlobNames.cs
 *
 * Reference
 *
 *      docs/architecture/content/posts.md section 3
 *
 * Abstract
 *
 *      The one place that makes the blob name of a post photo, so the upload
 *      and the API agree: the server chooses it, never the caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Content;

public static class PostBlobNames
{
    // "<vesselId>/posts/<postId>/<mediaId>" in the private media container; the
    // prefix of one post is For(vessel, post).
    public static string For(string vesselId, string postId, string mediaId) =>
        $"{vesselId}/posts/{postId}/{mediaId}";

    public static string PrefixOf(string vesselId, string postId) =>
        $"{vesselId}/posts/{postId}/";
}
