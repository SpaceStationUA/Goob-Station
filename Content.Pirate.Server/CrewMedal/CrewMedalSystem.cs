// SPDX-FileCopyrightText: Impstation contributors
// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: AGPL-3.0-only AND MIT
// Adapted from Moffstation's Impstation crew medals with Harmony's optional reason.

using System.Linq;
using Content.Pirate.Shared.Clothing.Accessories;
using Content.Server._Pirate.Chat.Systems;
using Content.Server.GameTicking;
using Content.Shared._Pirate.CrewMedal;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Clothing;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Robust.Shared.Utility;

namespace Content.Pirate.Server.CrewMedal;

public sealed class CrewMedalSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly ClothingAccessorySystem _accessories = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly PirateChatFilterSystem _filter = default!;

    // Keep the award even if the physical medal is lost or destroyed.
    private readonly List<(string Medal, string Recipient, string Reason)> _awards = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CrewMedalComponent, BoundUIOpenedEvent>(OnOpen);
        Subs.BuiEvents<CrewMedalComponent>(CrewMedalUiKey.Key,
            subs => subs.Event<CrewMedalReasonChangedMessage>(OnReasonChanged));
        SubscribeLocalEvent<CrewMedalComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<CrewMedalComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<ClothingAccessoryHolderComponent, ClothingGotEquippedEvent>(OnHolderEquipped);
        SubscribeLocalEvent<ClothingAccessoryHolderComponent, ClothingAccessoriesChangedEvent>(OnAccessoriesChanged);
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnRoundEnd);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _awards.Clear());
    }

    private void OnOpen(Entity<CrewMedalComponent> medal, ref BoundUIOpenedEvent args)
    {
        if (Equals(args.UiKey, CrewMedalUiKey.Key))
            _ui.SetUiState(medal.Owner, args.UiKey, new CrewMedalState(medal.Comp.Reason ?? "", medal.Comp.Recipient));
    }

    private void OnReasonChanged(Entity<CrewMedalComponent> medal, ref CrewMedalReasonChangedMessage args)
    {
        if (medal.Comp.Recipient != null ||
            args.Reason is not { Length: <= CrewMedalState.MaxCharacters } ||
            args.Reason.Any(char.IsControl) ||
            !_ui.IsUiOpen(medal.Owner, CrewMedalUiKey.Key, args.Actor) ||
            !_hands.IsHolding(args.Actor, medal.Owner) ||
            !_access.IsAllowed(args.Actor, medal.Owner) ||
            _filter.Reject(args.Actor, args.Reason))
            return;

        medal.Comp.Reason = args.Reason.Trim();
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(args.Actor):user} prepared {ToPrettyString(medal.Owner):entity} for award with reason \"{medal.Comp.Reason}\"");
        _ui.CloseUi(medal.Owner, CrewMedalUiKey.Key);
        _popup.PopupEntity(Loc.GetString("crew-medal-prepared"), args.Actor, args.Actor);
    }

    private void OnEquipped(Entity<CrewMedalComponent> medal, ref ClothingGotEquippedEvent args)
    {
        Award(medal, args.Wearer);
    }

    private void OnHolderEquipped(Entity<ClothingAccessoryHolderComponent> holder, ref ClothingGotEquippedEvent args)
    {
        AwardAccessories(holder.Owner);
    }

    private void OnAccessoriesChanged(Entity<ClothingAccessoryHolderComponent> holder, ref ClothingAccessoriesChangedEvent args)
    {
        AwardAccessories(holder.Owner);
    }

    private void AwardAccessories(EntityUid clothing)
    {
        foreach (var item in _accessories.GetAccessories(clothing))
        {
            if (TryComp<CrewMedalComponent>(item, out var medal) && _accessories.TryGetWearer(item, out var wearer))
                Award((item, medal), wearer.Value);
        }
    }

    private void Award(Entity<CrewMedalComponent> medal, EntityUid wearer)
    {
        if (medal.Comp.Reason is not { } reason || medal.Comp.Recipient != null)
            return;

        // Keep plain text for labels and examination. Only the round-end report accepts markup.
        var recipient = Name(Identity.Entity(wearer, EntityManager));
        var name = Name(medal.Owner);
        medal.Comp.Recipient = recipient;
        _awards.Add((name, recipient, reason));
        _ui.CloseUi(medal.Owner, CrewMedalUiKey.Key);
        _popup.PopupEntity(Loc.GetString("crew-medal-awarded", ("recipient", recipient), ("medal", name)), wearer);
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(wearer):player} was awarded {ToPrettyString(medal.Owner):entity} with reason \"{reason}\"");
    }

    private void OnExamined(Entity<CrewMedalComponent> medal, ref ExaminedEvent args)
    {
        if (medal.Comp.Recipient is not { } recipient)
        {
            args.PushText(Loc.GetString(medal.Comp.Reason == null ? "crew-medal-unprepared" : "crew-medal-ready"));
            return;
        }

        args.PushText(Loc.GetString("crew-medal-recipient", ("recipient", recipient)));
        if (medal.Comp.Reason is { Length: > 0 } reason)
            args.PushText(Loc.GetString("crew-medal-reason", ("reason", reason)));
    }

    private void OnRoundEnd(RoundEndTextAppendEvent args)
    {
        if (_awards.Count == 0)
            return;

        args.AddLine(Loc.GetString("crew-medal-round-end"));
        foreach (var (medal, recipient, reason) in _awards.OrderBy(award => award.Recipient))
        {
            args.AddLine(Loc.GetString(reason.Length == 0 ? "crew-medal-entry" : "crew-medal-entry-reason",
                ("medal", FormattedMessage.EscapeText(medal)),
                ("recipient", FormattedMessage.EscapeText(recipient)),
                ("reason", FormattedMessage.EscapeText(reason))));
        }
    }
}
