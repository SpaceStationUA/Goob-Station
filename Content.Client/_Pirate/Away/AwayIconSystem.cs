// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Away;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Away;

public sealed partial class AwayIconSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AwayComponent, GetStatusIconsEvent>(OnIcons);
    }

    private void OnIcons(Entity<AwayComponent> ent, ref GetStatusIconsEvent args)
    {
        args.StatusIcons.Add(_prototypes.Index(new ProtoId<SsdIconPrototype>("PirateAwayClock")));
    }
}
