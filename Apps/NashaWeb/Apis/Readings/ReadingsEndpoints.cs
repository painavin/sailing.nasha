/*
 * Module Name
 *
 *      ReadingsEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 5
 *
 * Abstract
 *
 *      Maps the readings routes onto ReadingsApi. Mapping only: the role is
 *      checked before a body is read, and the body read is bounded.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class ReadingsEndpoints
{
    public static RouteGroupBuilder MapReadingsApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder readings = api.MapGroup(string.Empty)
            .WithTags("Readings")
            .WithMetadata(
                new RequestSizeLimitAttribute(ReadingsApi.MaxRequestBytes)
            );

        // Every value is text so a bad one can't be refused before the role
        // is known; the answer follows the caller's role.
        readings
            .MapGet(
                ReadingsRoutes.Readings,
                async (
                    [FromQuery(Name = ReadingsRoutes.SeriesParameter)]
                        string? series,
                    [FromQuery(Name = ReadingsRoutes.FromParameter)]
                        string? from,
                    [FromQuery(Name = ReadingsRoutes.ToParameter)] string? to,
                    [FromQuery(Name = ReadingsRoutes.CursorParameter)]
                        string? cursor,
                    [FromQuery(Name = ReadingsRoutes.LimitParameter)]
                        string? limit,
                    HttpContext http,
                    PrincipalReader reader,
                    ReadingsApi readingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<ReadingsReadResult> result =
                        await readingsApi.GetAsync(
                            principal,
                            new ReadingsGetQuery(
                                series,
                                from,
                                to,
                                cursor,
                                limit,
                                ClientAddress.From(http.Request)
                            ),
                            cancellationToken
                        );
                    if (result.IsFailure)
                    {
                        return Problem(result.Error, principal);
                    }

                    ReadingsApi.MarkCache(
                        http.Response,
                        result.Value.Cacheable
                    );
                    return Results.Ok(result.Value.Body);
                }
            )
            .WithName("GetReadings")
            .Produces<ReadingsResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        readings
            .MapPut(
                ReadingsRoutes.Series,
                async (
                    string vesselId,
                    string seriesId,
                    HttpContext http,
                    PrincipalReader reader,
                    ReadingsApi readingsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    BodyOrProblem<SeriesRequest> body =
                        await ReadBodyAsync<SeriesRequest>(
                            http,
                            principal,
                            readingsApi.CheckAccess(
                                principal,
                                vesselId,
                                ReadingsAction.ManageSeries
                            ),
                            json,
                            cancellationToken
                        );
                    if (body.Problem is not null)
                    {
                        return body.Problem;
                    }

                    Result<SeriesWriteResult> result =
                        await readingsApi.SaveSeriesAsync(
                            principal,
                            new SaveSeriesCommand(
                                vesselId,
                                seriesId,
                                body.Body
                            ),
                            cancellationToken
                        );
                    if (result.IsFailure)
                    {
                        return Problem(result.Error, principal);
                    }

                    return result.Value.Created
                        ? Results.Json(
                            result.Value.Series,
                            statusCode: StatusCodes.Status201Created
                        )
                        : Results.Ok(result.Value.Series);
                }
            )
            .WithName("SaveReadingSeries")
            .Accepts<SeriesRequest>("application/json")
            .Produces<SeriesResponse>()
            .Produces<SeriesResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        readings
            .MapDelete(
                ReadingsRoutes.Series,
                async (
                    string vesselId,
                    string seriesId,
                    HttpContext http,
                    PrincipalReader reader,
                    ReadingsApi readingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result result = await readingsApi.DeleteSeriesAsync(
                        principal,
                        vesselId,
                        seriesId,
                        cancellationToken
                    );
                    return result.IsSuccess
                        ? Results.NoContent()
                        : Problem(result.Error, principal);
                }
            )
            .WithName("DeleteReadingSeries")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        readings
            .MapPost(
                ReadingsRoutes.SeriesReadings,
                async (
                    string vesselId,
                    string seriesId,
                    HttpContext http,
                    PrincipalReader reader,
                    ReadingsApi readingsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    BodyOrProblem<AddReadingRequest> body =
                        await ReadBodyAsync<AddReadingRequest>(
                            http,
                            principal,
                            readingsApi.CheckAccess(
                                principal,
                                vesselId,
                                ReadingsAction.AddReading
                            ),
                            json,
                            cancellationToken
                        );
                    if (body.Problem is not null)
                    {
                        return body.Problem;
                    }

                    Result<SeriesResponse> result =
                        await readingsApi.AddReadingAsync(
                            principal,
                            new AddReadingCommand(
                                vesselId,
                                seriesId,
                                body.Body
                            ),
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? Results.Ok(result.Value)
                        : Problem(result.Error, principal);
                }
            )
            .WithName("AddReading")
            .Accepts<AddReadingRequest>("application/json")
            .Produces<SeriesResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        readings
            .MapPut(
                ReadingsRoutes.SeriesLatest,
                async (
                    string vesselId,
                    string seriesId,
                    HttpContext http,
                    PrincipalReader reader,
                    ReadingsApi readingsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    BodyOrProblem<CorrectLatestRequest> body =
                        await ReadBodyAsync<CorrectLatestRequest>(
                            http,
                            principal,
                            readingsApi.CheckAccess(
                                principal,
                                vesselId,
                                ReadingsAction.CorrectLatest
                            ),
                            json,
                            cancellationToken
                        );
                    if (body.Problem is not null)
                    {
                        return body.Problem;
                    }

                    Result<SeriesResponse> result =
                        await readingsApi.CorrectLatestAsync(
                            principal,
                            new CorrectLatestCommand(
                                vesselId,
                                seriesId,
                                body.Body
                            ),
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? Results.Ok(result.Value)
                        : Problem(result.Error, principal);
                }
            )
            .WithName("CorrectLatestReading")
            .Accepts<CorrectLatestRequest>("application/json")
            .Produces<SeriesResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private sealed record BodyOrProblem<T>(T? Body, IResult? Problem)
        where T : class;

    // The role first, so a refused caller's body is never read.
    private static async Task<BodyOrProblem<T>> ReadBodyAsync<T>(
        HttpContext http,
        NashaPrincipal principal,
        Result access,
        IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
        CancellationToken cancellationToken
    )
        where T : class
    {
        if (access.IsFailure)
        {
            return new BodyOrProblem<T>(null, Problem(access.Error, principal));
        }

        BoundedBody<T> read = await BoundedJson.ReadAsync<T>(
            http.Request,
            ReadingsApi.MaxRequestBytes,
            json.Value.SerializerOptions,
            cancellationToken
        );
        return read.Problem switch
        {
            BoundedBodyProblem.None => new BodyOrProblem<T>(read.Body, null),
            BoundedBodyProblem.TooLarge => new BodyOrProblem<T>(
                null,
                Results.Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "Payload Too Large",
                    detail: $"The request body can be at most {ReadingsApi.MaxRequestBytes} bytes."
                )
            ),
            BoundedBodyProblem.NotJson => new BodyOrProblem<T>(
                null,
                Problem(
                    Error.Validation("The request needs a JSON body."),
                    principal
                )
            ),
            _ => new BodyOrProblem<T>(
                null,
                Problem(
                    Error.Validation(
                        "The request body isn't valid for this call."
                    ),
                    principal
                )
            ),
        };
    }

    private static IResult Problem(Error error, NashaPrincipal principal) =>
        Results.Problem(
            ApiProblems.ToProblemDetails(error, principal.IsAuthenticated)
        );
}
