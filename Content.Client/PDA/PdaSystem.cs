// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Spy;
using Content.Shared.PDA;

namespace Content.Client.PDA;

public sealed class PdaSystem : SharedPdaSystem
{
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SpyUplinkComponent, AfterAutoHandleStateEvent>(OnSpyUplinkState); // Pirate
    }

    private void OnSpyUplinkState(Entity<SpyUplinkComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (_ui.TryGetOpenUi(ent.Owner, PdaUiKey.Key, out var bui))
            bui.Update();
    }
}