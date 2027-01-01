using Content.Shared.Examine;
using Content.Shared.SprayPainter;
using Content.Shared.SprayPainter.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.SprayableWall;

public sealed class SprayableWallSystem : EntitySystem
{
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SprayableWallComponent, EntityPaintedEvent>(OnPainted);
        SubscribeLocalEvent<SprayableWallComponent, ExaminedEvent>(OnExamined);
    }

    private void OnPainted(Entity<SprayableWallComponent> entity, ref EntityPaintedEvent ev)
    {
        if (!_proto.Resolve(ev.Prototype, out var proto))
            return;

        _meta.SetEntityName(entity, proto.Name);
        _meta.SetEntityDescription(entity, proto.Description);
    }

    private void OnExamined(Entity<SprayableWallComponent> entity, ref ExaminedEvent ev)
    {
        if (ev.IsInDetailsRange && HasComp<PaintedComponent>(entity))
            ev.PushText(Loc.GetString("spray-painter-on-examined-detail-painted-message"));
    }
}
