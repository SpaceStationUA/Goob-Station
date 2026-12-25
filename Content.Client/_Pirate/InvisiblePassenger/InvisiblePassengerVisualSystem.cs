// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from ArcaneSS14/arcane #310.
using Content.Client.Humanoid;
using Content.Shared._Pirate.CustomMarkings;
using Content.Shared._Pirate.InvisiblePassenger;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.InvisiblePassenger;

public sealed class InvisiblePassengerVisualSystem : EntitySystem
{
    [Dependency] private readonly HumanoidAppearanceSystem _appearance = default!;
    [Dependency] private readonly MarkingManager _markings = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private static readonly ProtoId<ShaderPrototype> Shader = "ArcaneInvisibility";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ArcaneInvisibilityComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ArcaneInvisibilityComponent, ComponentShutdown>(OnShutdown);
        // Pirate already raises this when appearance layers change. No per-frame sprite scans.
        SubscribeLocalEvent<ArcaneInvisibilityComponent, HumanoidMarkingsAppliedEvent>(OnRebuilt);
    }

    private void OnStartup(Entity<ArcaneInvisibilityComponent> ent, ref ComponentStartup args) => Apply(ent);

    private void OnRebuilt(Entity<ArcaneInvisibilityComponent> ent, ref HumanoidMarkingsAppliedEvent args)
    {
        if (ent.Comp.LifeStage < ComponentLifeStage.Stopping)
            Apply(ent);
    }

    private void Apply(EntityUid uid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var body) || !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var shader = _prototypes.Index(Shader).Instance();
        foreach (var layer in body.BaseLayers.Keys)
        {
            if (_sprite.LayerMapTryGet((uid, sprite), layer, out var index, false))
                sprite.LayerSetShader(index, shader);
        }

        foreach (var markings in body.MarkingSet.Markings.Values)
        foreach (var marking in markings)
        {
            if (!_markings.TryGetMarking(marking, out var prototype))
                continue;

            foreach (var spec in prototype.Sprites)
            {
                if (spec is SpriteSpecifier.Rsi rsi &&
                    _sprite.LayerMapTryGet((uid, sprite), $"{marking.MarkingId}-{rsi.RsiState}", out var index, false))
                    sprite.LayerSetShader(index, shader);
            }
        }
    }

    private void OnShutdown(Entity<ArcaneInvisibilityComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent) || !TryComp<HumanoidAppearanceComponent>(ent, out var body) ||
            !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        // Restore the original shaders, including gradients on hair and markings.
        _appearance.UpdateSprite((ent.Owner, body, sprite));
    }
}
