// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.EntitySystems;
using Content.Server.Popups;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Timing;
using Content.Shared.Magic;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Throwing;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningDeathLoopComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningColdFireComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningAdrenalineComponent : Component
{
    public TimeSpan Comedown;
}

/// <summary>
/// Additional Nova Sector programs. Only an avatar can cast them. Death Loop affects normal
/// health transitions, so voluntary exits, explicit death and simulation cleanup still work.
/// </summary>
public sealed class PirateBitrunningSpellSystem : EntitySystem
{
    [Dependency] private readonly SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly FlammableSystem _fire = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedMagicSystem _magic = default!;

    private TimeSpan _nextComedown = TimeSpan.MaxValue;
    private static readonly ProtoId<ReagentPrototype> Stimulants = "Stimulants";
    private static readonly ProtoId<ReagentPrototype> Epinephrine = "Epinephrine";
    private static readonly ProtoId<ReagentPrototype> Tiring = "TiringSolution";
    private static readonly EntProtoId Flame = "PirateBitrunningColdFire";
    private static readonly EntProtoId Water = "PirateBitrunningWaterGlass";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, PirateBitrunningSpellEvent>(OnCast);
        SubscribeLocalEvent<PirateBitrunningAdrenalineComponent, EntityUnpausedEvent>(OnUnpaused);
        SubscribeLocalEvent<PirateBitrunningDeathLoopComponent, UpdateMobStateEvent>(OnState,
            after: [typeof(MobThresholdSystem)]);
        SubscribeLocalEvent<PirateBitrunningColdFireComponent, ThrowDoHitEvent>(OnFireHit);
    }

    private void OnUnpaused(Entity<PirateBitrunningAdrenalineComponent> ent, ref EntityUnpausedEvent args)
    {
        // A polymorph temporarily moves the original body to a paused map.
        if (ent.Comp.Comedown < _nextComedown)
            _nextComedown = ent.Comp.Comedown;
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextComedown)
            return;

        _nextComedown = TimeSpan.MaxValue;
        var query = EntityQueryEnumerator<PirateBitrunningAdrenalineComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Comedown > _timing.CurTime)
            {
                if (effect.Comedown < _nextComedown)
                    _nextComedown = effect.Comedown;
                continue;
            }

            RemCompDeferred<PirateBitrunningAdrenalineComponent>(uid);
            _bloodstream.TryAddToBloodstream(uid, new Solution(Tiring, 7));
            _popup.PopupEntity(Loc.GetString("MutationAdrenalineRush-comedown-popup"), uid, uid);
        }
    }

    private void OnCast(Entity<PirateBitrunningAvatarComponent> ent, ref PirateBitrunningSpellEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !_magic.PassesSpellPrerequisites(args.Action, ent))
            return;

        switch (args.Spell)
        {
            case PirateBitrunningSpell.ProduceFlame:
            case PirateBitrunningSpell.ProduceWater:
                var fire = args.Spell == PirateBitrunningSpell.ProduceFlame;
                var item = SpawnAttachedTo(fire ? Flame : Water, Transform(ent).Coordinates);
                if (!_hands.TryPickupAnyHand(ent, item) && fire)
                {
                    QueueDel(item);
                    return;
                }

                args.Handled = true;
                break;
            case PirateBitrunningSpell.Adrenaline:
                // The virtual program has no genetics mutation to track its delayed side effect.
                if (HasComp<PirateBitrunningAdrenalineComponent>(ent) ||
                    !_bloodstream.TryAddToBloodstream(ent.Owner, new Solution(Stimulants, 5)))
                    return;

                _bloodstream.TryAddToBloodstream(ent.Owner, new Solution(Epinephrine, 5));
                var due = _timing.CurTime + TimeSpan.FromSeconds(25);
                EnsureComp<PirateBitrunningAdrenalineComponent>(ent).Comedown = due;
                if (due < _nextComedown)
                    _nextComedown = due;
                _popup.PopupEntity(Loc.GetString("MutationAdrenalineRush-inject-popup"), ent, ent);
                args.Handled = true;
                break;
            case PirateBitrunningSpell.DeathLoop:
                EnsureComp<PirateBitrunningDeathLoopComponent>(ent);
                _popup.PopupEntity(Loc.GetString("pirate-bitrunning-death-loop"), ent, ent);
                args.Handled = true;
                break;
        }
    }

    private void OnState(Entity<PirateBitrunningDeathLoopComponent> ent, ref UpdateMobStateEvent args)
    {
        if (args.State == MobState.Dead && HasComp<PirateBitrunningAvatarComponent>(ent))
            args.State = MobState.Critical;
    }

    private void OnFireHit(Entity<PirateBitrunningColdFireComponent> ent, ref ThrowDoHitEvent args)
    {
        if (Transform(ent).GridUid is not { } grid || Transform(args.Target).GridUid != grid)
            return;

        if (TryComp<FlammableComponent>(args.Target, out var flammable))
            _fire.AdjustFireStacks(args.Target, 2, flammable, ignite: true);

        QueueDel(ent);
    }
}
