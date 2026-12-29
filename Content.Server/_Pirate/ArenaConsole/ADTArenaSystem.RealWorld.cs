// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using System.Diagnostics.CodeAnalysis;
using Content.Server.Radio;
using Content.Server._EinsteinEngines.Language;
using Content.Shared._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Chat;
using Content.Shared.Popups;
using Content.Shared.Strip.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._Pirate.ArenaConsole;

public sealed partial class ADTArenaSystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private LanguageSystem _language = default!;

    private static readonly TimeSpan StripAlertCooldown = TimeSpan.FromSeconds(3);

    private void InitializeRealWorld()
    {
        SubscribeLocalEvent<ADTArenaPlayerComponent, HeadsetRadioReceiveRelayEvent>(OnPlayerRadio);
        SubscribeLocalEvent<ADTArenaPlayerComponent, BeforeGettingStrippedEvent>(OnPlayerStripped);
    }

    private void OnPlayerRadio(Entity<ADTArenaPlayerComponent> ent, ref HeadsetRadioReceiveRelayEvent args)
    {
        if (HasComp<ActorComponent>(ent) || !TryGetAvatarSession(ent.Comp, out var session))
            return;

        var radio = args.RelayedEvent;
        var message = _language.CanUnderstand(ent.Owner, radio.Language.ID)
            ? radio.OriginalChatMsg
            : radio.LanguageObfuscatedChatMsg;
        _net.ServerSendMessage(new MsgChatMessage { Message = message }, session.Channel);
    }

    private void OnPlayerStripped(Entity<ADTArenaPlayerComponent> ent, ref BeforeGettingStrippedEvent args)
    {
        if (args.Stealth || _timing.CurTime < ent.Comp.NextStripAlert)
            return;

        ent.Comp.NextStripAlert = _timing.CurTime + StripAlertCooldown;

        var text = Loc.GetString("adt-arena-alert-stripped");

        if (ent.Comp.Avatar is { } avatar && !TerminatingOrDeleted(avatar))
            _popup.PopupEntity(text, avatar, avatar, PopupType.LargeCaution);

        if (ent.Comp.Console is { } console && !TerminatingOrDeleted(console))
            _ui.ServerSendUiMessage(console, ADTArenaConsoleUiKey.Key, new ADTArenaAlertMessage(text), ent.Owner);
    }

    private bool TryGetAvatarSession(ADTArenaPlayerComponent player, [NotNullWhen(true)] out ICommonSession? session)
    {
        session = null;

        if (player.Avatar is not { } avatar || !TryComp<ActorComponent>(avatar, out var actor))
            return false;

        session = actor.PlayerSession;
        return true;
    }
}
