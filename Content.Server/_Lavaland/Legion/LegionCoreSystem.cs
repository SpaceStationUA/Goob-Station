// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Lavaland.Legion;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Lavaland.Legion;

public sealed class LegionCoreSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StabilizableCoreComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CoreStabilizerComponent, AfterInteractEvent>(OnStabilizerInteract);
    }

    private void OnMapInit(Entity<StabilizableCoreComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.DecayAt = _timing.CurTime + ent.Comp.DecayTime;
        Dirty(ent);
    }

    private void OnStabilizerInteract(Entity<CoreStabilizerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        if (!TryComp<StabilizableCoreComponent>(target, out var core))
            return;

        args.Handled = true;

        if (ent.Comp.Used)
        {
            _popup.PopupEntity(Loc.GetString("core-stabilizer-popup-used"), ent, args.User);
            return;
        }

        if (core.Stabilized)
        {
            _popup.PopupEntity(Loc.GetString("core-stabilizer-popup-already", ("core", target)), target, args.User);
            return;
        }

        core.Stabilized = true;
        Dirty(target, core);

        ent.Comp.Used = true;
        Dirty(ent);
        _appearance.SetData(ent, CoreStabilizerVisuals.Used, true);

        _audio.PlayPvs(ent.Comp.UseSound, target);
        _popup.PopupEntity(Loc.GetString("core-stabilizer-popup-success", ("core", target)), target, args.User);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<StabilizableCoreComponent>();
        while (query.MoveNext(out var uid, out var core))
        {
            if (core.Stabilized || now < core.DecayAt)
                continue;

            Decay((uid, core));
        }
    }

    private void Decay(Entity<StabilizableCoreComponent> ent)
    {
        var coords = _transform.GetMapCoordinates(ent);
        var name = Name(ent);

        var inert = Spawn(ent.Comp.InertProto, coords);
        if (ent.Comp.DecayEffect is { } effect)
            Spawn(effect, coords);

        _popup.PopupEntity(Loc.GetString("legion-core-popup-decayed", ("core", name)), inert, PopupType.Medium);
        QueueDel(ent);
    }
}
