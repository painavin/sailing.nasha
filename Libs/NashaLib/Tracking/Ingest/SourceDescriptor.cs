/*
 * Module Name
 *
 *      SourceDescriptor.cs
 *
 * Abstract
 *
 *      Where a batch of fixes came from: vessel, source name and kind (decision #84).
 *
 * Author
 *
 *      Navin Pai
 *
 */

namespace NashaLib.Tracking;

public sealed record SourceDescriptor(string VesselId, string Source, FixSourceKind Kind);
