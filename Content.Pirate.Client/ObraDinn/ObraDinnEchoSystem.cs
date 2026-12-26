// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.DamageState;
using Content.Client.Humanoid;
using Content.Goobstation.Shared.ObraDinn;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Client.ObraDinn;

public sealed class ObraDinnEchoSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SpriteSystem _sprites = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoids = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ObraDinnHologramComponent, ComponentInit>(OnInit);
    }

    private void OnInit(Entity<ObraDinnHologramComponent> ent, ref ComponentInit args)
    {
        // The witness can be outside PVS. Use its prototype's layers before the hologram shader starts.
        if (ent.Comp.SpritePrototype is not { } id ||
            !_prototypes.TryIndex(id, out var proto) ||
            !proto.TryGetComponent(out SpriteComponent? source, Factory) ||
            !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        _sprites.CopySprite((EntityUid.Invalid, source), (ent.Owner, sprite));
        if (TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            _humanoids.UpdateSprite((ent.Owner, humanoid, sprite));

        if (proto.TryGetComponent(out DamageStateVisualsComponent? visuals, Factory))
            EnsureComp<DamageStateVisualsComponent>(ent).States = visuals.States;
    }
}
