// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.FlamingDrinks;
using Content.Shared._Pirate.Service;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Service;

[RegisterComponent]
public sealed partial class GlassToastComponent : Component
{
    public EntityUid? Recipient;
    public EntityUid Glass;
    public TimeSpan Expires;
}

public sealed class GlassToastSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<HandsComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        SubscribeLocalEvent<GlassToastComponent, DidUnequipHandEvent>(OnUnequip);
        SubscribeLocalEvent<GlassToastComponent, PlayerDetachedEvent>(OnDetached);
    }

    private void OnUnequip(Entity<GlassToastComponent> ent, ref DidUnequipHandEvent args)
    {
        if (ent.Comp.Glass == args.Unequipped)
            ent.Comp.Recipient = null;
    }

    private void OnDetached(Entity<GlassToastComponent> ent, ref PlayerDetachedEvent args)
    {
        RemComp<GlassToastComponent>(ent);
    }

    private void OnVerbs(Entity<HandsComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        var target = ent.Owner;
        if (!args.CanInteract || !args.CanAccess || user == target ||
            args.Using is not { } glass || !HasComp<ADTFlamingDrinkComponent>(glass) ||
            _hands.GetActiveItem(target) is not { } other || !HasComp<ADTFlamingDrinkComponent>(other) ||
            !HasComp<ActorComponent>(user) || !HasComp<ActorComponent>(target))
            return;

        var accept = IsPending(target, user, other);
        if (!accept && OnCooldown(user))
            return;

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString(accept ? "pirate-glass-toast-accept" : "pirate-glass-toast-offer"),
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/drink.svg.192dpi.png")),
            Act = () => Toast(user, target, glass, other, accept),
        });
    }

    private bool IsPending(EntityUid from, EntityUid to, EntityUid glass) =>
        TryComp<GlassToastComponent>(from, out var offer) && offer.Recipient == to &&
        offer.Glass == glass && _timing.CurTime < offer.Expires;

    private bool OnCooldown(EntityUid user) =>
        TryComp<GlassToastComponent>(user, out var offer) && _timing.CurTime < offer.Expires;

    private bool CanRaise(EntityUid user, EntityUid target, EntityUid glass) =>
        HasComp<ActorComponent>(user) && HasComp<ADTFlamingDrinkComponent>(glass) &&
        _hands.GetActiveItem(user) == glass && _blocker.CanInteract(user, target) &&
        _blocker.CanUseHeldEntity(user, glass);

    private void Toast(EntityUid user, EntityUid target, EntityUid glass, EntityUid other, bool accept)
    {
        if (!CanRaise(user, target, glass) || !CanRaise(target, user, other) ||
            !_interaction.InRangeAndAccessible(user, target) ||
            accept != IsPending(target, user, other))
            return;

        if (accept)
        {
            SetCooldown(user);
            SetCooldown(target);
            _popup.PopupEntity(Loc.GetString("pirate-glass-toast-clink", ("user", user), ("target", target)), user);
        }
        else
        {
            if (OnCooldown(user))
                return;

            var offer = EnsureComp<GlassToastComponent>(user);
            offer.Recipient = target;
            offer.Glass = glass;
            offer.Expires = _timing.CurTime + TimeSpan.FromSeconds(10);
            _popup.PopupEntity(Loc.GetString("pirate-glass-toast-raised", ("user", user)), user);
            _popup.PopupEntity(Loc.GetString("pirate-glass-toast-invite", ("user", user)), user, target, PopupType.Medium);
        }

        RaiseNetworkEvent(new GlassToastEvent(GetNetEntity(user), GetNetEntity(target),
            GetNetEntity(glass), accept ? GetNetEntity(other) : null), Filter.Pvs(user));
    }

    private void SetCooldown(EntityUid user)
    {
        var offer = EnsureComp<GlassToastComponent>(user);
        offer.Recipient = null;
        offer.Expires = _timing.CurTime + TimeSpan.FromSeconds(2);
    }
}
