/*
 * Module Name
 *
 *      GuidSource.cs
 *
 * Abstract
 *
 *      Seam for new random GUIDs (the sign-in name of a created code-shaped
 *      account), so tests are deterministic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.People;

public interface IGuidSource
{
    Guid NewGuid();
}

internal sealed class GuidSource : IGuidSource
{
    public Guid NewGuid() => Guid.NewGuid();
}
