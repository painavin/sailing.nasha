/*
 * Module Name
 *
 *      ContentApi.Journal.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 4.3
 *      docs/architecture/content/post-api.md section 3
 *      docs/architecture/content/posts.md section 5.2
 *
 * Abstract
 *
 *      Route 1, the read: one page of complete posts for any caller, cut to the
 *      audience ceiling of the caller's roles. A post above the ceiling is left
 *      out of a list and is a 404 when asked for by itself.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Content;

namespace NashaApi.Apis;

public sealed partial class ContentApi
{
    public const int DefaultLimit = 10;

    public const int MaxLimit = 20;

    public const int MaxCursorLength = 512;

    private static readonly IReadOnlyCollection<PostState> _allStates =
    [
        PostState.Draft,
        PostState.Published,
        PostState.Unpublished,
    ];

    // Vessel and role first, then the Editor-only state parameter, then the
    // brake, then the values.
    public async Task<Result<JournalReadResult>> ReadJournalAsync(
        NashaPrincipal principal,
        JournalQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            query.VesselId,
            edit: false
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        PostAudience ceiling = PostRules.CeilingOf(access.Value);
        bool canManage = PostRules.CanManage(access.Value);
        if (query.State is not null)
        {
            Result editor = roleGuard.RequireRole(principal, Role.Editor);
            if (editor.IsFailure)
            {
                return editor.Error;
            }
        }

        bool anonymous = !principal.IsAuthenticated;
        if (
            anonymous
            && !rateLimiter.TryAcquire(
                _publicJournal,
                query.CallerAddress,
                site.CurrentValue.PublicRateLimitPerMinute,
                timeProvider.GetUtcNow()
            )
        )
        {
            return Error.RateLimited(
                "Too many requests; try again in a minute."
            );
        }

        Result<ReadFilter> filter = ParseFilter(query);
        if (filter.IsFailure)
        {
            return filter.Error;
        }

        PostQuery request = new(query.VesselId, ceiling)
        {
            States = filter.Value.States ?? [PostState.Published],
            Kind = query.Kind,
            ExcludeKind = query.ExcludeKind,
            PostId = query.PostId,
            After = query.Cursor,
            Limit = filter.Value.Limit,
        };
        PostPage page;
        try
        {
            page = await store.ListAsync(request, cancellationToken);
        }
        catch (FormatException)
        {
            return Error.Validation(
                CursorField,
                "That page cursor is not valid; start again from the first page."
            );
        }

        // The store is trusted to filter, and still a post it should not have
        // returned is never sent.
        List<Post> visible =
        [
            .. page.Items.Where(post =>
                IsVisible(post, ceiling, canManage, filter.Value, query)
            ),
        ];
        if (query.PostId is not null && visible.Count == 0)
        {
            return Error.NotFound("The post was not found.");
        }

        IReadOnlyDictionary<string, string> names =
            visible.Count == 0
                ? new Dictionary<string, string>()
                : await AuthorNamesAsync(cancellationToken);
        List<PostResponse> posts = [];
        foreach (Post post in visible)
        {
            posts.Add(
                await ToResponseAsync(
                    post,
                    ceiling,
                    canManage,
                    names,
                    cancellationToken
                )
            );
        }

        return new JournalReadResult(
            new PostPageResponse(posts, page.NextCursor),
            Cacheable: anonymous
        );
    }

    private const string CursorField = ContentRoutes.CursorParameter;

    private sealed record ReadFilter(
        IReadOnlyCollection<PostState>? States,
        int Limit
    );

    private static bool IsVisible(
        Post post,
        PostAudience ceiling,
        bool canManage,
        ReadFilter filter,
        JournalQuery query
    )
    {
        bool readable =
            post.State == PostState.Published
                ? post.Audience <= ceiling
                : canManage;
        return readable
            && (query.PostId is null || post.PostId == query.PostId)
            && (query.Kind is null || post.Kind == query.Kind)
            && (query.ExcludeKind is null || post.Kind != query.ExcludeKind)
            && (filter.States is null || filter.States.Contains(post.State));
    }

    // States is null when nothing narrows it: a plain read is Published only
    // (the query's default), a read by id is any state.
    private static Result<ReadFilter> ParseFilter(JournalQuery query)
    {
        if (query.Kind is not null && !PostKinds.IsKnown(query.Kind))
        {
            return Error.Validation(
                ContentRoutes.KindParameter,
                "Choose blog, journal, recipe or guide."
            );
        }

        if (
            query.ExcludeKind is not null
            && !PostKinds.IsKnown(query.ExcludeKind)
        )
        {
            return Error.Validation(
                ContentRoutes.ExcludeKindParameter,
                "Choose blog, journal, recipe or guide."
            );
        }

        if (query.PostId is not null && !PostRules.IsPostId(query.PostId))
        {
            return Error.Validation(
                ContentRoutes.PostIdParameter,
                "That is not a post id."
            );
        }

        IReadOnlyCollection<PostState>? states = null;
        if (query.State is not null)
        {
            states = query.State.ToLowerInvariant() switch
            {
                "all" => _allStates,
                "draft" => [PostState.Draft],
                "published" => [PostState.Published],
                "unpublished" => [PostState.Unpublished],
                _ => null,
            };
            if (states is null)
            {
                return Error.Validation(
                    ContentRoutes.StateParameter,
                    "The state must be Draft, Published, Unpublished or All."
                );
            }
        }
        else if (query.PostId is null)
        {
            states = [PostState.Published];
        }

        int limit = DefaultLimit;
        if (
            query.Limit is not null
            && (
                !int.TryParse(
                    query.Limit,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out limit
                )
                || limit < 1
                || limit > MaxLimit
            )
        )
        {
            return Error.Validation(
                ContentRoutes.LimitParameter,
                $"The limit must be a whole number from 1 to {MaxLimit}."
            );
        }

        if (query.Cursor is { Length: > MaxCursorLength })
        {
            return Error.Validation(
                ContentRoutes.CursorParameter,
                "That page cursor is not valid; start again from the first page."
            );
        }

        return new ReadFilter(states, limit);
    }
}
