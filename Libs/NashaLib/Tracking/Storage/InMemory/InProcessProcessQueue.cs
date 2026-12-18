/*
 * Module Name
 *
 *      InProcessProcessQueue.cs
 *
 *      The local queue: NashaWeb has no queue trigger, so messages wait in
 *      memory and LocalProcessWorker (NashaApi) runs the same handler once each
 *      is due. Nothing survives a restart; the next new GPS fix requests again.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace NashaLib.Tracking;

public sealed record DueProcessMessage(string VesselId, DateTimeOffset DueAt);

public sealed class InProcessProcessQueue(TimeProvider timeProvider)
    : IProcessQueue
{
    private readonly Channel<DueProcessMessage> _channel =
        Channel.CreateUnbounded<DueProcessMessage>();

    public ChannelReader<DueProcessMessage> Reader => _channel.Reader;

    public async Task SendAsync(
        string vesselId,
        TimeSpan delay,
        CancellationToken cancellationToken
    ) =>
        await _channel.Writer.WriteAsync(
            new DueProcessMessage(vesselId, timeProvider.GetUtcNow() + delay),
            cancellationToken
        );
}
