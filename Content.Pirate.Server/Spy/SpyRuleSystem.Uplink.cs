// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Goobstation.Shared.ManifestListings;
using Content.Pirate.Shared.Spy;
using Content.Server.PDA.Ringer;
using Content.Shared._Pirate.Spy;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.PDA;
using Content.Shared.PDA.Ringer;
using Content.Shared.Store;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;

namespace Content.Pirate.Server.Spy;

public sealed partial class SpyRuleSystem
{
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly RingerSystem _ringer = default!;

    private void InitializeUplink()
    {
        SubscribeLocalEvent<PdaComponent, GetVerbsEvent<Verb>>(OnPdaVerbs);
        SubscribeLocalEvent<PdaComponent, SpyMakeUplinkDoAfterEvent>(OnInstall);
        SubscribeLocalEvent<SpyUplinkComponent, ComponentGetStateAttemptEvent>(OnStateAttempt);
        SubscribeLocalEvent<SpyUplinkComponent, PdaShowSpyUplinkMessage>(OnShow);
        SubscribeLocalEvent<SpyUplinkComponent, RingerUplinkCodeAttemptEvent>(OnRingtoneCode);
        SubscribeLocalEvent<SpyUplinkComponent, SpyUplinkRequestMessage>(OnRequest);
        SubscribeLocalEvent<SpyUplinkComponent, SpyRewardSelectedMessage>(OnCollectReward);
        SubscribeLocalEvent<SpyUplinkComponent, ExaminedEvent>(OnExamine);
        // An eligible bounty takes priority over the target machine handling the PDA click.
        SubscribeLocalEvent<SpyUplinkComponent, BeforeRangedInteractEvent>(OnScan);
        SubscribeLocalEvent<SpyUplinkComponent, GetVerbsEvent<UtilityVerb>>(OnScanVerb);
        SubscribeLocalEvent<SpyUplinkComponent, SpyStealDoAfterEvent>(OnSteal);
        SubscribeLocalEvent<SpyStolenComponent, ContainerIsInsertingAttemptEvent>(OnInsertIntoStolen);
    }

    private bool TryGetSpy(EntityUid actor, out EntityUid mind, [NotNullWhen(true)] out SpyRoleComponent? spy)
    {
        spy = null;
        if (!_mind.TryGetMind(actor, out mind, out _) ||
            !_role.MindHasRole<SpyRoleComponent>(mind, out var role) ||
            role.Value.Comp2.Rule is not { } rule || !GameTicker.IsGameRuleActive(rule))
            return false;

        spy = role.Value.Comp2;
        return true;
    }

    private bool CanUse(SpyUplinkComponent uplink, EntityUid actor)
    {
        return uplink.AvailableRewards.Count != 0 ||
               TryGetSpy(actor, out _, out var role) && role.Rule == uplink.Rule;
    }

    private void OnStateAttempt(Entity<SpyUplinkComponent> ent, ref ComponentGetStateAttemptEvent args)
    {
        if (args.Player != null)
            args.Cancelled = args.Player.AttachedEntity is not { } actor || !CanUse(ent.Comp, actor);
    }

    private void OnPdaVerbs(Entity<PdaComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract)
            return;

        if (TryComp<SpyUplinkComponent>(ent, out var uplink))
        {
            if (uplink.Unlocked && CanUse(uplink, user))
            {
                args.Verbs.Add(new Verb
                {
                    Text = Loc.GetString("spy-uplink-pda-button"),
                    Act = () => TryOpenUplink((ent.Owner, uplink), user),
                });
            }
            return;
        }

        if (!HasComp<RingerComponent>(ent) || !TryGetSpy(user, out _, out var role) || !_hands.IsHolding(user, ent.Owner))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("spy-uplink-new"),
            Act = () => _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, role.MakeUplinkTime,
                new SpyMakeUplinkDoAfterEvent(), ent.Owner, used: ent.Owner)
            {
                MultiplyDelay = false,
                BreakOnMove = true,
                NeedHand = true,
            }),
        });
    }

    private void OnInstall(Entity<PdaComponent> ent, ref SpyMakeUplinkDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || !HasComp<RingerComponent>(ent) || HasComp<SpyUplinkComponent>(ent) ||
            !_hands.IsHolding(args.User, ent.Owner) || !TryGetSpy(args.User, out var mind, out var role))
            return;

        args.Handled = true;
        InstallUplink(ent.Owner, mind, role);
        _antag.SendBriefing(args.User, UpdateBriefing(role), null, null);
    }

    private void InstallUplink(EntityUid pda, EntityUid mind, SpyRoleComponent role)
    {
        ReleaseUplink(role);

        var uplink = EnsureComp<SpyUplinkComponent>(pda);
        uplink.RingtoneCode = role.RingtoneCode ??= _ringer.GenerateRingtone();
        uplink.Unlocked = false;
        uplink.OwnerMind = mind;
        uplink.Rule = role.Rule;
        role.OwnedUplink = pda;
        Dirty(pda, uplink);
    }

    /// <returns>Whether unclaimed rewards remain on the uplink.</returns>
    public bool ReleaseUplink(SpyRoleComponent role)
    {
        if (role.OwnedUplink is not { } uid || !TryComp<SpyUplinkComponent>(uid, out var uplink))
            return false;

        // Earned rewards stay on the original device until someone takes them.
        uplink.OwnerMind = null;
        UpdateRewards((uid, uplink));
        return uplink.AvailableRewards.Count > 0;
    }

    private void OnRingtoneCode(Entity<SpyUplinkComponent> ent, ref RingerUplinkCodeAttemptEvent args)
    {
        if (args.Handled || ent.Comp.RingtoneCode is not { } code || !code.SequenceEqual(args.Ringtone))
            return;

        args.Handled = true;
        ent.Comp.Unlocked = !ent.Comp.Unlocked;
        Dirty(ent);
        if (!ent.Comp.Unlocked)
            _ui.CloseUi(ent.Owner, SpyUplinkUiKey.Key);
    }

    private void OnShow(Entity<SpyUplinkComponent> ent, ref PdaShowSpyUplinkMessage args)
    {
        if (PdaUiKey.Key.Equals(args.UiKey) && _ui.IsUiOpen(ent.Owner, PdaUiKey.Key, args.Actor))
            TryOpenUplink(ent, args.Actor);
    }

    private void TryOpenUplink(Entity<SpyUplinkComponent> ent, EntityUid actor)
    {
        if (ent.Comp.Unlocked && CanUse(ent.Comp, actor))
            _ui.TryOpenUi(ent.Owner, SpyUplinkUiKey.Key, actor);
    }

    private void OnExamine(Entity<SpyUplinkComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Unlocked && CanUse(ent.Comp, args.Examiner))
            args.PushMarkup(Loc.GetString("spy-uplink-examine-message"));
    }

    private void OnRequest(Entity<SpyUplinkComponent> ent, ref SpyUplinkRequestMessage args)
    {
        if (ent.Comp.Unlocked && _ui.IsUiOpen(ent.Owner, SpyUplinkUiKey.Key, args.Actor))
            SendBoard(ent, args.Actor);
    }

    private void SendBoard(Entity<SpyUplinkComponent> ent, EntityUid actor)
    {
        List<SpyBounty>? bounties = null;
        TimeSpan? refresh = null;
        if (TryGetSpy(actor, out var mind, out var role) && role.Rule == ent.Comp.Rule &&
            TryComp<SpyRuleComponent>(role.Rule, out var rule))
        {
            bounties = rule.CurrentBounties.Values.Select(bounty => bounty with
            {
                Blocked = !CanClaim(ProtoMan.Index(bounty.BountyProto), mind),
            }).ToList();
            refresh = rule.NextRefresh;
        }
        else if (ent.Comp.AvailableRewards.Count == 0)
        {
            _ui.CloseUi(ent.Owner, SpyUplinkUiKey.Key, actor);
            return;
        }

        _ui.ServerSendUiMessage(ent.Owner, SpyUplinkUiKey.Key,
            new SpyUplinkDataMessage(bounties, refresh, new(ent.Comp.AvailableRewards)), actor);
    }

    private void RefreshUplinks(EntityUid rule)
    {
        var query = EntityQueryEnumerator<SpyUplinkComponent>();
        while (query.MoveNext(out var uid, out var uplink))
        {
            if (uplink.Rule != rule)
                continue;

            foreach (var actor in _ui.GetActors(uid, SpyUplinkUiKey.Key).ToArray())
                SendBoard((uid, uplink), actor);
        }
    }

    private void UpdateRewards(Entity<SpyUplinkComponent> ent)
    {
        if (ent.Comp.AvailableRewards.Count == 0 && ent.Comp.OwnerMind == null)
        {
            _ui.CloseUi(ent.Owner, SpyUplinkUiKey.Key);
            // A pending scan would otherwise have no uplink to receive its completion.
            RemCompDeferred<ActiveScannerComponent>(ent);
            RemCompDeferred<SpyUplinkComponent>(ent);
            return;
        }

        Dirty(ent);
    }

    private void OnCollectReward(Entity<SpyUplinkComponent> ent, ref SpyRewardSelectedMessage args)
    {
        var actor = args.Actor;
        if (!ent.Comp.Unlocked || !_ui.IsUiOpen(ent.Owner, SpyUplinkUiKey.Key, actor) ||
            !_interaction.InRangeAndAccessible(actor, ent.Owner) ||
            ent.Comp.Rule is not { } rule || !ent.Comp.AvailableRewards.Contains(args.Id) ||
            !ProtoMan.TryIndex(args.Listing, out var listing) ||
            listing.ProductEntity is not { } product)
            return;

        if (ProtoMan.TryIndex<SpyRewardPrototype>(args.Id, out var reward)
                ? !reward.RewardSelection.Contains(args.Listing)
                : args.Id != listing.ID)
            return;

        ent.Comp.AvailableRewards.Remove(args.Id);
        UpdateRewards(ent);
        _hands.PickupOrDrop(actor, SpawnAtPosition(product, Transform(actor).Coordinates));

        if (_mind.TryGetMind(actor, out var mind, out _))
        {
            var previous = CompOrNull<MindListingsComponent>(mind)?.Listings.GetValueOrDefault(rule.Id)
                ?.FirstOrDefault(entry => entry.ID == listing.ID);
            var data = new ListingDataWithCostModifiers(listing)
            {
                PurchaseAmount = (previous?.PurchaseAmount ?? 0) + 1,
            };
            data.AddCostModifier("spyuplink", data.Cost.ToDictionary(pair => pair.Key, pair => -pair.Value));
            var ev = new ListingPurchasedEvent(actor, rule, data);
            RaiseLocalEvent(mind, ref ev);
        }

        RefreshUplinks(rule);
    }
}
