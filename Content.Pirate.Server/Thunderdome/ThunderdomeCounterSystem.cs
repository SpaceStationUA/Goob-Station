// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Trauma-Station 855662c, Weapons/SheathCounterattack.

using Content.Goobstation.Shared.MisandryBox.Thunderdome;
using Content.Shared._Pirate.Weapons.Melee.Events;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.Thunderdome;

[RegisterComponent]
public sealed partial class ThunderdomeCounterSheathComponent : Component;

// Attached only for the synchronous light attack. The engine may accept and then cancel a swing.
[RegisterComponent]
public sealed partial class ThunderdomeRiposteComponent : Component
{
    public EntityUid Fighter;
    public EntityUid Opponent;
}

[RegisterComponent]
public sealed partial class ThunderdomeCounterComponent : Component
{
    public EntityUid Target;
    public EntityUid Sheath;
    public EntityUid Blade;
    public string Hand = string.Empty;
    public TimeSpan WindowEnds;
    public TimeSpan ReadyAt;
}

/// <summary>Only the special arena belt grants the captain's one-second parry.</summary>
public sealed partial class ThunderdomeCounterSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private static readonly SoundSpecifier ReadySound = new SoundPathSpecifier("/Audio/_Goobstation/Effects/Parry/parry.ogg");
    private static readonly SoundSpecifier ParrySound = new SoundPathSpecifier("/Audio/_Goobstation/Heretic/parry.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ThunderdomePlayerComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<ThunderdomeCounterComponent, BeforeHarmfulActionEvent>(OnAttack);
        SubscribeLocalEvent<ThunderdomeRiposteComponent, AfterMeleeHitEvent>(OnRiposte);
    }

    private void OnVerbs(Entity<ThunderdomePlayerComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || Preparation(user, ent.Owner) == null)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("thunderdome-counter"),
            Priority = 10,
            Act = () => TryPrepare(user, ent.Owner),
        });
    }

    private (EntityUid Sheath, EntityUid Blade, string Hand)? Preparation(EntityUid user, EntityUid target)
    {
        return user != target && HasComp<ThunderdomePlayerComponent>(user) &&
               HasComp<ThunderdomePlayerComponent>(target) &&
               (!TryComp<ThunderdomeCounterComponent>(user, out var state) || _timing.CurTime >= state.ReadyAt)
            ? Ready(user, target)
            : null;
    }

    private (EntityUid Sheath, EntityUid Blade, string Hand)? Ready(EntityUid user, EntityUid target)
    {
        if (!_combat.IsInCombatMode(user) || _hands.GetActiveHand(user) is not { } hand ||
            _hands.GetActiveItem(user) != null || !_blocker.CanInteract(user, target) ||
            !_inventory.TryGetSlotEntity(user, "belt", out var belt) ||
            !HasComp<ThunderdomeCounterSheathComponent>(belt) ||
            _slots.GetItemOrNull(belt.Value, "item") is not { } blade ||
            !TryComp<MeleeWeaponComponent>(blade, out var weapon) || weapon.NextAttack > _timing.CurTime ||
            !_interaction.InRangeAndAccessible(user, target))
            return null;

        return (belt.Value, blade, hand);
    }

    public bool TryPrepare(EntityUid user, EntityUid target)
    {
        if (Preparation(user, target) is not { } ready)
            return false;

        var state = EnsureComp<ThunderdomeCounterComponent>(user);
        state.Target = target;
        (state.Sheath, state.Blade, state.Hand) = ready;
        state.WindowEnds = _timing.CurTime + TimeSpan.FromSeconds(1);
        state.ReadyAt = state.WindowEnds + TimeSpan.FromSeconds(10);
        _popup.PopupEntity(Loc.GetString("thunderdome-counter-ready", ("target", Identity.Entity(target, EntityManager))), user, user);
        _popup.PopupEntity(Loc.GetString("thunderdome-counter-warn", ("user", Identity.Entity(user, EntityManager))),
            user, Filter.PvsExcept(user, entityManager: EntityManager), true);
        _audio.PlayPvs(ReadySound, user);
        return true;
    }

    private void OnAttack(Entity<ThunderdomeCounterComponent> ent, ref BeforeHarmfulActionEvent args)
    {
        var state = ent.Comp;
        if (args.Cancelled || args.Type != HarmfulActionType.Harm || args.User != state.Target ||
            _timing.CurTime >= state.WindowEnds || Ready(ent.Owner, args.User) is not { } ready ||
            ready != (state.Sheath, state.Blade, state.Hand) ||
            !TryComp<MeleeWeaponComponent>(state.Blade, out var weapon) ||
            !_melee.InRange(ent.Owner, args.User, weapon.Range, null) ||
            !_slots.TryGetSlot(state.Sheath, "item", out var slot) ||
            !_slots.TryEjectToHands(state.Sheath, slot, ent.Owner, doAfter: false) ||
            _hands.GetActiveItem(ent.Owner) != state.Blade)
            return;

        // Consume before the nested attack so two counters cannot recurse.
        state.WindowEnds = state.ReadyAt = _timing.CurTime;
        args.Cancel();
        // Drawing triggers OnMeleeSelected. Only waive that delay, since Ready checked the previous cooldown.
        weapon.NextAttack = _timing.CurTime;
        DirtyField(state.Blade, weapon, nameof(MeleeWeaponComponent.NextAttack));
        var riposte = EnsureComp<ThunderdomeRiposteComponent>(state.Blade);
        riposte.Fighter = ent.Owner;
        riposte.Opponent = args.User;
        try
        {
            _melee.AttemptLightAttack(ent.Owner, state.Blade, weapon, args.User);
        }
        finally
        {
            RemComp<ThunderdomeRiposteComponent>(state.Blade);
        }
    }

    private void OnRiposte(Entity<ThunderdomeRiposteComponent> ent, ref AfterMeleeHitEvent args)
    {
        if (!args.IsHit || args.User != ent.Comp.Fighter || args.Direction != null ||
            args.HitEntities.Count != 1 || args.HitEntities[0] != ent.Comp.Opponent ||
            args.DealedDamage.GetTotal() <= 0 || !TryComp<MeleeWeaponComponent>(ent.Owner, out var weapon))
            return;

        var bonus = weapon.Damage * 1.5f;
        bonus.ArmorPenetration = 0.5f;
        bonus.WoundSeverityMultipliers = new() { ["Slash"] = 2 };
        _damage.ChangeDamage(ent.Comp.Opponent, bonus, origin: args.User, canMiss: false);
        _audio.PlayPvs(ParrySound, args.User);
    }
}
