/*
 * Module Name
 *
 *      ContentApi.Media.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 3
 *      docs/architecture/content/post-media.md section 4
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      Photos on posts: ask for an upload slot (route 4) and complete it after
 *      the browser's upload (route 5). The browser writes straight to blob
 *      storage with a link handed out after the role check; the server names
 *      the blob. Each route is one IPostStore.UpdateAsync change, so a text
 *      save and an upload never undo each other.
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

public sealed record PostPhotoUploadCommand(
    string VesselId,
    string PostId,
    PostMediaUploadRequest? Request
);

public sealed record PostPhotoCompleteCommand(
    string VesselId,
    string PostId,
    string MediaId
);

public sealed partial class ContentApi
{
    // posts.md section 9 owns the value: Pending and Ready photos together.
    private const int MaxPhotosPerPost = 100;

    public async Task<Result<PostMediaUploadResponse>> RequestPhotoUploadAsync(
        NashaPrincipal principal,
        PostPhotoUploadCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result access = AuthorizeMedia(
            principal,
            command.VesselId,
            command.PostId
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is not { } request)
        {
            return Error.Validation("A body is needed.");
        }

        string? fileName = request.FileName?.Trim();
        Dictionary<string, string[]> problems = new(StringComparer.Ordinal);
        AddPhotoProblem(
            problems,
            "fileName",
            MediaFiles.FileNameProblem(fileName)
        );
        AddPhotoProblem(
            problems,
            "contentType",
            MediaFiles.PostMediaTypeProblem(request.ContentType)
        );
        AddPhotoProblem(
            problems,
            "sizeBytes",
            MediaFiles.PostMediaSizeProblem(
                request.ContentType,
                request.SizeBytes,
                mediaOptions.CurrentValue.Limits
            )
        );
        if (problems.Count > 0)
        {
            return Error.Validation(problems);
        }

        PostMedia item = new(
            Guid.CreateVersion7().ToString("N"),
            PostMediaStatus.Pending,
            fileName!,
            request.ContentType.ToLowerInvariant(),
            request.SizeBytes
        );
        Result<Post> added = await store.UpdateAsync(
            command.VesselId,
            command.PostId,
            post => WithPhoto(post, item),
            cancellationToken
        );
        if (added.IsFailure)
        {
            return added.Error;
        }

        MediaGrant grant = await media.GrantUploadAsync(
            PostBlobNames.For(command.VesselId, command.PostId, item.MediaId),
            cancellationToken
        );
        return new PostMediaUploadResponse(
            ToResponse(item, null),
            ToResponse(grant, item)
        );
    }

    // The browser says it has finished: the blob must exist, be the size
    // announced and begin with the right magic number.
    public async Task<
        Result<PostMediaCompleteResponse>
    > CompletePhotoUploadAsync(
        NashaPrincipal principal,
        PostPhotoCompleteCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result access = AuthorizeMedia(
            principal,
            command.VesselId,
            command.PostId,
            command.MediaId
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Post? stored = await store.GetAsync(
            command.VesselId,
            command.PostId,
            cancellationToken
        );
        PostMedia? item = stored?.Media.FirstOrDefault(candidate =>
            candidate.MediaId == command.MediaId
        );
        if (item is null)
        {
            return PhotoNotFound();
        }

        string blobName = PostBlobNames.For(
            command.VesselId,
            command.PostId,
            item.MediaId
        );
        if (item.Status == PostMediaStatus.Ready)
        {
            return await ReadyResponseAsync(item, blobName, cancellationToken);
        }

        MediaBlobInfo? info = await media.GetInfoAsync(
            blobName,
            cancellationToken
        );
        if (info is null)
        {
            return Error.Validation(
                "media",
                "The file hasn't been uploaded yet."
            );
        }

        string? problem = await CheckUploadedAsync(
            blobName,
            item,
            info,
            cancellationToken
        );
        if (problem is not null)
        {
            // The item goes first; the blob only after the post is saved,
            // because a change can run more than once.
            Result<Post> removed = await store.UpdateAsync(
                command.VesselId,
                command.PostId,
                post => WithoutPhoto(post, item.MediaId),
                cancellationToken
            );
            if (removed.IsFailure && removed.Error.Kind != ErrorKind.NotFound)
            {
                return removed.Error;
            }

            await media.DeleteAsync(blobName, cancellationToken);
            return Error.Validation("media", problem);
        }

        Result<Post> ready = await store.UpdateAsync(
            command.VesselId,
            command.PostId,
            post => WithReadyPhoto(post, item.MediaId),
            cancellationToken
        );
        if (ready.IsFailure)
        {
            return ready.Error;
        }

        return await ReadyResponseAsync(
            item with
            {
                Status = PostMediaStatus.Ready,
            },
            blobName,
            cancellationToken
        );
    }

    // Vessel first (unknown is 404; the simulated vessel needs Editor), then
    // the Content area; ids that could not exist are 404.
    private Result AuthorizeMedia(
        NashaPrincipal principal,
        string vesselId,
        params string[] ids
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(
            principal,
            Vessels.ReadRole(vesselId)
        );
        if (vessel.IsFailure)
        {
            return vessel.Error;
        }

        Result<IReadOnlySet<Role>> area = roleGuard.RequireRole(
            principal,
            AreaRules.EditRole(Area.Content)
        );
        if (area.IsFailure)
        {
            return area.Error;
        }

        return ids.All(MediaBlobNames.IsValidPostId)
            ? Result.Success()
            : PhotoNotFound();
    }

    // The change can run up to three times: it only returns the changed post,
    // never touches storage.
    private static Result<Post> WithPhoto(Post post, PostMedia item) =>
        post.Media.Count >= MaxPhotosPerPost
            ? Error.Validation(
                "media",
                $"A post can hold at most {MaxPhotosPerPost} photos."
            )
            : post with
            {
                Media = [.. post.Media, item],
            };

    private static Result<Post> WithoutPhoto(Post post, string mediaId) =>
        post.Media.Any(candidate => candidate.MediaId == mediaId)
            ? post with
            {
                Media =
                [
                    .. post.Media.Where(candidate =>
                        candidate.MediaId != mediaId
                    ),
                ],
            }
            : PhotoNotFound();

    private static Result<Post> WithReadyPhoto(Post post, string mediaId) =>
        post.Media.Any(candidate => candidate.MediaId == mediaId)
            ? post with
            {
                Media =
                [
                    .. post.Media.Select(candidate =>
                        candidate.MediaId == mediaId
                            ? candidate with
                            {
                                Status = PostMediaStatus.Ready,
                            }
                            : candidate
                    ),
                ],
            }
            : PhotoNotFound();

    // Null when the stored file is what was announced.
    private async Task<string?> CheckUploadedAsync(
        string blobName,
        PostMedia item,
        MediaBlobInfo info,
        CancellationToken cancellationToken
    )
    {
        if (info.SizeBytes != item.SizeBytes)
        {
            return "The uploaded file isn't the size it was announced as.";
        }

        byte[] head = await media.ReadHeadAsync(
            blobName,
            MediaFiles.HeadBytes,
            cancellationToken
        );
        return MediaFiles.SignatureMatches(item.ContentType, head)
            ? null
            : "The file isn't a genuine JPEG, WebP or PDF.";
    }

    private async Task<PostMediaCompleteResponse> ReadyResponseAsync(
        PostMedia item,
        string blobName,
        CancellationToken cancellationToken
    )
    {
        MediaGrant read = await media.GrantReadAsync(
            new MediaReadRequest(blobName, item.ContentType, item.FileName),
            cancellationToken
        );
        return new PostMediaCompleteResponse(ToResponse(item, read.Url));
    }

    private static PostMediaResponse ToResponse(PostMedia item, string? url) =>
        new(
            item.MediaId,
            item.Status,
            item.FileName,
            item.ContentType,
            item.SizeBytes,
            url
        )
        {
            Width = item.Width,
            Height = item.Height,
        };

    private UploadGrantResponse ToResponse(MediaGrant grant, PostMedia item) =>
        new(
            grant.Url,
            "PUT",
            grant.ExpiresAt,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["x-ms-blob-type"] = "BlockBlob",
                ["x-ms-blob-content-type"] = item.ContentType,
            },
            media.SupportsBlockUpload,
            mediaOptions.CurrentValue.BlockSizeBytes
        );

    private static Error PhotoNotFound() =>
        Error.NotFound("The photo was not found.");

    private static void AddPhotoProblem(
        Dictionary<string, string[]> errors,
        string field,
        string? message
    )
    {
        if (message is not null)
        {
            errors[field] = [message];
        }
    }
}
