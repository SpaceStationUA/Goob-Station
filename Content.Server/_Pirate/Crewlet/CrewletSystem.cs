// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2232.

using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Server.Instruments;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Server.Popups;
using Content.Shared._DV.Storage.Components;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Chat;
using Content.Shared.Cuffs;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Instruments;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.NameModifier.EntitySystems;
using Content.Shared.NPC.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Sprite;
using Content.Shared.SSDIndicator;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Crewlet;

public sealed partial class CrewletSystem : EntitySystem
{
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly NameModifierSystem _names = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedCuffableSystem _cuffs = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedScaleVisualsSystem _scale = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly EntProtoId Kit = "CrewletKit";

    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CrewletOwnerComponent, EntitySpokeEvent>(OnCommand);
        SubscribeLocalEvent<CrewletOwnerComponent, UserInteractHandEvent>(OnPet);
        SubscribeLocalEvent<CrewletOwnerComponent, EmoteEvent>(OnEmote);
        SubscribeLocalEvent<CrewletOwnerComponent, DidUnequipHandEvent>(OnRelease);
        SubscribeLocalEvent<CrewletComponent, DidUnequipHandEvent>(OnBallReleased);
        SubscribeLocalEvent<CrewletComponent, ComponentShutdown>(OnShutdown);
    }

    public void Bind(EntityUid host, EntityUid uid)
    {
        // Entity prototypes also contain Transform and MetaData. Only replace the faction.
        RemComp<NpcFactionMemberComponent>(uid);
        EntityManager.AddComponents(uid, _prototype.Index(Kit), removeExisting: false);
        RemComp<MindExaminableComponent>(uid);
        RemComp<PassiveDamageComponent>(uid);
        RemComp<SSDIndicatorComponent>(uid);
        RemComp<CanEnterCryostorageComponent>(uid);
        RemComp<HungerComponent>(uid);
        RemComp<ThirstComponent>(uid);

        _scale.SetSpriteScale(uid, new Vector2(0.55f));
        _physics.ScaleFixtures(uid, 0.85f);

        var fullName = _names.GetBaseName(host);
        var shortName = fullName.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        var name = shortName.Length == 0 ? fullName : shortName[0];
        _metaData.SetEntityName(uid, Loc.GetString("crewlet-name", ("name", name)));
        _metaData.SetEntityDescription(uid, Loc.GetString("crewlet-description", ("name", fullName)));

        var companion = Comp<CrewletComponent>(uid);
        companion.Host = host;
        EnsureComp<CrewletOwnerComponent>(host).Companion = uid;
        Say(uid, "crewlet-hello");
    }

    private void OnShutdown(Entity<CrewletComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent.Comp.Host)
            && TryComp<CrewletOwnerComponent>(ent.Comp.Host, out var owner)
            && owner.Companion == ent.Owner)
            RemCompDeferred<CrewletOwnerComponent>(ent.Comp.Host);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + TimeSpan.FromSeconds(0.1);
        var query = EntityQueryEnumerator<CrewletComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var companion, out var mob))
        {
            if (IsPossessed(uid))
            {
                companion.MeltAt = null;
                _steering.Unregister(uid);
                continue;
            }

            if (now >= companion.RetryDropAt)
                DropBall(uid, companion);

            if (mob.CurrentState == MobState.Dead || TerminatingOrDeleted(companion.Host))
            {
                _steering.Unregister(uid);
                DropBall(uid, companion);
                companion.MeltAt ??= now + TimeSpan.FromSeconds(10);
                if (now >= companion.MeltAt)
                {
                    ReturnItems(uid);
                    Spawn("CrewletFlicker", _transform.GetMapCoordinates(uid));
                    QueueDel(uid);
                }
                continue;
            }

            companion.MeltAt = null;
            if (mob.CurrentState != MobState.Alive || _containers.IsEntityInContainer(uid)
                || !HasComp<ActorComponent>(companion.Host)
                || _containers.IsEntityInContainer(companion.Host)
                || !_transform.GetMapCoordinates(uid).InRange(_transform.GetMapCoordinates(companion.Host), 20f))
            {
                _steering.Unregister(uid);
                DropBall(uid, companion);
                continue;
            }

            Think(uid, companion, now);
        }
    }

    private bool IsPossessed(EntityUid uid)
    {
        return HasComp<ActorComponent>(uid)
               || TryComp<MindContainerComponent>(uid, out var mind) && mind.HasMind;
    }

    private void ReturnItems(EntityUid uid)
    {
        // Leave anything players gave the crewlet behind. Its organs and innate actions stay
        // attached to the dissolving body and should never be dumped onto the floor.
        if (TryComp<CuffableComponent>(uid, out var cuffable)
            && _cuffs.TryGetAllCuffs((uid, cuffable), out var cuffs))
        {
            foreach (var cuff in new List<EntityUid>(cuffs))
                _cuffs.Uncuff(uid, null, cuff);
        }

        foreach (var held in new List<EntityUid>(_hands.EnumerateHeld(uid)))
        {
            _hands.TryDrop(uid, held, checkActionBlocker: false);

            // As in RemoveHand, free a stuck item before the hand container is deleted.
            if (_hands.IsHolding(uid, held, out var hand) && _containers.TryGetContainer(uid, hand, out var container))
                _containers.EmptyContainer(container, force: true);
        }

        var slots = _inventory.GetSlotEnumerator(uid);
        while (slots.NextItem(out _, out var slot))
            _inventory.TryUnequip(uid, slot.Name, silent: true, force: true);

        if (_containers.TryGetContainer(uid, StorageComponent.ContainerId, out var storage))
            _containers.EmptyContainer(storage, force: true);
        if (_containers.TryGetContainer(uid, MouthStorageComponent.MouthContainerId, out var mouth))
            _containers.EmptyContainer(mouth, force: true);
    }

    private void Think(EntityUid uid, CrewletComponent companion, TimeSpan now)
    {
        if (companion.StayUntil > now)
        {
            _steering.Unregister(uid);
            return;
        }

        var owner = companion.Host;
        if (companion.Fetch is { } ball && companion.RetryDropAt == null)
        {
            if (now >= companion.FetchExpires || TerminatingOrDeleted(ball))
                DropBall(uid, companion);
            else if (!_hands.IsHolding(uid, ball))
            {
                if (_containers.IsEntityInContainer(ball) || Transform(ball).Anchored
                    || !_transform.GetMapCoordinates(uid).InRange(_transform.GetMapCoordinates(ball), 7f))
                    companion.Fetch = null;
                else if (!_interaction.InRangeUnobstructed(uid, ball, 1.2f))
                {
                    Approach(uid, companion, ball, 0.8f);
                    return;
                }
                else if (!_hands.TryPickupAnyHand(uid, ball))
                    companion.Fetch = null;
            }
        }

        var range = companion.Hug || companion.Fetch != null ? 1.3f : 2f;
        if (!_interaction.InRangeUnobstructed(uid, owner, range))
        {
            Approach(uid, companion, owner, range - 0.3f);
            return;
        }

        _steering.Unregister(uid);
        DropBall(uid, companion);
        if (companion.Hug)
        {
            companion.Hug = false;
            _popup.PopupEntity(Loc.GetString("crewlet-hug", ("pet", uid), ("owner", owner)), uid);
        }

        if (companion.NextMusicCheck <= now)
        {
            companion.NextMusicCheck = now + TimeSpan.FromSeconds(3);
            if (companion.DanceBeats == 0 && HearsMusic(uid))
                Dance(companion, now);
        }

        if (companion.DanceBeats > 0 && companion.NextDanceBeat <= now)
        {
            companion.NextDanceBeat = now + TimeSpan.FromSeconds(0.7);
            _rotate.TryFaceAngle(uid, Angle.FromDegrees(--companion.DanceBeats * 90));
            if (companion.DanceBeats % 2 == 0)
                _chat.TryEmoteWithoutChat(uid, "Jump");
        }
    }

    private void Approach(EntityUid uid, CrewletComponent companion, EntityUid target, float range)
    {
        if (_timing.CurTime < companion.RetryPathAt)
            return;

        var steering = _steering.Register(uid, new EntityCoordinates(target, Vector2.Zero));
        steering.Range = range;
        if (steering.Status == SteeringStatus.NoPath)
        {
            _steering.Unregister(uid, steering);
            companion.RetryPathAt = _timing.CurTime + TimeSpan.FromSeconds(3);
        }
    }

    private void DropBall(EntityUid uid, CrewletComponent companion)
    {
        if (companion.Fetch is not { } ball || _timing.CurTime < companion.RetryDropAt)
            return;

        if (!TerminatingOrDeleted(ball) && !_hands.TryDrop(uid, ball, checkActionBlocker: false)
            && _hands.IsHolding(uid, ball))
        {
            // Glue may temporarily prevent the crewlet from letting go.
            companion.RetryDropAt = _timing.CurTime + TimeSpan.FromSeconds(1);
            return;
        }

        companion.Fetch = null;
        companion.RetryDropAt = null;
    }

    private void OnBallReleased(Entity<CrewletComponent> ent, ref DidUnequipHandEvent args)
    {
        if (ent.Comp.Fetch != args.Unequipped)
            return;

        ent.Comp.Fetch = null;
        ent.Comp.RetryDropAt = null;
    }

    private bool HearsMusic(EntityUid uid)
    {
        var origin = _transform.GetMapCoordinates(uid);
        var query = EntityQueryEnumerator<ActiveInstrumentComponent, InstrumentComponent>();
        while (query.MoveNext(out var instrument, out _, out var component))
        {
            if (component.Playing && _transform.GetMapCoordinates(instrument).InRange(origin, 8f))
                return true;
        }

        return false;
    }

    private static void Dance(CrewletComponent companion, TimeSpan now)
    {
        companion.DanceBeats = 12;
        companion.NextDanceBeat = now;
        companion.NextMusicCheck = now + TimeSpan.FromSeconds(30);
    }
}
