// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Chat.Systems;
using Content.Server.Actions;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Goobstation.Shared.Possession;
using Content.Shared._Pirate.MindLink;
using Content.Shared._Starlight.CollectiveMind;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Systems;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Players.RateLimiting;
using Content.Shared.Popups;
using Robust.Server.Player;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.Linq;

namespace Content.Server._Pirate.MindLink;

public sealed class MindLinkSystem : EntitySystem
{
    private static readonly EntProtoId ReplyActionPrototype = "ActionMindLinkReply";

    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly IAdminLogManager _adminLogger = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly CollectiveMindUpdateSystem _collective = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly PirateChatFilterSystem _filter = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MindLinkComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MindLinkComponent, ComponentShutdown>(OnMindLinkShutdown);
        SubscribeLocalEvent<MindLinkComponent, OpenMindLinkEvent>(OnOpenAction);
        SubscribeLocalEvent<MindLinkComponent, BoundUserInterfaceMessageAttempt>(OnUiAttempt);
        SubscribeLocalEvent<MindLinkRecipientComponent, ReplyMindLinkEvent>(OnReplyAction);
        SubscribeLocalEvent<MindLinkRecipientComponent, ComponentShutdown>(OnRecipientShutdown);
        SubscribeLocalEvent<OrganComponent, OrganRemovedFromBodyEvent>(OnOrganRemoved);
        SubscribeLocalEvent<BrainComponent, ComponentShutdown>(OnBrainShutdown);
        SubscribeLocalEvent<PossessionImmuneComponent, ComponentInit>(OnPossessionImmuneInit);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);

        Subs.BuiEvents<MindLinkComponent>(MindLinkUiKey.Key, subs =>
        {
            subs.Event<RequestMindLinkUiMessage>(OnUiRequested);
            subs.Event<BoundUIClosedEvent>(OnUiClosed);
            subs.Event<SelectMindLinkTargetMessage>(OnTargetSelected);
            subs.Event<SelectAllMindLinkTargetsMessage>(OnAllTargetsSelected);
            subs.Event<DisconnectMindLinkTargetMessage>(OnTargetDisconnected);
            subs.Event<SendMindLinkMessage>(OnMessageSent);
        });
    }

    private void OnMapInit(Entity<MindLinkComponent> ent, ref MapInitEvent args)
    {
        // Incoming collective chat looks up membership even before the grey has spoken.
        if (!ent.Comp.TemporaryUiHost && TryComp<CollectiveMindComponent>(ent, out var collective))
            _collective.UpdateCollectiveMind(ent, collective);
    }

    private void OnUiAttempt(Entity<MindLinkComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.UiKey is MindLinkUiKey && (args.Actor != ent.Owner || ent.Comp.Window == null))
            args.Cancel();
    }

    private void OnUiClosed(Entity<MindLinkComponent> ent, ref BoundUIClosedEvent args)
    {
        if (args.Actor != ent.Owner)
            return;

        ent.Comp.Window = null;
        ent.Comp.PendingTargets.Clear();
        ent.Comp.PendingReplyTarget = null;
        ent.Comp.SelectingReplyTarget = false;
    }

    private void OnUiRequested(Entity<MindLinkComponent> ent, ref RequestMindLinkUiMessage args)
    {
        if (args.Actor == ent.Owner && ent.Comp.Window is { } window)
            _ui.ServerSendUiMessage(ent.Owner, MindLinkUiKey.Key, window, ent.Owner);
    }

    // BUI states on a mob are replicated to bystanders. Send names only to the owner.
    private void ShowWindow(Entity<MindLinkComponent> ent, MindLinkUiMessage window)
    {
        ent.Comp.Window = window;
        if (!_ui.HasUi(ent.Owner, MindLinkUiKey.Key))
            _ui.SetUi(ent.Owner, MindLinkUiKey.Key, new InterfaceData("MindLinkBoundUserInterface"));

        if (_ui.IsUiOpen(ent.Owner, MindLinkUiKey.Key, ent.Owner))
            _ui.ServerSendUiMessage(ent.Owner, MindLinkUiKey.Key, window, ent.Owner);
        else
            _ui.OpenUi(ent.Owner, MindLinkUiKey.Key, ent.Owner);
    }

    private void CloseUi(EntityUid owner)
    {
        if (TerminatingOrDeleted(owner) || !_ui.HasUi(owner, MindLinkUiKey.Key))
            return;

        _ui.CloseUi(owner, MindLinkUiKey.Key);
    }

    private void OnMindLinkShutdown(Entity<MindLinkComponent> ent, ref ComponentShutdown args)
    {
        ClearConnections(ent);
        ClearIncomingConnections(ent.Owner);
        CloseUi(ent.Owner);
    }

    private void OnRecipientShutdown(Entity<MindLinkRecipientComponent> ent, ref ComponentShutdown args)
    {
        ClearIncomingConnections(ent.Owner, ent.Comp, removeRecipient: false);
    }

    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (args.OldMobState == MobState.Alive && args.NewMobState != MobState.Alive)
            ClearAllConnections(args.Target);
    }

    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        ClearAllConnections(args.Entity);
    }

    private void OnOrganRemoved(Entity<OrganComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        if (!HasComp<BrainComponent>(ent.Owner))
            return;

        if (!HasActiveBrain(args.OldBody, ent.Owner))
            ClearAllConnections(args.OldBody);
    }

    private void OnBrainShutdown(Entity<BrainComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp(ent.Owner, out OrganComponent? organ)
            && organ.Body is { } body
            && !HasActiveBrain(body, ent.Owner))
            ClearAllConnections(body);

        if (!TryComp(ent.Owner, out BodyComponent? _)
            || !HasActiveBrain(ent.Owner, ent.Owner))
            ClearAllConnections(ent.Owner);
    }

    private void OnPossessionImmuneInit(Entity<PossessionImmuneComponent> ent, ref ComponentInit args)
    {
        ClearAllConnections(ent.Owner);
    }

    private void OnOpenAction(Entity<MindLinkComponent> ent, ref OpenMindLinkEvent args)
    {
        if (args.Handled || ent.Comp.TemporaryUiHost)
            return;

        args.Handled = true;
        if (HasComp<PossessionImmuneComponent>(ent.Owner))
        {
            _popup.PopupEntity(Loc.GetString("mind-link-blocked"), ent.Owner, ent.Owner, PopupType.MediumCaution);
            return;
        }

        if (!IsValidTarget(ent.Owner))
            return;

        ent.Comp.TwoWayCommunication = args.TwoWayCommunication;
        ent.Comp.MultiLink = args.MultiLink;
        ent.Comp.Range = args.Range;
        ent.Comp.PendingTargets.Clear();
        ent.Comp.PendingReplyTarget = null;
        ent.Comp.SelectingReplyTarget = false;
        OpenTargetSelection(ent);
    }

    private void OnReplyAction(Entity<MindLinkRecipientComponent> ent, ref ReplyMindLinkEvent args)
    {
        if (args.Handled)
            return;

        if (HasComp<PossessionImmuneComponent>(ent.Owner))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("mind-link-blocked"), ent.Owner, ent.Owner, PopupType.MediumCaution);
            return;
        }

        if (ent.Comp.ReplyInitiators.Count == 0
            || !TryComp(ent.Owner, out MindLinkComponent? link))
            return;

        args.Handled = true;
        var initiators = GetReplyTargets(ent.Owner);
        if (initiators.Count == 0)
            return;

        link.PendingTargets.Clear();
        link.PendingReplyTarget = null;
        if (initiators.Count == 1)
        {
            var initiator = GetEntity(initiators[0].Entity);
            link.SelectingReplyTarget = false;
            link.PendingReplyTarget = initiator;
            OpenMessageWindow(ent.Owner, [initiator], isReply: true);
            return;
        }

        link.SelectingReplyTarget = true;
        OpenReplyTargetSelection((ent.Owner, link), initiators);
    }

    private void OnTargetSelected(Entity<MindLinkComponent> ent, ref SelectMindLinkTargetMessage args)
    {
        var selected = args.Target;
        if (args.Actor != ent.Owner || ent.Comp.Window is not { RecipientName: null } menu
            || menu.Targets.All(candidate => candidate.Entity != selected))
            return;

        if (HasComp<PossessionImmuneComponent>(ent.Owner))
        {
            _popup.PopupEntity(Loc.GetString("mind-link-blocked"), ent.Owner, ent.Owner, PopupType.MediumCaution);
            return;
        }

        var target = GetEntity(selected);
        if (target == ent.Owner || !IsValidTarget(ent.Owner))
            return;

        if (ent.Comp.SelectingReplyTarget)
        {
            if (!TryComp(ent.Owner, out MindLinkRecipientComponent? recipient)
                || !recipient.ReplyInitiators.Contains(target)
                || !IsActiveConnection(target, ent.Owner))
            {
                OpenReplyTargetSelection(ent, GetReplyTargets(ent.Owner));
                return;
            }

            ent.Comp.SelectingReplyTarget = false;
            ent.Comp.PendingReplyTarget = target;
            OpenMessageWindow(ent.Owner, [target], isReply: true);
            return;
        }

        // A recipient can choose between existing senders but cannot initiate a new link.
        if (ent.Comp.TemporaryUiHost)
            return;

        var isCurrentTarget = ent.Comp.Targets.Contains(target);
        if (!Exists(target) || !IsValidTarget(target)
            || !isCurrentTarget && !IsWithinRange(ent.Owner, target, ent.Comp.Range))
        {
            OpenTargetSelection(ent);
            return;
        }

        ent.Comp.PendingReplyTarget = null;
        ent.Comp.SelectingReplyTarget = false;
        if (!isCurrentTarget)
            SetTarget(ent, target);
        OpenMessageWindow(ent.Owner, [target], isReply: false);
    }

    private void OnAllTargetsSelected(Entity<MindLinkComponent> ent, ref SelectAllMindLinkTargetsMessage args)
    {
        if (args.Actor != ent.Owner || ent.Comp.TemporaryUiHost || ent.Comp.SelectingReplyTarget || !ent.Comp.MultiLink)
            return;

        var targets = ent.Comp.Targets.Where(target => IsActiveConnection(ent.Owner, target)).ToList();
        if (targets.Count == 0)
        {
            OpenTargetSelection(ent);
            return;
        }

        OpenMessageWindow(ent.Owner, targets, isReply: false);
    }

    private void OnTargetDisconnected(Entity<MindLinkComponent> ent, ref DisconnectMindLinkTargetMessage args)
    {
        if (args.Actor != ent.Owner || ent.Comp.TemporaryUiHost || ent.Comp.SelectingReplyTarget)
            return;

        var target = GetEntity(args.Target);
        if (!ent.Comp.Targets.Contains(target))
            return;

        ClearConnection(ent, target);
        OpenTargetSelection(ent);
    }

    private void OnMessageSent(Entity<MindLinkComponent> ent, ref SendMindLinkMessage args)
    {
        if (args.Actor != ent.Owner || ent.Comp.Window?.RecipientName == null
            || ent.Comp.SelectingReplyTarget || string.IsNullOrWhiteSpace(args.Message)
            || args.Message.Length > SendMindLinkMessage.MaxLength || args.Message.Any(char.IsControl))
            return;

        var message = args.Message.Trim();
        var source = args.Actor;
        var isReply = ent.Comp.PendingReplyTarget is not null;
        if (!isReply && ent.Comp.TemporaryUiHost)
            return;

        List<EntityUid> targets;
        if (isReply)
        {
            targets = ent.Comp.PendingReplyTarget is { } pendingReplyTarget ? [pendingReplyTarget] : [];
            if (targets.Count != 1
                || !TryComp(ent.Owner, out MindLinkRecipientComponent? recipient)
                || !recipient.ReplyInitiators.Contains(targets[0])
                || !IsActiveConnection(targets[0], ent.Owner))
                return;
        }
        else
        {
            targets = ent.Comp.PendingTargets
                .Where(target => IsActiveConnection(source, target))
                .ToList();
            ent.Comp.PendingTargets = targets;

            if (targets.Count == 0)
            {
                OpenTargetSelection(ent);
                return;
            }
        }

        SendMessage(source, targets, message);
    }

    private void OpenTargetSelection(Entity<MindLinkComponent> ent)
    {
        var targets = GetTargets(ent);
        ShowWindow(ent, new MindLinkUiMessage(targets, null, false, ent.Comp.MultiLink && ent.Comp.Targets.Count > 0));
    }

    private void OpenReplyTargetSelection(Entity<MindLinkComponent> recipient, List<MindLinkTarget> targets)
    {
        ShowWindow(recipient, new MindLinkUiMessage(targets, null, true, false));
    }

    private void OpenMessageWindow(EntityUid uiOwner, List<EntityUid> recipients, bool isReply)
    {
        if (!TryComp(uiOwner, out MindLinkComponent? link))
            return;

        if (!isReply)
            link.PendingTargets = recipients;

        var recipientName = recipients.Count == 1 ? Name(Identity.Entity(recipients[0], EntityManager, uiOwner)) : Loc.GetString("mind-link-all-targets");
        ShowWindow((uiOwner, link), new MindLinkUiMessage([], recipientName, isReply, false));
    }

    private List<MindLinkTarget> GetTargets(Entity<MindLinkComponent> source)
    {
        var result = new List<MindLinkTarget>();
        if (HasComp<PossessionImmuneComponent>(source.Owner))
            return result;

        // Established connections are always shown first and do not depend on range.
        foreach (var current in source.Comp.Targets)
        {
            if (IsActiveConnection(source.Owner, current))
                result.Add(new MindLinkTarget(GetNetEntity(current), Name(Identity.Entity(current, EntityManager, source.Owner)), true));
        }

        var available = new List<MindLinkTarget>();
        var query = EntityQueryEnumerator<ActorComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (uid != source.Owner
                && !source.Comp.Targets.Contains(uid)
                && IsWithinRange(source.Owner, uid, source.Comp.Range)
                && IsValidTarget(uid))
                available.Add(new MindLinkTarget(GetNetEntity(uid), Name(Identity.Entity(uid, EntityManager, source.Owner)), false));
        }

        available.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        result.AddRange(available);
        return result;
    }

    private List<MindLinkTarget> GetReplyTargets(EntityUid recipient)
    {
        var result = new List<MindLinkTarget>();
        if (!TryComp(recipient, out MindLinkRecipientComponent? recipientComp))
            return result;

        foreach (var initiator in recipientComp.ReplyInitiators)
        {
            if (IsActiveConnection(initiator, recipient))
                result.Add(new MindLinkTarget(GetNetEntity(initiator), Name(Identity.Entity(initiator, EntityManager, recipient)), false));
        }

        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return result;
    }

    private void SetTarget(Entity<MindLinkComponent> source, EntityUid target)
    {
        if (HasComp<PossessionImmuneComponent>(source.Owner)
            || HasComp<PossessionImmuneComponent>(target))
            return;

        if (!source.Comp.MultiLink)
            ClearConnections(source);

        if (!source.Comp.Targets.Add(target))
            return;

        _popup.PopupEntity(Loc.GetString("mind-link-connection-established"), target, target, PopupType.MediumCaution);
        RegisterRecipient(source, target);
    }

    private void RegisterRecipient(Entity<MindLinkComponent> source, EntityUid target)
    {
        var targetRecipient = EnsureComp<MindLinkRecipientComponent>(target);
        targetRecipient.Initiators.Add(source.Owner);
        if (!source.Comp.TwoWayCommunication)
            return;

        targetRecipient.ReplyInitiators.Add(source.Owner);

        // Recipients get this component temporarily so that their reply UI has an entity to live on.
        if (!HasComp<MindLinkComponent>(target))
            AddComp(target, new MindLinkComponent { TemporaryUiHost = true });

        if (targetRecipient.ReplyAction is null || Deleted(targetRecipient.ReplyAction.Value))
            targetRecipient.ReplyAction = _actions.AddAction(target, ReplyActionPrototype, target);
    }

    private void ClearAllConnections(EntityUid uid)
    {
        if (TryComp(uid, out MindLinkComponent? link))
        {
            CloseUi(uid);
            ClearConnections((uid, link));
        }

        ClearIncomingConnections(uid);
    }

    private void ClearConnections(Entity<MindLinkComponent> source)
    {
        foreach (var target in source.Comp.Targets.ToArray())
            ClearConnection(source, target);
    }

    private void ClearIncomingConnections(
        EntityUid target,
        MindLinkRecipientComponent? recipient = null,
        bool removeRecipient = true)
    {
        if (!Resolve(target, ref recipient, false))
            return;

        foreach (var initiator in recipient.Initiators.ToArray())
        {
            if (TryComp(initiator, out MindLinkComponent? source)
                && source.Targets.Contains(target))
                ClearConnection((initiator, source), target, removeRecipient);
            else
            {
                recipient.Initiators.Remove(initiator);
                recipient.ReplyInitiators.Remove(initiator);
            }
        }
    }

    private void ClearConnection(Entity<MindLinkComponent> source, EntityUid target, bool removeRecipient = true)
    {
        if (!source.Comp.Targets.Remove(target))
            return;

        if (source.Comp.PendingTargets.Remove(target) && source.Comp.PendingTargets.Count == 0)
            CloseUi(source.Owner);

        if (TryComp(target, out MindLinkComponent? targetLink) && targetLink.PendingReplyTarget == source.Owner)
        {
            targetLink.PendingReplyTarget = null;
            CloseUi(target);
        }

        if (TryComp(target, out MindLinkRecipientComponent? recipient))
        {
            recipient.Initiators.Remove(source.Owner);
            recipient.ReplyInitiators.Remove(source.Owner);

            if (recipient.ReplyInitiators.Count == 0 && recipient.ReplyAction is { } action)
            {
                _actions.RemoveAction(target, action);
                recipient.ReplyAction = null;
            }

            if (removeRecipient && recipient.Initiators.Count == 0)
            {
                RemComp<MindLinkRecipientComponent>(target);

                if (targetLink is { TemporaryUiHost: true, LifeStage: ComponentLifeStage.Running }
                    && !TerminatingOrDeleted(target))
                    RemComp<MindLinkComponent>(target);
            }
        }
    }

    private bool IsValidTarget(EntityUid uid)
    {
        return TryComp(uid, out MobStateComponent? mob)
               && mob.CurrentState == MobState.Alive
               && _players.TryGetSessionByEntity(uid, out _)
               && !HasComp<PossessionImmuneComponent>(uid)
               && HasActiveBrain(uid);
    }

    private bool IsWithinRange(EntityUid source, EntityUid target, float range)
    {
        if (range < 0f)
            return true;

        return Transform(source).Coordinates.TryDistance(EntityManager, Transform(target).Coordinates, out var distance)
               && distance <= range;
    }

    private bool IsActiveConnection(EntityUid source, EntityUid target)
    {
        return IsValidTarget(source)
               && IsValidTarget(target)
               && TryComp(source, out MindLinkComponent? link)
               && link.Targets.Contains(target);
    }

    private bool HasActiveBrain(EntityUid uid, EntityUid? excludedBrain = null)
    {
        if (uid != excludedBrain && TryComp(uid, out BrainComponent? brain))
            return brain.Active;

        if (!TryComp(uid, out BodyComponent? body))
            return false;

        foreach (var (organ, _) in _body.GetBodyOrgans(uid, body))
        {
            if (organ == excludedBrain)
                continue;

            if (TryComp(organ, out brain) && brain.Active)
                return true;
        }

        return false;
    }

    private void SendMessage(EntityUid sender, List<EntityUid> recipients, string text)
    {
        if (!_players.TryGetSessionByEntity(sender, out var senderSession))
            return;

        if (_chat.HandleRateLimit(senderSession) != RateLimitStatus.Allowed || _filter.Reject(senderSession, text))
            return;

        var escapedText = FormattedMessage.EscapeText(text);
        var recipientName = recipients.Count == 1
            ? Identity.Name(recipients[0], EntityManager, sender)
            : Loc.GetString("mind-link-all-targets");
        var senderMessage = Loc.GetString("mind-link-chat-sent", ("target", recipientName), ("message", escapedText));
        _chat.ChatMessageToOne(ChatChannel.Telepathic, text, senderMessage, sender, false,
            senderSession.Channel, Color.PaleVioletRed, author: senderSession.UserId);

        foreach (var recipient in recipients)
        {
            if (!_players.TryGetSessionByEntity(recipient, out var recipientSession))
                continue;

            var senderName = Identity.Name(sender, EntityManager, recipient);
            var recipientMessage = Loc.GetString("mind-link-chat-received", ("source", senderName), ("message", escapedText));
            _chat.ChatMessageToOne(ChatChannel.Telepathic, text, recipientMessage, sender, false,
                recipientSession.Channel, Color.PaleVioletRed, author: senderSession.UserId);
            _adminLogger.Add(LogType.Chat, LogImpact.Low,
                $"Mind link from {ToPrettyString(sender):user} to {ToPrettyString(recipient):user}: {text}");
        }
    }
}
