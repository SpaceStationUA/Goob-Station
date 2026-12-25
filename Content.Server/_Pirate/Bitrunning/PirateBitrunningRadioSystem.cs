// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Chat.Systems;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Server.Radio.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Components;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Players.RateLimiting;
using Content.Shared.Radio;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateBitrunningRadioSystem : EntitySystem
{
    [Dependency] private readonly PirateChatFilterSystem _filter = default!;
    [Dependency] private readonly RadioSystem _radio = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly QuickDialogSystem _dialog = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IAdminLogManager _logs = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    private static readonly ProtoId<RadioChannelPrototype> Channel = "PirateBitrunning";
    private static readonly SoundPathSpecifier Beep = new("/Audio/Machines/quickbeep.ogg");

    private readonly HashSet<ICommonSession> _writing = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateQuantumServerComponent, GetVerbsEvent<Verb>>(OnVerbs);
    }

    public void AnnounceSupport(EntityUid server, string message)
    {
        if (!this.IsPowered(server, EntityManager))
            return;

        _radio.SendRadioMessage(server, message, CargoOrderConsoleComponent.BaseAnnouncementChannel, server);
        _radio.SendRadioMessage(server, message, Channel, server);
    }

    private void OnVerbs(Entity<PirateQuantumServerComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!this.IsPowered(ent.Owner, EntityManager))
            return;

        if (HasComp<GhostComponent>(user))
        {
            if (!CanSend(ent.Owner, user, out var actor))
                return;

            var session = actor.PlayerSession;
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("pirate-bitrunner-message-write"),
                Act = () => Write(ent.Owner, user, session),
            });
            return;
        }

        if (!args.CanInteract || !args.CanAccess || !_access.IsAllowed(user, ent.Owner))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(ent.Comp.AllowGhostMessages
                ? "pirate-bitrunner-message-block"
                : "pirate-bitrunner-message-allow"),
            Act = () =>
            {
                if (!TryComp<PirateQuantumServerComponent>(ent.Owner, out var server) ||
                    !this.IsPowered(ent.Owner, EntityManager) || !_access.IsAllowed(user, ent.Owner))
                    return;

                server.AllowGhostMessages = !server.AllowGhostMessages;
                _popup.PopupEntity(Loc.GetString(server.AllowGhostMessages
                    ? "pirate-bitrunner-message-enabled"
                    : "pirate-bitrunner-message-disabled"), ent.Owner);
            },
        });
    }

    private void Write(EntityUid server, EntityUid user, ICommonSession session)
    {
        if (!_writing.Add(session))
            return;

        _dialog.OpenDialog(session, Loc.GetString("pirate-bitrunner-message-write"),
            Loc.GetString("pirate-bitrunner-message-alias"), Loc.GetString("pirate-bitrunner-message-text"),
            (string alias, LongString message) =>
            {
                _writing.Remove(session);
                Send(server, user, session, alias.Trim(), message.String.Trim());
            },
            () => _writing.Remove(session));
    }

    private bool CanSend(EntityUid server, EntityUid user, out ActorComponent actor)
    {
        actor = default!;
        if (!TryComp<PirateQuantumServerComponent>(server, out var relay) || !relay.AllowGhostMessages ||
            !this.IsPowered(server, EntityManager) || !TryComp<GhostComponent>(user, out var ghost) ||
            ghost.CanReturnToBody || !ghost.CanTakeGhostRoles || !TryComp<ActorComponent>(user, out var sender) ||
            !_transform.InRange(server, user, 2f) ||
            relay.NextMessage.GetValueOrDefault(sender.PlayerSession.UserId) > _timing.CurTime)
            return false;

        actor = sender;
        return true;
    }

    private void Send(EntityUid server, EntityUid user, ICommonSession session, string alias, string message)
    {
        // A dialog can outlive the server, the observer or the operator's authorization.
        if (!CanSend(server, user, out var actor) || actor.PlayerSession != session ||
            message.Length is 0 or > 160 || alias.Length > 32 || alias.Any(char.IsControl) ||
            message.Any(char.IsControl) || _chat.HandleRateLimit(session) != RateLimitStatus.Allowed ||
            _chat.MessageCharacterLimit(session, message) ||
            _filter.Reject(session, alias) || _filter.Reject(session, message))
            return;

        if (alias.Length == 0)
            alias = Loc.GetString("pirate-bitrunner-message-anonymous");

        Comp<PirateQuantumServerComponent>(server).NextMessage[session.UserId] = _timing.CurTime + TimeSpan.FromSeconds(30);
        _logs.Add(LogType.Chat, LogImpact.Medium, $"{ToPrettyString(user):player} as {alias} via {ToPrettyString(server)}: {message}");
        _audio.PlayPvs(Beep, server);
        _radio.SendRadioMessage(server, Loc.GetString("pirate-bitrunner-message-received",
            ("alias", alias), ("message", message)), Channel, server);
    }
}
