/*
 * Module Name
 *
 *      GetMoney.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/money on the Functions host; MoneyApi
 *      does the work and the Money-area check.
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

namespace NashaFn.Apis.Http;

public sealed class GetMoney(PrincipalReader reader, MoneyApi moneyApi)
{
    [Function(nameof(GetMoney))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = MoneyRoutes.Money
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await moneyApi.GetAsync(
                principal,
                vesselId,
                new MoneyQuery
                {
                    Area = request.Query[MoneyRoutes.AreaParameter],
                    Period = request.Query[MoneyRoutes.PeriodParameter],
                    Group = request.Query[MoneyRoutes.GroupParameter],
                },
                cancellationToken
            ),
            principal
        );
    }
}
