/*
 * Module Name
 *
 *      TestAlarmFunctions.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      POST and GET /api/alerts/test on the Functions host, plus the
 *      once-a-minute timer that keeps a running test alarm moving when no page
 *      is open. Owner only: the role is checked before the body is read.
 *      TestAlarmApi does the work.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;

namespace NashaFn.Apis.Http;

public sealed class SendTestAlarm(
    PrincipalReader reader,
    TestAlarmApi testAlarmApi
)
{
    [Function(nameof(SendTestAlarm))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = TestAlarmRoutes.Test
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = testAlarmApi.CheckAccess(principal);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<StartTestAlarmRequest> read =
            await LogbookHttp.ReadBodyAsync<StartTestAlarmRequest>(
                request,
                principal,
                cancellationToken,
                TestAlarmRoutes.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await testAlarmApi.StartAsync(principal, body, cancellationToken),
            principal
        );
    }
}

public sealed class GetTestAlarm(
    PrincipalReader reader,
    TestAlarmApi testAlarmApi
)
{
    [Function(nameof(GetTestAlarm))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = TestAlarmRoutes.Test
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await testAlarmApi.GetAsync(principal, cancellationToken),
            principal
        );
    }
}

// Timers run only here (NashaWeb has none): a test alarm still ends, is
// cancelled and is audited with no page open.
public sealed class TestAlarmTimer(TestAlarmService service)
{
    [Function(nameof(TestAlarmTimer))]
    public async Task Run(
        [TimerTrigger("0 * * * * *")] TimerInfo timer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(timer);

        Result advanced = await service.AdvanceAsync(cancellationToken);
        if (advanced.IsFailure)
        {
            // Fails the run, so Application Insights shows it: a test alarm
            // that cannot be followed is not a quiet matter.
            throw new InvalidOperationException(
                $"The test alarm could not be advanced: {advanced.Error.Message}"
            );
        }
    }
}
