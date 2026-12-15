/*
 * Module Name
 *
 *      LogbookApiFacts.cs
 *
 * Abstract
 *
 *      What LogbookApi does beyond the role matrix: money redaction everywhere it could leak (docs/architecture/common/security.md section 1),
 *      ETags and 412, server-set ids and stamps, the audit entry on every write (docs/architecture/common/security.md section 1) and a failed append as a 500,
 *      validation as 400, notes as a dated log (docs/architecture/logbook/logbook.md section 5), the dashboard panels (docs/architecture/logbook/logbook.md section 8) and concurrent edits.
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


using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);
}
