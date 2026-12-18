/*
 * Module Name
 *
 *      PostRules.Transition.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 4.1
 *
 * Abstract
 *
 *      The PUT state table: from the stored state (or none) and the wanted
 *      state to what happens. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Common;

namespace NashaLib.Content;

public enum PostWriteAction
{
    // A Draft or Unpublished post saved as it is.
    Save,

    // The checks run, the slug is made the first time; no photo is removed.
    Publish,

    Unpublish,
}

public static partial class PostRules
{
    // `current` is null for a post that does not exist yet (a create).
    public static Result<PostWriteAction> Transition(
        PostState? current,
        PostState wanted
    )
    {
        switch (wanted)
        {
            case PostState.Published:
                return PostWriteAction.Publish;

            case PostState.Unpublished:
                return current switch
                {
                    PostState.Published => PostWriteAction.Unpublish,
                    PostState.Unpublished => PostWriteAction.Save,
                    _ => Error.Validation(
                        "state",
                        current is null
                            ? "A new post is a Draft or Published."
                            : "A post that was never published cannot be unpublished."
                    ),
                };

            default:
                return current == PostState.Published
                    ? Error.Busy(
                        "Unpublish the post first; a published post cannot go back to a draft."
                    )
                    : PostWriteAction.Save;
        }
    }
}
