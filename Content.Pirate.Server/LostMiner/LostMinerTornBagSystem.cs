// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.LostMiner;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Pirate.Server.LostMiner;

public sealed class LostMinerTornBagSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LostMinerTornBagComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<LostMinerTornBagComponent, ActivateInWorldEvent>(OnActivate);
    }

    private void OnUseInHand(Entity<LostMinerTornBagComponent> bag, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        Tear(bag, args.User);
    }

    private void OnActivate(Entity<LostMinerTornBagComponent> bag, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        Tear(bag, args.User);
    }

    private void Tear(Entity<LostMinerTornBagComponent> bag, EntityUid user)
    {
        if (bag.Comp.Torn || TerminatingOrDeleted(bag))
            return;

        bag.Comp.Torn = true;

        var coords = Transform(user).Coordinates;

        _transform.DetachEntity(bag, Transform(bag));
        QueueDel(bag);

        if (_prototype.HasIndex(bag.Comp.Scraps))
            _hands.PickupOrDrop(user, Spawn(bag.Comp.Scraps, coords));
        else
            Log.Error($"LostMiner: немає прототипу {bag.Comp.Scraps}");

        foreach (var proto in EntitySpawnCollection.GetSpawns(bag.Comp.Items, _random))
        {
            if (proto == null || !_prototype.HasIndex<EntityPrototype>(proto))
            {
                Log.Error($"LostMiner: у сумці невідомий прототип {proto}");
                continue;
            }

            Spawn(proto, coords.Offset(_random.NextVector2(0.35f)));
        }

        _popup.PopupEntity(Loc.GetString(bag.Comp.Message), user, user, PopupType.MediumCaution);
        _audio.PlayPvs(bag.Comp.Sound, coords);
    }
}
