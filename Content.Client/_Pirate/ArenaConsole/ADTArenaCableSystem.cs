// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Client.Graphics;

namespace Content.Client._Pirate.ArenaConsole;

public sealed class ADTArenaCableSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    private ADTArenaCableOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new ADTArenaCableOverlay(EntityManager);
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay(_overlay);
    }
}
