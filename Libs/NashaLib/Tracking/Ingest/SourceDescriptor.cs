/*
 * Module Name
 *
 *      SourceDescriptor.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      Where a batch of GPS fixes came from: vessel, source name and kind.
 *
 * Author
 *
 *      Navin Pai
 *
 */

namespace NashaLib.Tracking;

public sealed record SourceDescriptor(
    string VesselId,
    string Source,
    GpsFixSourceKind Kind
);
