/*
 * Module Name
 *
 *      SourceDescriptor.cs
 *
 * Abstract
 *
 *      Where a batch of GPS fixes came from: vessel, source name and kind (docs/architecture/tracking/position-data.md section 9).
 *
 * Author
 *
 *      Navin Pai
 *
 */

namespace NashaLib.Tracking;

public sealed record SourceDescriptor(string VesselId, string Source, GpsFixSourceKind Kind);
