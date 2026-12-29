// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Lockpicking;
using Robust.Client.Graphics;

namespace Content.Client._Pirate.Lockpicking;

public sealed class LockpickingSystem : SharedLockpickingSystem
{
    [Dependency] private readonly IOverlayManager _overlays = default!;

    private LockpickingOverlay _rows = default!;

    public override void Initialize()
    {
        base.Initialize();

        _rows = new LockpickingOverlay();
        _overlays.AddOverlay(_rows);
        SubscribeLocalEvent<LockpickingComponent, ComponentRemove>(OnRemove);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_rows);
        base.Shutdown();
    }

    private void OnRemove(Entity<LockpickingComponent> ent, ref ComponentRemove args)
    {
        _rows.Forget(ent);
    }
}
