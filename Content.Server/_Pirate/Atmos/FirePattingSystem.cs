// SPDX-License-Identifier: MIT
// Adapted from Starlight #7663.

using Content.Server.Atmos.EntitySystems;
using Content.Server.Popups;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.IdentityManagement;
using Content.Shared._Pirate.Atmos;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Atmos;

public sealed class FirePattingSystem : EntitySystem
{
    [Dependency] private readonly FlammableSystem _flammable = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";
    private static readonly SoundSpecifier BurnSound = new SoundPathSpecifier("/Audio/Effects/lightburn.ogg");
    private static readonly SoundSpecifier PatSound = new SoundPathSpecifier("/Audio/Effects/thudswoosh.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CanBeFirePattedComponent, FirePatEvent>(OnPat);
    }

    private void OnPat(Entity<CanBeFirePattedComponent> ent, ref FirePatEvent args)
    {
        var uid = ent.Owner;
        var user = args.User;
        var patter = args.Patter;
        if (!TryComp<FlammableComponent>(uid, out var flames) || !flames.OnFire)
            return;

        if (_timing.CurTime < patter.NextPat)
            return;

        patter.NextPat = _timing.CurTime + patter.Cooldown;
        _flammable.AdjustFireStacks(uid, patter.Stacks, flames);
        _damageable.TryChangeDamage(user, new DamageSpecifier(_prototypes.Index(Heat), patter.PatDamage), true);
        _audio.PlayPvs(BurnSound, user);
        _audio.PlayPvs(PatSound, user);

        var target = Identity.Entity(uid, EntityManager);
        var others = Loc.GetString("fire-patting-others", ("user", Identity.Entity(user, EntityManager)), ("target", target));
        var self = Loc.GetString("fire-patting-target", ("target", target));
        _popup.PopupEntity(others, user, Filter.PvsExcept(user), true, PopupType.SmallCaution);
        _popup.PopupEntity(self, uid, user, PopupType.SmallCaution);
    }
}
