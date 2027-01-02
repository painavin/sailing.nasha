/*
 * Module Name
 *
 *      MoneyEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/logbook/money-card.md section 4
 *
 * Abstract
 *
 *      The Money card's route in NashaWeb. Thin: read the principal, call
 *      MoneyApi, turn the Result into a typed HTTP result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class MoneyEndpoints
{
    public static RouteGroupBuilder MapMoneyApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder money = api.MapGroup(string.Empty)
            .WithTags("Money")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(
                new RequestSizeLimitAttribute(LogbookApi.MaxRequestBytes)
            );

        money
            .MapGet(
                MoneyRoutes.Money,
                async (
                    string vesselId,
                    [FromQuery(Name = MoneyRoutes.AreaParameter)] string? area,
                    [FromQuery(Name = MoneyRoutes.PeriodParameter)]
                        string? period,
                    [FromQuery(Name = MoneyRoutes.GroupParameter)]
                        string? group,
                    HttpContext http,
                    PrincipalReader reader,
                    MoneyApi moneyApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await moneyApi.GetAsync(
                            principal,
                            vesselId,
                            new MoneyQuery
                            {
                                Area = area,
                                Period = period,
                                Group = group,
                            },
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetMoney");

        return api;
    }

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(
        Result<T> result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    result.Error,
                    principal.IsAuthenticated
                )
            );
}
