/*
 * Module Name
 *
 *      ContentFunctions.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 1
 *      docs/architecture/content/post-api.md section 8
 *
 * Abstract
 *
 *      The posts routes as Azure Functions (read, save, delete, photo upload
 *      and complete). Thin triggers over ContentApi; the role is checked before
 *      a request body is read, and an anonymous answer is the only one marked
 *      cacheable.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class GetJournal(PrincipalReader reader, ContentApi contentApi)
{
    [Function(nameof(GetJournal))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = ContentRoutes.Journal
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        IQueryCollection query = request.Query;
        JournalQuery journal = new(vesselId)
        {
            Kind = Single(query[ContentRoutes.KindParameter]),
            ExcludeKind = Single(query[ContentRoutes.ExcludeKindParameter]),
            PostId = Single(query[ContentRoutes.PostIdParameter]),
            State = Single(query[ContentRoutes.StateParameter]),
            Cursor = Single(query[ContentRoutes.CursorParameter]),
            Limit = Single(query[ContentRoutes.LimitParameter]),
            CallerAddress = ClientAddress.From(request),
        };
        Result<JournalReadResult> result = await contentApi.ReadJournalAsync(
            principal,
            journal,
            cancellationToken
        );
        if (result.IsFailure)
        {
            return LogbookHttp.Problem(result.Error, principal);
        }

        if (result.Value.Cacheable)
        {
            ContentApi.MarkPublicCache(request.HttpContext.Response);
        }

        return new OkObjectResult(result.Value.Page);
    }

    // A repeated parameter is not one value; it is refused by its value's own
    // check, never merged.
    private static string? Single(
        Microsoft.Extensions.Primitives.StringValues values
    ) =>
        values.Count == 0 ? null
        : values.Count == 1 ? values[0]
        : string.Join(",", values!);
}

public sealed class SavePost(PrincipalReader reader, ContentApi contentApi)
{
    [Function(nameof(SavePost))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = ContentRoutes.Post
        )]
            HttpRequest request,
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result access = contentApi.CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<PostWriteRequest> read =
            await LogbookHttp.ReadBodyAsync<PostWriteRequest>(
                request,
                principal,
                cancellationToken,
                ContentApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        Result<PostWriteResult> result = await contentApi.SavePostAsync(
            principal,
            new SavePostCommand(vesselId, postId, body),
            cancellationToken
        );
        if (result.IsFailure)
        {
            return LogbookHttp.Problem(result.Error, principal);
        }

        return result.Value.Created
            ? new ObjectResult(result.Value.Post)
            {
                StatusCode = StatusCodes.Status201Created,
            }
            : new OkObjectResult(result.Value.Post);
    }
}

public sealed class DeletePost(PrincipalReader reader, ContentApi contentApi)
{
    [Function(nameof(DeletePost))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
            Route = ContentRoutes.Post
        )]
            HttpRequest request,
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await contentApi.DeletePostAsync(
                principal,
                new DeletePostCommand(vesselId, postId),
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class RequestPostPhotoUpload(
    PrincipalReader reader,
    ContentApi contentApi
)
{
    [Function(nameof(RequestPostPhotoUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = ContentRoutes.Media
        )]
            HttpRequest request,
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result access = contentApi.CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<PostMediaUploadRequest> read =
            await LogbookHttp.ReadBodyAsync<PostMediaUploadRequest>(
                request,
                principal,
                cancellationToken,
                ContentApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await contentApi.RequestPhotoUploadAsync(
                principal,
                new PostPhotoUploadCommand(vesselId, postId, body),
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class CompletePostPhotoUpload(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    ContentApi contentApi
)
{
    [Function(nameof(CompletePostPhotoUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = ContentRoutes.MediaComplete
        )]
            HttpRequest request,
        string vesselId,
        string postId,
        string mediaId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await contentApi.CompletePhotoUploadAsync(
                principal,
                new PostPhotoCompleteCommand(vesselId, postId, mediaId),
                cancellationToken
            ),
            principal
        );
    }
}
