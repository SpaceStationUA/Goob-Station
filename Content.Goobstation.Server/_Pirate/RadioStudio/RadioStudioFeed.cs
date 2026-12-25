// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Channels;
using Content.Shared._Pirate.StationRadio;

namespace Content.Goobstation.Server.VoiceChat;

/// <summary>Bounded handoff from one studio socket to the game thread. Never access entities on the socket thread.</summary>
public sealed class RadioStudioFeed(string ticket)
{
    public const int LaneBytes = MsgRadioStudioFrame.Samples * sizeof(short);
    // TCP can deliver several hundred ms at once. Keep the connection, but only queue the latest 200 ms.
    private const int BurstFrames = 32;
    private readonly Channel<byte[]> _audio = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(10)
    {
        SingleWriter = true,
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropOldest,
    });
    private readonly CancellationTokenSource _closed = new();
    private readonly long _issued = Stopwatch.GetTimestamp();
    private int _claimed;
    private long _last;
    private double _budget = BurstFrames;

    internal string Ticket { get; } = ticket;
    internal CancellationToken Stopped => _closed.Token;
    public bool Connected => Volatile.Read(ref _claimed) != 0;
    public bool Ended => _closed.IsCancellationRequested || !Connected && Stopwatch.GetElapsedTime(_issued).TotalSeconds > 60;

    public bool TryClaim() => !Ended && Interlocked.CompareExchange(ref _claimed, 1, 0) == 0;

    // Each packet has one PCM music lane and optionally a microphone lane, both 20 ms.
    public bool Push(ReadOnlySpan<byte> packet)
    {
        if (!Connected || Ended || packet.Length != LaneBytes && packet.Length != 2 * LaneBytes)
            return false;

        var now = Stopwatch.GetTimestamp();
        _budget = Math.Min(BurstFrames, _budget + Stopwatch.GetElapsedTime(_last, now).TotalSeconds * 52);
        _last = now;
        if (_budget < 1)
            return false;
        _budget--;
        return _audio.Writer.TryWrite(packet.ToArray());
    }

    public bool TryRead([NotNullWhen(true)] out byte[]? packet) => _audio.Reader.TryRead(out packet);
    public void Close() => _closed.Cancel();
}
