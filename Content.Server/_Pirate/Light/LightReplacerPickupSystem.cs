// SPDX-FileCopyrightText: Trauma Station contributors
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Light.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.Light;

/// <summary>Trauma Station's area pickup, using Pirate's normal bulb insertion checks.</summary>
public sealed class LightReplacerPickupSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly LightReplacerSystem _replacer = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private readonly HashSet<Entity<LightBulbComponent>> _bulbs = new();
    private static readonly SoundSpecifier PickupSound = new SoundPathSpecifier("/Audio/Effects/trashbag1.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LightReplacerComponent, AfterInteractEvent>(OnAfterInteract,
            before: [typeof(LightReplacerSystem)]);
    }

    private void OnAfterInteract(Entity<LightReplacerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach ||
            args.Target is { } target && (!HasComp<LightBulbComponent>(target) || _containers.IsEntityInContainer(target)))
            return;

        _bulbs.Clear();
        _lookup.GetEntitiesInRange(args.ClickLocation, 1.25f, _bulbs, LookupFlags.Dynamic | LookupFlags.Sundries);
        if (_bulbs.Count < 2)
            return; // Keep single bulb, fixture and box interactions unchanged.

        var count = 0;
        foreach (var (uid, bulb) in _bulbs)
        {
            if (bulb.State != LightBulbState.Normal || _containers.IsEntityInContainer(uid)
                || !_interaction.InRangeUnobstructed(args.User, uid))
                continue;

            if (_replacer.TryInsertBulb(ent.Owner, uid, args.User, replacer: ent.Comp, bulb: bulb))
                count++;
        }

        if (count == 0)
            return;

        args.Handled = true;
        _audio.PlayPvs(PickupSound, ent.Owner);
        _popup.PopupEntity(Loc.GetString("pirate-light-replacer-pickup", ("count", count)), ent.Owner, args.User);
    }
}
