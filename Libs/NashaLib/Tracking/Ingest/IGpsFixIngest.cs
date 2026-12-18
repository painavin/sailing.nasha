/*
 * Module Name
 *
 *      IGpsFixIngest.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      The single door every source goes through: validate, skip what is
 *      stored, write, keep the raw payload, audit.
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

public interface IGpsFixIngest
{
    // A bad GPS fix or a missing store refuses the whole request; GPS fixes
    // that are merely old, future or repeated are counted, not errors.
    Task<Result<GpsFixIngestResult>> IngestAsync(
        GpsFixIngestRequest request,
        CancellationToken cancellationToken
    );
}
