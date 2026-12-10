/*
 * Module Name
 *
 *      LogbookApiFacts.cs
 *
 * Abstract
 *
 *      What LogbookApi does beyond the role matrix: money redaction everywhere it could leak (decision #36),
 *      ETags and 412, server-set ids and stamps, the audit entry on every write (X4) and a failed append as a 500,
 *      validation as 400, notes as a dated log (decision #40), the dashboard panels (P3) and concurrent edits.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using NashaApi.Apis;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);
}
