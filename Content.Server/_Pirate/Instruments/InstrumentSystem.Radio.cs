// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections;
using Content.Shared._Pirate.StationRadio;
using Content.Shared.Instruments;
using Robust.Shared.Audio.Midi;

namespace Content.Server.Instruments;

[ByRefEvent]
public record struct InstrumentRadioBatch(EntityUid Musician, int Count, bool Accepted = false);

public sealed partial class InstrumentSystem
{
    // Keep the mask on the existing packet, so a channel change need not resync every receiver.
    internal void AnnotateRadioBatch(Entity<InstrumentComponent> source, EntityUid? musician, InstrumentMidiEventEvent msg)
    {
        msg.RadioMutedChannels = null;
        if (musician is not { } user)
            return;

        var relay = new InstrumentRadioBatch(user, msg.MidiEvent.Length);
        RaiseLocalEvent(source.Owner, ref relay);
        if (relay.Accepted)
            msg.RadioMutedChannels = GetChannelMask(source.Comp.FilteredChannels);
    }

    internal static ushort GetChannelMask(BitArray filtered)
    {
        var mask = 0;
        for (var channel = 0; channel < RobustMidiEvent.MaxChannels; channel++)
        {
            if (filtered[channel])
                mask |= 1 << channel;
        }
        return (ushort) mask;
    }

    public StationRadioLiveTrack GetRadioTrack(Entity<InstrumentComponent> source) =>
        new(GetNetEntity(source.Owner), source.Comp.InstrumentProgram, source.Comp.InstrumentBank,
            source.Comp.AllowPercussion, source.Comp.AllowProgramChange);
}
