// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.StationRadio;

namespace Content.Server.Instruments;

[ByRefEvent]
public record struct InstrumentRadioBatch(EntityUid Musician, int Count, bool Accepted = false);

public sealed partial class InstrumentSystem
{
    public StationRadioLiveTrack GetRadioTrack(Entity<InstrumentComponent> source) =>
        new(GetNetEntity(source.Owner), source.Comp.InstrumentProgram, source.Comp.InstrumentBank,
            source.Comp.AllowPercussion, source.Comp.AllowProgramChange);
}
