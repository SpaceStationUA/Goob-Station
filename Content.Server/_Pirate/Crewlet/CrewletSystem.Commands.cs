// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2232.

using Content.Shared.Chat;
using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Crewlet;

public sealed partial class CrewletSystem
{
    private bool CanRespond(EntityUid uid, EntityUid owner)
    {
        return !IsPossessed(uid)
               && TryComp<MobStateComponent>(uid, out var state) && state.CurrentState == MobState.Alive
               && !_containers.IsEntityInContainer(uid)
               && _interaction.InRangeUnobstructed(uid, owner, 8f);
    }

    private void OnCommand(Entity<CrewletOwnerComponent> ent, ref EntitySpokeEvent args)
    {
        var uid = ent.Comp.Companion;
        var now = _timing.CurTime;
        if (args.Channel != null || args.IsWhisper || args.Source != ent.Owner
            || !TryComp<CrewletComponent>(uid, out var companion)
            || now < companion.NextCommand || !CanRespond(uid, ent.Owner))
            return;

        var message = args.Message.Trim().TrimEnd('!', '.', '?');
        bool Heard(string key) => message.Equals(Loc.GetString(key), StringComparison.OrdinalIgnoreCase);

        // Reply with fixed lines only. Never repeat arbitrary player speech or radio traffic.
        string response;
        if (Heard("crewlet-command-stay"))
        {
            companion.StayUntil = now + TimeSpan.FromSeconds(10);
            _steering.Unregister(uid);
            response = "crewlet-stay";
        }
        else if (Heard("crewlet-command-come") || Heard("crewlet-command-follow"))
            response = "crewlet-come";
        else if (Heard("crewlet-command-hug"))
            response = "crewlet-hug-reply";
        else if (Heard("crewlet-command-dance"))
            response = "crewlet-dance";
        else if (Heard("crewlet-command-fetch"))
            response = "crewlet-fetch";
        else
            return;

        companion.NextCommand = now + TimeSpan.FromSeconds(2);
        companion.Hug = response == "crewlet-hug-reply";
        if (response != "crewlet-stay")
            companion.StayUntil = TimeSpan.Zero;

        DropBall(uid, companion);
        companion.DanceBeats = 0;
        if (response == "crewlet-dance")
            Dance(companion, now);

        if (response == "crewlet-fetch")
        {
            if (companion.RetryDropAt != null)
                response = "crewlet-ball-stuck";
            else if (ent.Comp.LastBall is { } ball && !TerminatingOrDeleted(ball)
                && !_containers.IsEntityInContainer(ball) && now < ent.Comp.BallExpires
                && _interaction.InRangeUnobstructed(uid, ball, 7f))
            {
                companion.Fetch = ball;
                companion.FetchExpires = now + TimeSpan.FromSeconds(15);
                ent.Comp.LastBall = null;
            }
            else
                response = "crewlet-no-ball";
        }

        Say(uid, response);
    }

    // Pirate only lets a crewlet retrieve a ball just released by its own player.
    private void OnRelease(Entity<CrewletOwnerComponent> ent, ref DidUnequipHandEvent args)
    {
        if (Prototype(args.Unequipped)?.ID is not ("TennisBall" or "Basketball" or "Football" or "BeachBall"))
            return;

        ent.Comp.LastBall = args.Unequipped;
        ent.Comp.BallExpires = _timing.CurTime + TimeSpan.FromSeconds(20);
    }

    private void OnPet(Entity<CrewletOwnerComponent> ent, ref UserInteractHandEvent args)
    {
        var uid = ent.Comp.Companion;
        var now = _timing.CurTime;
        if (!TryComp<CrewletComponent>(uid, out var companion)
            || now < companion.NextReaction || !CanRespond(uid, ent.Owner))
            return;

        if (args.Target == uid)
        {
            companion.NextReaction = now + TimeSpan.FromSeconds(5);
            companion.Hug = true;
            Say(uid, "crewlet-happy");
        }
        else if (HasComp<MobStateComponent>(args.Target)
                 && TryComp<InteractionPopupComponent>(args.Target, out var popup)
                 && popup.LastInteractTime == now && _random.Prob(0.5f))
        {
            companion.NextReaction = now + TimeSpan.FromSeconds(5);
            Say(uid, "crewlet-jealous");
        }
    }

    private void OnEmote(Entity<CrewletOwnerComponent> ent, ref EmoteEvent args)
    {
        var uid = ent.Comp.Companion;
        if (args.Emote.ID is not ("Jump" or "Laugh" or "Clap" or "Yawn" or "Salute")
            || !TryComp<CrewletComponent>(uid, out var companion)
            || _timing.CurTime < companion.NextReaction || !CanRespond(uid, ent.Owner))
            return;

        companion.NextReaction = _timing.CurTime + TimeSpan.FromSeconds(5);
        _chat.TryEmoteWithoutChat(uid, args.Emote);
    }

    private void Say(EntityUid uid, string key)
    {
        _chat.TrySendInGameICMessage(uid, Loc.GetString(key), InGameICChatType.Speak, hideChat: false);
    }
}
