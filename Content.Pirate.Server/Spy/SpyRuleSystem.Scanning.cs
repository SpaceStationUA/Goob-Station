// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Pirate.Shared.Spy;
using Content.Server.Ghost.Roles.Components;
using Content.Server._Pirate.Contracts;
using Content.Shared._Goobstation.Wizard.FadingTimedDespawn;
using Content.Shared._Pirate.Spy;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Random;

namespace Content.Pirate.Server.Spy;

/// <summary>Prevent entry between a successful scan and the end of the fade.</summary>
[RegisterComponent]
public sealed partial class SpyStolenComponent : Component;

public sealed partial class SpyRuleSystem
{
    [Dependency] private readonly ContractTargetSystem _contractTargets = default!;
    [Dependency] private readonly ISharedAdminLogManager _admin = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private void OnScanVerb(Entity<SpyUplinkComponent> ent, ref GetVerbsEvent<UtilityVerb> args)
    {
        var user = args.User;
        var target = args.Target;
        if (!ent.Comp.Unlocked || !args.CanInteract || !args.CanAccess || !TryGetSpy(user, out _, out var role) ||
            role.Rule != ent.Comp.Rule || HasComp<ActiveScannerComponent>(ent))
            return;

        args.Verbs.Add(new UtilityVerb
        {
            Text = Loc.GetString("spy-uplink-steal-verb"),
            IconEntity = GetNetEntity(ent.Owner),
            Act = () =>
            {
                if (!TryScan(ent, user, target))
                    _popup.PopupEntity(Loc.GetString("spy-uplink-steal-fail", ("target", target)), user, user);
            },
        });
    }

    private void OnScan(Entity<SpyUplinkComponent> ent, ref BeforeRangedInteractEvent args)
    {
        if (!args.Handled && args.CanReach && args.Target is { } target && TryScan(ent, args.User, target))
        {
            args.Handled = true;
            // A handled BeforeRangedInteract only records contact with the PDA.
            _interaction.DoContactInteraction(args.User, target, ent.Owner, true, args);
        }
    }

    private bool TryScan(Entity<SpyUplinkComponent> ent, EntityUid user, EntityUid target)
    {
        if (!ent.Comp.Unlocked || ent.Comp.Rule is not { } ruleId || !TryComp<SpyRuleComponent>(ruleId, out var rule) ||
            !TryGetSpy(user, out var mind, out var role) || role.Rule != ruleId ||
            HasComp<ActiveScannerComponent>(ent) || !_hands.IsHolding(user, ent.Owner) ||
            !_interaction.InRangeUnobstructed(user, target) || Timing.CurTime >= rule.NextRefresh)
            return false;

        foreach (var (id, bounty) in rule.CurrentBounties)
        {
            var proto = ProtoMan.Index(id);
            if (bounty.Claimed || !CanClaim(proto, mind) || FindTarget(rule, proto, target) is not { } item)
                continue;

            var ev = new SpyStealDoAfterEvent(id, GetNetEntity(ruleId), GetNetEntity(item), rule.Generation);
            if (!_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, proto.TheftTime, ev, ent.Owner, target, ent.Owner)
                {
                    MultiplyDelay = false,
                    NeedHand = true,
                    BreakOnMove = true,
                }))
                return false;

            var scanner = EnsureComp<ActiveScannerComponent>(ent);
            scanner.ScannedObject = target;
            scanner.ScanStartTime = Timing.CurTime;
            scanner.ScanEndTime = scanner.ScanStartTime + proto.TheftTime;
            Dirty(ent.Owner, scanner);
            _audio.PlayPvs(ent.Comp.StealStartSound, ent.Owner);
            return true;
        }

        return false;
    }

    private EntityUid? FindTarget(SpyRuleComponent rule, SpyBountyPrototype proto, EntityUid target)
    {
        if (TerminatingOrDeleted(target) || HasComp<FadingTimedDespawnComponent>(target))
            return null;

        if (proto.Selector is SpyPrototypeBountySelectorEvent any)
            return Prototype(target) is { } entity && any.Protos.Contains(entity.ID) && !_contractTargets.IsOccupied(target) ? target : null;

        if (!rule.Targets.TryGetValue(proto.ID, out var targets))
            return null;

        foreach (var item in targets)
        {
            if (TerminatingOrDeleted(item) || HasComp<FadingTimedDespawnComponent>(item))
                continue;

            if ((item == target || _containers.GetContainingContainers(item).Any(container => container.Owner == target))
                && !_contractTargets.IsOccupied(item))
                return item;
        }

        return null;
    }

    // Prevent passengers from entering the claimed target during the two-second fade.
    private void OnInsertIntoStolen(Entity<SpyStolenComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        args.Cancel();
    }

    private void OnSteal(Entity<SpyUplinkComponent> ent, ref SpyStealDoAfterEvent args)
    {
        RemCompDeferred<ActiveScannerComponent>(ent);

        if (args.Cancelled || args.Handled || !ent.Comp.Unlocked || args.Target is not { } target || ent.Comp.Rule is not { } ruleId ||
            GetNetEntity(ruleId) != args.Rule || !TryComp<SpyRuleComponent>(ruleId, out var rule) ||
            !TryGetSpy(args.User, out var mind, out var role) || role.Rule != ruleId ||
            !_hands.IsHolding(args.User, ent.Owner) || !_interaction.InRangeUnobstructed(args.User, target))
            return;

        var proto = ProtoMan.Index(args.Bounty);
        if (!CanClaim(proto, mind) || FindTarget(rule, proto, target) is not { } item ||
            GetNetEntity(item) != args.StealTarget || !rule.TryClaim(args.Bounty, args.Generation, Timing.CurTime))
        {
            _popup.PopupEntity(Loc.GetString("spy-uplink-steal-fail", ("target", target)), args.User, args.User);
            return;
        }

        args.Handled = true;
        var reward = rule.CurrentBounties[args.Bounty].Reward;
        role.ClaimedBounties++;
        ent.Comp.AvailableRewards.Add(reward);
        UpdateRewards(ent);

        var chance = rule.ChancesToRemoveRewardFromPool[proto.Difficulty];
        if (ProtoMan.TryIndex<SpyRewardPrototype>(reward, out var custom))
            chance = custom.RemoveFromPoolChanceOverride ?? chance;

        if (RobustRandom.Prob(Math.Clamp(chance, 0f, 1f)))
            rule.LootPool[proto.Difficulty].Remove(reward);

        _admin.Add(LogType.EntityDelete, LogImpact.Low, $"{args.User:user} used spy uplink to steal {item}");
        EnsureComp<SpyStolenComponent>(item);
        RemComp<GhostRoleComponent>(item);
        RemComp<GhostTakeoverAvailableComponent>(item);
        var despawn = EnsureComp<FadingTimedDespawnComponent>(item);
        despawn.Lifetime = 0f;
        despawn.FadeOutTime = 2f;
        Dirty(item, despawn);
        _audio.PlayPvs(ent.Comp.StealEndSound, ent.Owner);
        RefreshUplinks(ruleId);
    }
}
