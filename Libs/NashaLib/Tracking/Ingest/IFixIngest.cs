/*
 * Module Name
 *
 *      IFixIngest.cs
 *
 * Abstract
 *
 *      The single door every source goes through: validate, skip what is stored, write, keep the raw payload, audit
 *      (decision #84).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;

namespace NashaLib.Tracking;

public interface IFixIngest
{
    // A bad fix or a missing store refuses the whole request; fixes that are merely old, future or repeated are counted, not errors.
    Task<Result<FixIngestResult>> IngestAsync(FixIngestRequest request, CancellationToken cancellationToken);
}
