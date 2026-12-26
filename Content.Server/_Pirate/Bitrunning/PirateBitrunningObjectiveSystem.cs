// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Fishing.Events;
using Content.Server.Popups;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Mobs;
using Content.Shared.Nutrition;
using Content.Shared.Popups;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningObjectiveComponent : Component
{
    public string Domain = string.Empty;
    public int Progress;
    public int Goal;
    public ContainerSlot Cache = default!;
}

[RegisterComponent]
public sealed partial class PirateBitrunningHuntTargetComponent : Component
{
    [DataField]
    public int RitualValue;

    public bool Counted;
}

// Only fallen members of the virtual crew need to check movement against the rune.
[RegisterComponent]
public sealed partial class PirateBitrunningOfferingComponent : Component
{
    public int Value;
}

[RegisterComponent]
public sealed partial class PirateBitrunningBrawlTargetComponent : Component
{
    public bool Counted;
}

public sealed class PirateBitrunningObjectiveSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    private static readonly SoundSpecifier CompletionSound = new SoundPathSpecifier("/Audio/Magic/blink.ogg");
    private static readonly ProtoId<TagPrototype> Glass = "PirateDrinkGlass";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningCombatantComponent, FishCaughtEvent>(OnCatch);
        SubscribeLocalEvent<PirateBitrunningCombatantComponent, IngestingEvent>(OnDrink);
        SubscribeLocalEvent<PirateBitrunningHuntTargetComponent, MobStateChangedEvent>(OnTargetState);
        SubscribeLocalEvent<PirateBitrunningBrawlTargetComponent, MobStateChangedEvent>(OnBrawlerState);
        SubscribeLocalEvent<PirateBitrunningBossDefeatedEvent>(OnBossDefeated);
        SubscribeLocalEvent<PirateBitrunningOfferingComponent, MoveEvent>(OnOfferingMoved);
    }

    public bool InitializeDomain(string domainId, EntityUid grid, EntityUid crate)
    {
        // Nova requires ten points. Display whole actions instead of fractional points for single-value goals.
        var goal = domainId switch
        {
            "grasslands_hunt" => 3, // 3.5 per deer
            "breeze_bay" => 5, // 2 per catch
            "beach_bar" => 20, // 0.5 per sip
            "heretic_hunt" or "island_brawl" => 10,
            "ash_drake" or "blood_drunk_miner" or "bubblegum" or "colossus" or "hierophant" or "wendigo" => 1,
            _ => 0,
        };
        if (goal == 0)
            return true;

        // Keep the mapped crate on its grid for cleanup, hidden and immovable until the objective is met.
        var marker = SpawnAttachedTo(domainId == "heretic_hunt" ? "PirateBitrunningRitual" : "PirateBitrunningCacheMarker",
            Transform(crate).Coordinates);
        var cache = _containers.EnsureContainer<ContainerSlot>(marker, "cache");
        if (!_containers.Insert(crate, cache))
        {
            QueueDel(marker);
            return false;
        }

        var objective = EnsureComp<PirateBitrunningObjectiveComponent>(grid);
        objective.Domain = domainId;
        objective.Goal = goal;
        objective.Cache = cache;
        return true;
    }

    public bool CanDeliver(EntityUid crate) => !_containers.IsEntityInContainer(crate);

    public void ShowObjective(EntityUid avatar)
    {
        if (TryComp<PirateBitrunningObjectiveComponent>(Transform(avatar).GridUid, out var objective))
            _popup.PopupEntity(Loc.GetString($"pirate-bitrunning-objective-{objective.Domain}",
                ("current", objective.Progress), ("goal", objective.Goal)), avatar, avatar, PopupType.Medium);
    }

    private void OnBossDefeated(PirateBitrunningBossDefeatedEvent args)
    {
        if (TryComp<PirateBitrunningObjectiveComponent>(args.Grid, out var objective) && objective.Goal == 1)
            Advance(objective, 1);
    }

    private void OnBrawlerState(Entity<PirateBitrunningBrawlTargetComponent> ent, ref MobStateChangedEvent args)
    {
        if (ent.Comp.Counted || args.NewMobState != MobState.Dead ||
            !TryComp<PirateBitrunningObjectiveComponent>(Transform(ent).GridUid, out var objective) ||
            objective.Domain != "island_brawl")
            return;

        ent.Comp.Counted = true;
        Advance(objective, 1);
    }

    private void OnCatch(Entity<PirateBitrunningCombatantComponent> ent, ref FishCaughtEvent args)
    {
        if (TryComp<PirateBitrunningObjectiveComponent>(Transform(ent).GridUid, out var objective) &&
            objective.Domain == "breeze_bay")
            Advance(objective, 1);
    }

    private void OnDrink(Entity<PirateBitrunningCombatantComponent> ent, ref IngestingEvent args)
    {
        if (TryComp<PirateBitrunningObjectiveComponent>(Transform(ent).GridUid, out var objective) &&
            objective.Domain == "beach_bar" && args.Split.Volume > 0 && _tags.HasTag(args.Food, Glass))
            Advance(objective, 1);
    }

    private void OnTargetState(Entity<PirateBitrunningHuntTargetComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
        {
            RemComp<PirateBitrunningOfferingComponent>(ent);
            return;
        }

        // A victim may die off the floor or on another grid. Check the rune when the body arrives.
        if (ent.Comp.RitualValue > 0)
        {
            var offering = EnsureComp<PirateBitrunningOfferingComponent>(ent);
            offering.Value = ent.Comp.RitualValue;
            TrySacrifice(ent, offering);
            return;
        }

        if (ent.Comp.Counted || !TryComp<PirateBitrunningObjectiveComponent>(Transform(ent).GridUid, out var objective) ||
            objective.Domain != "grasslands_hunt")
            return;

        ent.Comp.Counted = true;
        Advance(objective, 1);
    }

    private void OnOfferingMoved(Entity<PirateBitrunningOfferingComponent> ent, ref MoveEvent args)
        => TrySacrifice(ent, ent.Comp);

    private void TrySacrifice(EntityUid uid, PirateBitrunningOfferingComponent offering)
    {
        if (offering.Value == 0 || !TryComp<PirateBitrunningObjectiveComponent>(Transform(uid).GridUid, out var objective) ||
            objective.Domain != "heretic_hunt" || !_transform.InRange(uid, objective.Cache.Owner, 1.5f))
            return;

        var value = offering.Value;
        offering.Value = 0;
        QueueDel(uid);
        Advance(objective, value);
    }

    private void Advance(PirateBitrunningObjectiveComponent objective, int amount)
    {
        var marker = Transform(objective.Cache.Owner);
        if (marker.GridUid is not { } grid)
            return;

        objective.Progress += amount;
        var complete = objective.Progress >= objective.Goal;
        if (complete)
        {
            var cache = objective.Cache;
            if (cache.ContainedEntity is { } crate)
                _containers.Remove(crate, cache, force: true, destination: marker.Coordinates);

            _audio.PlayPvs(CompletionSound, marker.Coordinates);
            QueueDel(cache.Owner);
            RemComp<PirateBitrunningObjectiveComponent>(grid);
        }
        else if (objective.Domain == "beach_bar" && objective.Progress % 5 != 0)
            return;

        var message = complete
            ? Loc.GetString("pirate-bitrunning-objective-complete")
            : Loc.GetString("pirate-bitrunning-objective-progress", ("current", objective.Progress), ("goal", objective.Goal));

        var avatars = EntityQueryEnumerator<PirateBitrunningCombatantComponent, TransformComponent>();
        while (avatars.MoveNext(out var avatar, out _, out var xform))
        {
            if (xform.GridUid == grid)
                _popup.PopupEntity(message, avatar, avatar, complete ? PopupType.Medium : PopupType.Small);
        }
    }
}
