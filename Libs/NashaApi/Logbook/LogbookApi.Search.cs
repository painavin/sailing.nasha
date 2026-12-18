/*
 * Module Name
 *
 *      LogbookApi.Search.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      Search over projects, tasks and notes, part of LogbookApi. Matching is
 *      in LogbookSearch.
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
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    // Role first (a Guest learns nothing about the query rules), then the
    // query, then the brake, then one read of the vessel's text.
    public async Task<Result<LogbookSearchResponse>> SearchAsync(
        NashaPrincipal principal,
        SearchLogbookQuery query,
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

        Result<IReadOnlyList<string>> words = LogbookSearch.ParseWords(query.Q);
        if (words.IsFailure)
        {
            return words.Error;
        }

        if (
            !rateLimiter.TryAcquire(
                RateLimitPolicies.LogbookSearch,
                principal.User?.Value,
                SearchesPerMinute,
                timeProvider.GetUtcNow()
            )
        )
        {
            return Error.RateLimited(
                "Too many searches; try again in a minute."
            );
        }

        bool canSeeMoney = AreaRules.CanRead(access.Value, Area.Money);
        LogbookSearchData data = await store.ReadSearchDataAsync(
            query.VesselId,
            cancellationToken
        );
        IReadOnlyList<LogbookSearchHit> matches = LogbookSearch.Match(
            data.ToSearchable(),
            words.Value
        );
        List<LogbookSearchHit> shown =
        [
            .. matches.Take(LogbookSearch.MaxResults),
        ];
        Dictionary<string, Versioned<Project>> projects =
            data.Projects.ToDictionary(
                project => project.Value.Id,
                StringComparer.Ordinal
            );

        // The list's item, built from what the read already holds; a cost is
        // passed on only to a Money reader.
        Dictionary<string, NoteTally> tallies = shown.ToDictionary(
            match => match.ProjectId,
            match =>
            {
                IReadOnlyList<SearchNote> notes = data.Notes.TryGetValue(
                    match.ProjectId,
                    out IReadOnlyList<SearchNote>? found
                )
                    ? found
                    : [];
                return NoteTally.Of(
                    notes.Count,
                    notes.SelectMany(note => note.Attachments),
                    canSeeMoney ? notes.Select(note => note.Cost) : null
                );
            },
            StringComparer.Ordinal
        );
        LogbookPeople people = await PeopleAsync(cancellationToken);
        bool truncated = matches.Count > shown.Count;
        LogSearched(logger, words.Value.Count, matches.Count, truncated);
        return new LogbookSearchResponse(
            [
                .. shown.Select(match => new LogbookSearchResultResponse(
                    ToListItem(
                        projects[match.ProjectId],
                        data.Tasks,
                        tallies,
                        people,
                        canSeeMoney
                    ),
                    match.MatchedIn
                )),
            ],
            matches.Count,
            truncated
        );
    }
}
