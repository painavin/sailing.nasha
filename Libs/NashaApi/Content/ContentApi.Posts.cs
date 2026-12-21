/*
 * Module Name
 *
 *      ContentApi.Posts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 4.1
 *      docs/architecture/content/post-api.md section 4.2
 *      docs/architecture/content/post-api.md section 7
 *      docs/architecture/content/post-api.md section 8.4
 *      docs/architecture/content/posts.md section 5.1.1
 *
 * Abstract
 *
 *      Routes 2 and 3: PUT creates, saves, publishes and unpublishes through
 *      the state table; DELETE removes a post and its photos. The last save
 *      wins. The change function given to the store may run up to three times,
 *      so it has no side effects.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Content;

namespace NashaApi.Apis;

public sealed partial class ContentApi
{
    private static readonly IReadOnlyDictionary<string, string> _noNames =
        new Dictionary<string, string>();

    public async Task<Result<PostWriteResult>> SavePostAsync(
        NashaPrincipal principal,
        SavePostCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            command.VesselId,
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!TryAcquireWrite(principal))
        {
            return Error.RateLimited("Too many saves; try again in a minute.");
        }

        if (command.Request is not { } request)
        {
            return Error.Validation("The request needs a body.");
        }

        if (!PostRules.IsPostId(command.PostId))
        {
            return Error.Validation("postId", "That is not a post id.");
        }

        PostFields fields = new(
            request.Kind,
            request.Body ?? string.Empty,
            request.Audience,
            request.State
        )
        {
            CoverMediaId = request.CoverMediaId,
        };
        Result shape = PostRules.CheckShape(fields);
        if (shape.IsFailure)
        {
            return shape.Error;
        }

        Result idForKind = PostRules.CheckIdForKind(
            command.PostId,
            fields.Kind
        );
        if (idForKind.IsFailure)
        {
            return idForKind.Error;
        }

        PostAudience ceiling = PostRules.CeilingOf(access.Value);
        return request.Create
            ? await CreatePostAsync(
                principal,
                command,
                fields,
                ceiling,
                cancellationToken
            )
            : await UpdatePostAsync(
                principal,
                command,
                fields,
                ceiling,
                cancellationToken
            );
    }

    private async Task<Result<PostWriteResult>> CreatePostAsync(
        NashaPrincipal principal,
        SavePostCommand command,
        PostFields fields,
        PostAudience ceiling,
        CancellationToken cancellationToken
    )
    {
        Result<PostWriteAction> action = PostRules.Transition(
            null,
            fields.State
        );
        if (action.IsFailure)
        {
            return action.Error;
        }

        if (action.Value == PostWriteAction.Publish)
        {
            Result checks = PostRules.CheckPublish(fields, [], ceiling);
            if (checks.IsFailure)
            {
                return checks.Error;
            }
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        Post post = new(
            command.PostId,
            command.VesselId,
            fields.Kind,
            fields.State,
            fields.Body,
            fields.Audience,
            [],
            now,
            actor,
            now,
            actor
        )
        {
            CoverMediaId = fields.CoverMediaId,
        };
        if (action.Value == PostWriteAction.Publish)
        {
            post = post with { PublishedAt = now, PublishedBy = actor };
        }

        Result<Post> created = await store.CreateAsync(post, cancellationToken);
        if (created.IsFailure)
        {
            if (created.Error != PostStoreErrors.AlreadyExists(command.PostId))
            {
                return created.Error;
            }

            return PostRules.IsGuideName(command.PostId)
                ? Error.Busy("That address name is already taken.")
                : Error.Busy("This post already exists; it was saved before.");
        }

        if (action.Value == PostWriteAction.Publish)
        {
            await AppendAuditAsync(
                AuditOf(
                    principal,
                    command.VesselId,
                    AuditActions.PostPublish,
                    command.PostId,
                    $"audience={Describe(fields.Audience)}"
                )
            );
        }

        return new PostWriteResult(
            await ToResponseAsync(
                created.Value,
                ceiling,
                canManage: true,
                _noNames,
                cancellationToken
            ),
            Created: true
        );
    }

    private async Task<Result<PostWriteResult>> UpdatePostAsync(
        NashaPrincipal principal,
        SavePostCommand command,
        PostFields fields,
        PostAudience ceiling,
        CancellationToken cancellationToken
    )
    {
        // Set by each run of the change function; the run that was written is
        // the last one, so these are read only after the store returns.
        PostWriteAction decided = PostWriteAction.Save;
        PostAudience previousAudience = fields.Audience;
        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);

        Result<Post> saved = await store.UpdateAsync(
            command.VesselId,
            command.PostId,
            current =>
            {
                if (IsAboveCeiling(current, ceiling))
                {
                    return PostStoreErrors.NotFound(command.PostId);
                }

                Result<PostWriteAction> action = PostRules.Transition(
                    current.State,
                    fields.State
                );
                if (action.IsFailure)
                {
                    return action.Error;
                }

                if (action.Value == PostWriteAction.Publish)
                {
                    Result checks = PostRules.CheckPublish(
                        fields,
                        current.Media,
                        ceiling
                    );
                    if (checks.IsFailure)
                    {
                        return checks.Error;
                    }
                }

                decided = action.Value;
                previousAudience = current.Audience;
                Post next = current with
                {
                    Kind = fields.Kind,
                    Body = fields.Body,
                    Audience = fields.Audience,
                    CoverMediaId = fields.CoverMediaId,
                    State = fields.State,
                    UpdatedAt = now,
                    UpdatedBy = actor,
                };
                return
                    action.Value == PostWriteAction.Publish
                    && current.PublishedAt is null
                    ? next with
                    {
                        PublishedAt = now,
                        PublishedBy = actor,
                    }
                    : next;
            },
            cancellationToken
        );
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        if (decided == PostWriteAction.Publish)
        {
            string[] changed =
                previousAudience == fields.Audience
                    ? [$"audience={Describe(fields.Audience)}"]
                    :
                    [
                        $"audience={Describe(fields.Audience)}",
                        $"previousAudience={Describe(previousAudience)}",
                    ];
            await AppendAuditAsync(
                AuditOf(
                    principal,
                    command.VesselId,
                    AuditActions.PostPublish,
                    command.PostId,
                    changed
                )
            );
        }
        else if (decided == PostWriteAction.Unpublish)
        {
            await AppendAuditAsync(
                AuditOf(
                    principal,
                    command.VesselId,
                    AuditActions.PostUnpublish,
                    command.PostId,
                    $"audience={Describe(fields.Audience)}"
                )
            );
        }

        return new PostWriteResult(
            await ToResponseAsync(
                saved.Value,
                ceiling,
                canManage: true,
                _noNames,
                cancellationToken
            ),
            Created: false
        );
    }

    public async Task<Result> DeletePostAsync(
        NashaPrincipal principal,
        DeletePostCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            command.VesselId,
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!TryAcquireWrite(principal))
        {
            return Error.RateLimited("Too many saves; try again in a minute.");
        }

        if (!PostRules.IsPostId(command.PostId))
        {
            return Error.Validation("postId", "That is not a post id.");
        }

        Post? post = await store.GetAsync(
            command.VesselId,
            command.PostId,
            cancellationToken
        );
        if (
            post is null
            || IsAboveCeiling(post, PostRules.CeilingOf(access.Value))
        )
        {
            return PostStoreErrors.NotFound(command.PostId);
        }

        if (post.State == PostState.Published)
        {
            return Error.Busy(
                "Unpublish the post first; a published post cannot be deleted."
            );
        }

        Result deleted = await store.DeleteAsync(
            command.VesselId,
            command.PostId,
            cancellationToken
        );
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await AppendAuditAsync(
            AuditOf(
                principal,
                command.VesselId,
                AuditActions.PostDelete,
                command.PostId
            )
        );
        await media.DeletePrefixAsync(
            PostBlobNames.PrefixOf(command.VesselId, command.PostId),
            cancellationToken
        );
        return Result.Success();
    }

    private bool TryAcquireWrite(NashaPrincipal principal) =>
        rateLimiter.TryAcquire(
            _contentWrite,
            principal.User?.Value,
            WritesPerMinute,
            timeProvider.GetUtcNow()
        );
}
