// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Impstation (da3c96c51900eb7f1f97c882fdcfa8c373fe404f).

using System.Linq;
using Content.Server.Chat.Managers;
using Content.Server.DoAfter;
using Content.Shared._Pirate.CrewChoice;
using Content.Shared.Chat;
using Content.Shared.DoAfter;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Player;

namespace Content.Server._Pirate.CrewChoice;

[RegisterComponent]
public sealed partial class PleebnarComponent : Component
{
    public string? Vision;
}

public sealed class PleebnarSystem : EntitySystem
{
    [Dependency] private readonly CrewChoiceSystem _choices = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly DoAfterSystem _doAfter = default!;
    [Dependency] private readonly MobStateSystem _mob = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    private static readonly string[] Visions =
    [
        "pleebnar-flowers", "pleebnar-fear", "pleebnar-sandwich", "pleebnar-clown",
        "pleebnar-life", "pleebnar-monolith", "pleebnar-pyramid", "pleebnar-plans",
        "pleebnar-eggs", "pleebnar-worms", "pleebnar-face", "pleebnar-child",
        "pleebnar-universe", "pleebnar-jester", "pleebnar-pig", "pleebnar-skull",
        "pleebnar-animals", "pleebnar-ants", "pleebnar-meters", "pleebnar-organ",
    ];

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PleebnarComponent, PleebnarVisionEvent>(OnChoose);
        SubscribeLocalEvent<PleebnarComponent, PleebnarTelepathyEvent>(OnTarget);
        SubscribeLocalEvent<PleebnarComponent, PleebnarTelepathyDoAfterEvent>(OnFinish);
    }

    private void OnChoose(Entity<PleebnarComponent> ent, ref PleebnarVisionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = _choices.Offer(ent.Owner, Loc.GetString("ent-ActionPleebnarVision"),
            Loc.GetString("pleebnar-choose"), Visions.Select(id => Loc.GetString(id)).ToArray(),
            TimeSpan.FromMinutes(1), i => SelectVision(ent, i));
    }

    internal void SelectVision(Entity<PleebnarComponent> ent, int index)
    {
        if (index < 0 || index >= Visions.Length || TerminatingOrDeleted(ent.Owner))
            return;

        ent.Comp.Vision = Visions[index];
        _popup.PopupEntity(Loc.GetString(ent.Comp.Vision), ent.Owner, ent.Owner);
    }

    internal bool CanReceive(EntityUid sender, EntityUid target)
    {
        return sender != target && _mob.IsAlive(sender) && _mob.IsAlive(target) &&
               TryComp<MindContainerComponent>(target, out var mind) && mind.HasMind &&
               _transform.InRange(sender, target, 15f);
    }

    private void OnTarget(Entity<PleebnarComponent> ent, ref PleebnarTelepathyEvent args)
    {
        if (args.Handled)
            return;

        if (ent.Comp.Vision == null || !CanReceive(ent.Owner, args.Target))
        {
            var text = ent.Comp.Vision == null ? "pleebnar-choose" : "pleebnar-no-mind";
            _popup.PopupEntity(Loc.GetString(text), ent.Owner, args.Performer, PopupType.SmallCaution);
            return;
        }

        args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, ent.Owner, 1f,
            new PleebnarTelepathyDoAfterEvent(), ent.Owner, args.Target)
        {
            BreakOnDamage = false,
            BreakOnMove = false,
            BreakOnHandChange = false,
            DistanceThreshold = 15f,
        });
    }

    private void OnFinish(Entity<PleebnarComponent> ent, ref PleebnarTelepathyDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target ||
            ent.Comp.Vision is not { } vision || !CanReceive(ent.Owner, target))
            return;

        args.Handled = true;
        var text = Loc.GetString("pleebnar-vision", ("vision", Loc.GetString(vision)));
        // The donor's audio is custom-licensed. Use the existing psionic cue.
        _chat.ChatMessageToManyFiltered(Filter.Empty().FromEntities(ent.Owner, target),
            ChatChannel.Notifications, text, text, target, false, true, Color.MediumPurple,
            "/Audio/_EinsteinEngines/Psionics/wavy.ogg", -2f);
    }
}
