// SPDX-FileCopyrightText: Trauma Station contributors
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Robust.Shared.Audio;

namespace Content.Server.Light.EntitySystems;

/// <summary>Trauma Station's area pickup, using Pirate's normal bulb insertion checks.</summary>
public sealed partial class LightReplacerSystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    private readonly HashSet<Entity<LightBulbComponent>> _bulbs = new();
    private static readonly SoundSpecifier PickupSound = new SoundPathSpecifier("/Audio/Effects/trashbag1.ogg");

    private bool TryPickUpNearbyBulbs(Entity<LightReplacerComponent> ent, AfterInteractEvent args)
    {
        if (args.Target is { } target && (!HasComp<LightBulbComponent>(target) || _container.IsEntityInContainer(target)))
            return false;

        _bulbs.Clear();
        _lookup.GetEntitiesInRange(args.ClickLocation, 1.25f, _bulbs, LookupFlags.Dynamic | LookupFlags.Sundries);
        if (_bulbs.Count < 2)
            return false; // Keep single bulb, fixture and box interactions unchanged.

        var count = 0;
        foreach (var (uid, bulb) in _bulbs)
        {
            if (bulb.State != LightBulbState.Normal || _container.IsEntityInContainer(uid)
                || !_interaction.InRangeUnobstructed(args.User, uid))
                continue;

            if (TryInsertBulb(ent.Owner, uid, args.User, replacer: ent.Comp, bulb: bulb))
                count++;
        }

        if (count == 0)
            return false;

        _audio.PlayPvs(PickupSound, ent.Owner);
        _popupSystem.PopupEntity(Loc.GetString("pirate-light-replacer-pickup", ("count", count)), ent.Owner, args.User);
        return true;
    }
}
