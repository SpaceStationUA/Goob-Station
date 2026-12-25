// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.EntitySystems;
using Content.Server.Popups;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Atmos.Components;
using Content.Shared.Hands.EntitySystems;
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

/// <summary>
/// Additional Nova Sector programs. Only an avatar can cast them. Death Loop affects normal
/// health transitions, so voluntary exits, explicit death and simulation cleanup still work.
/// </summary>
public sealed class PirateBitrunningSpellSystem : EntitySystem
{
    [Dependency] private readonly FlammableSystem _fire = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedMagicSystem _magic = default!;

    private static readonly EntProtoId Flame = "PirateBitrunningColdFire";
    private static readonly EntProtoId Water = "PirateBitrunningWaterGlass";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, PirateBitrunningSpellEvent>(OnCast);
        SubscribeLocalEvent<PirateBitrunningDeathLoopComponent, UpdateMobStateEvent>(OnState,
            after: [typeof(MobThresholdSystem)]);
        SubscribeLocalEvent<PirateBitrunningColdFireComponent, ThrowDoHitEvent>(OnFireHit);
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
