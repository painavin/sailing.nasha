/*
 * Module Name
 *
 *      ReadingsFunctions.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 5
 *
 * Abstract
 *
 *      HTTP triggers for the readings routes: mapping only, as in NashaWeb.
 *      The role is checked before a body is read.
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

public sealed class GetReadings(PrincipalReader reader, ReadingsApi readingsApi)
{
    [Function(nameof(GetReadings))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = ReadingsRoutes.Readings
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<ReadingsReadResult> result = await readingsApi.GetAsync(
            principal,
            new ReadingsGetQuery(
                Single(request, ReadingsRoutes.SeriesParameter),
                Single(request, ReadingsRoutes.FromParameter),
                Single(request, ReadingsRoutes.ToParameter),
                Single(request, ReadingsRoutes.CursorParameter),
                Single(request, ReadingsRoutes.LimitParameter),
                ClientAddress.From(request)
            ),
            cancellationToken
        );
        if (result.IsFailure)
        {
            return LogbookHttp.Problem(result.Error, principal);
        }

        ReadingsApi.MarkCache(
            request.HttpContext.Response,
            result.Value.Cacheable
        );
        return new OkObjectResult(result.Value.Body);
    }

    // A repeated parameter is not one value; the value's own check refuses
    // it.
    private static string? Single(HttpRequest request, string name)
    {
        Microsoft.Extensions.Primitives.StringValues values = request.Query[
            name
        ];
        return values.Count == 0 ? null
            : values.Count == 1 ? values[0]
            : string.Join(",", values!);
    }
}

public sealed class SaveReadingSeries(
    PrincipalReader reader,
    ReadingsApi readingsApi
)
{
    [Function(nameof(SaveReadingSeries))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = ReadingsRoutes.Series
        )]
            HttpRequest request,
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result access = readingsApi.CheckAccess(
            principal,
            vesselId,
            ReadingsAction.ManageSeries
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<SeriesRequest> read =
            await LogbookHttp.ReadBodyAsync<SeriesRequest>(
                request,
                principal,
                cancellationToken,
                ReadingsApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        Result<SeriesWriteResult> result = await readingsApi.SaveSeriesAsync(
            principal,
            new SaveSeriesCommand(vesselId, seriesId, body),
            cancellationToken
        );
        if (result.IsFailure)
        {
            return LogbookHttp.Problem(result.Error, principal);
        }

        return result.Value.Created
            ? new ObjectResult(result.Value.Series)
            {
                StatusCode = StatusCodes.Status201Created,
            }
            : new OkObjectResult(result.Value.Series);
    }
}

public sealed class DeleteReadingSeries(
    PrincipalReader reader,
    ReadingsApi readingsApi
)
{
    [Function(nameof(DeleteReadingSeries))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
            Route = ReadingsRoutes.Series
        )]
            HttpRequest request,
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await readingsApi.DeleteSeriesAsync(
                principal,
                vesselId,
                seriesId,
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class AddReading(PrincipalReader reader, ReadingsApi readingsApi)
{
    [Function(nameof(AddReading))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = ReadingsRoutes.SeriesReadings
        )]
            HttpRequest request,
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result access = readingsApi.CheckAccess(
            principal,
            vesselId,
            ReadingsAction.AddReading
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<AddReadingRequest> read =
            await LogbookHttp.ReadBodyAsync<AddReadingRequest>(
                request,
                principal,
                cancellationToken,
                ReadingsApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await readingsApi.AddReadingAsync(
                principal,
                new AddReadingCommand(vesselId, seriesId, body),
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class CorrectLatestReading(
    PrincipalReader reader,
    ReadingsApi readingsApi
)
{
    [Function(nameof(CorrectLatestReading))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = ReadingsRoutes.SeriesLatest
        )]
            HttpRequest request,
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result access = readingsApi.CheckAccess(
            principal,
            vesselId,
            ReadingsAction.CorrectLatest
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<CorrectLatestRequest> read =
            await LogbookHttp.ReadBodyAsync<CorrectLatestRequest>(
                request,
                principal,
                cancellationToken,
                ReadingsApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await readingsApi.CorrectLatestAsync(
                principal,
                new CorrectLatestCommand(vesselId, seriesId, body),
                cancellationToken
            ),
            principal
        );
    }
}
