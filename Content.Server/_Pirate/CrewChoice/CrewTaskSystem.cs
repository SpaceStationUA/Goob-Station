// SPDX-License-Identifier: AGPL-3.0-or-later
// Independent implementation of Starlight's optional shift tasks for Pirate.

using System.Linq;
using Content.Goobstation.Common.Ingestion;
using Content.Server.StationEvents.Events;
using Content.Shared.Delivery;
using Content.Shared.FingerprintReader;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Hands;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Roles;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Pirate.CrewChoice;

[RegisterComponent]
public sealed partial class CrewTaskRuleComponent : Component;

[RegisterComponent]
public sealed partial class CrewTaskConditionComponent : Component;

/// <summary>Track the actual crew, including late arrivals, independently of IDs, uniforms and ghost roles.</summary>
[RegisterComponent]
public sealed partial class CrewAssignmentComponent : Component
{
    public EntityUid Station;
    public string Job = string.Empty;
    public bool Offered;
    public string? TaskId;
    public EntityUid? FirstLetter;
    public bool Completed;
}

[RegisterComponent]
public sealed partial class CrewMealComponent : Component
{
    public EntityUid Chef;
}

public sealed class CrewTaskSystem : StationEventSystem<CrewTaskRuleComponent>
{
    [Dependency] private readonly CrewChoiceSystem _choices = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly MobStateSystem _mob = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        // MailCompanion handles DeliveryComponent. Only personal mail has a fingerprint reader.
        SubscribeLocalEvent<FingerprintReaderComponent, DeliveryOpenedEvent>(OnMail);
        SubscribeLocalEvent<EdibleComponent, GotEquippedHandEvent>(OnFoodHeld);
        SubscribeLocalEvent<MindContainerComponent, AfterEatingEvent>(OnEat);
        SubscribeLocalEvent<CrewTaskConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent ev)
    {
        if (ev.JobId == null || !_mind.TryGetMind(ev.Mob, out var mind, out _))
            return;

        var crew = EnsureComp<CrewAssignmentComponent>(mind);
        crew.Station = ev.Station;
        crew.Job = ev.JobId;
    }

    internal bool Eligible(EntityUid mind, EntityUid body, EntityUid station) =>
        _mind.TryGetMind(body, out var current, out _) && current == mind &&
        !_roles.MindIsAntagonist(mind) && HasComp<HumanoidAppearanceComponent>(body) &&
        _mob.IsAlive(body) && StationSystem.GetOwningStation(body) == station;

    protected override void Started(EntityUid uid, CrewTaskRuleComponent component, GameRuleComponent rule,
        GameRuleStartedEvent args)
    {
        base.Started(uid, component, rule, args);
        var candidates = new List<(EntityUid Mind, EntityUid Body, CrewAssignmentComponent Crew)>();
        var chefs = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<CrewAssignmentComponent, MindComponent>();
        while (query.MoveNext(out var id, out var crew, out var mind))
        {
            if (mind.OwnedEntity is not { } body || !HasComp<ActorComponent>(body) || !Eligible(id, body, crew.Station))
                continue;

            if (crew.Job == "Chef")
                chefs.Add(crew.Station);
            if (!crew.Offered)
                candidates.Add((id, body, crew));
        }

        RobustRandom.Shuffle(candidates);
        foreach (var (mind, body, crew) in candidates.Take(RobustRandom.Next(1, 6)))
        {
            var cards = new List<string> { "RRCardMailOpen" };
            if (crew.Job != "Chef" && HasComp<HungerComponent>(body) &&
                Comp<HumanoidAppearanceComponent>(body).Species.Id is not ("IPC" or "Skeleton" or "Moth" or "Abductor"))
            {
                cards.Add("RRCardFoodApplePie");
                if (chefs.Contains(crew.Station))
                    cards.Add("RRCardChefsMeal");
            }

            var titles = cards.Select(card => Loc.GetString("ent-" + card)).ToArray();
            crew.Offered = _choices.Offer(body, Loc.GetString("crew-task-title"), Loc.GetString("crew-task-invite"),
                titles, TimeSpan.FromSeconds(40), i =>
                {
                    if (Eligible(mind, body, crew.Station))
                        Accept(mind, cards[i]);
                });
        }
    }

    internal bool Accept(EntityUid mind, string card)
    {
        if (!TryComp<CrewAssignmentComponent>(mind, out var crew) || crew.TaskId != null ||
            !TryComp<MindComponent>(mind, out var component) || component.OwnedEntity is not { } body ||
            card is not ("RRCardMailOpen" or "RRCardFoodApplePie" or "RRCardChefsMeal") ||
            !_mind.TryAddObjective(mind, component, card))
            return false;

        crew.TaskId = card;
        Notify(body, Loc.GetString("crew-task-accepted", ("name", Loc.GetString("ent-" + card))));
        return true;
    }

    private void OnMail(Entity<FingerprintReaderComponent> ent, ref DeliveryOpenedEvent args)
    {
        if (!TryComp<DeliveryComponent>(ent.Owner, out var delivery) ||
            !_mind.TryGetMind(args.User, out var mind, out var owner) ||
            !TryComp<CrewAssignmentComponent>(mind, out var crew) || crew.TaskId != "RRCardMailOpen" ||
            crew.Completed || delivery.WasPenalized || delivery.IsLocked ||
            string.IsNullOrWhiteSpace(delivery.RecipientName) || delivery.RecipientName != owner.CharacterName ||
            crew.FirstLetter == ent.Owner)
            return;

        if (crew.FirstLetter == null)
        {
            crew.FirstLetter = ent.Owner;
            Notify(args.User, Loc.GetString("crew-task-first-letter"));
            return;
        }

        Complete(crew, args.User);
    }

    private void OnFoodHeld(Entity<EdibleComponent> ent, ref GotEquippedHandEvent args)
    {
        if (_mind.TryGetMind(args.User, out var mind, out _) &&
            TryComp<CrewAssignmentComponent>(mind, out var chef) && chef.Job == "Chef")
            EnsureComp<CrewMealComponent>(ent.Owner).Chef = mind;
    }

    private void OnEat(Entity<MindContainerComponent> ent, ref AfterEatingEvent args)
    {
        if (!_mind.TryGetMind(ent.Owner, out var mind, out _) ||
            !TryComp<CrewAssignmentComponent>(mind, out var crew) || crew.Completed)
            return;

        if (crew.TaskId == "RRCardFoodApplePie" && MetaData(args.Food).EntityPrototype?.ID is "FoodPieApple" or "FoodPieAppleSlice")
            Complete(crew, ent.Owner);
        else if (crew.TaskId == "RRCardChefsMeal" && TryComp<CrewMealComponent>(args.Food, out var food) &&
                 food.Chef != mind && TryComp<CrewAssignmentComponent>(food.Chef, out var chef) && chef.Station == crew.Station)
            Complete(crew, ent.Owner);
    }

    private void Complete(CrewAssignmentComponent crew, EntityUid body)
    {
        crew.Completed = true;
        SpawnNextToOrDrop("SpaceCash10", body);
        Notify(body, Loc.GetString("crew-task-completed"));
    }

    private void Notify(EntityUid body, string text)
    {
        if (TryComp<ActorComponent>(body, out var actor))
            ChatManager.DispatchServerMessage(actor.PlayerSession, text);
    }

    private void OnProgress(Entity<CrewTaskConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
        if (TryComp<CrewAssignmentComponent>(args.MindId, out var crew) && crew.TaskId == MetaData(ent.Owner).EntityPrototype?.ID)
            args.Progress = crew.Completed ? 1f : crew.FirstLetter == null ? 0f : 0.5f;
    }
}
