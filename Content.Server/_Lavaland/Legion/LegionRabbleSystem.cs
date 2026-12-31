// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server.NPC.HTN;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Lavaland.Legion;
using Content.Shared.Damage.Systems;
using Content.Shared.Jittering;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Lavaland.Legion;

public sealed class LegionRabbleSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly GunSystem _gun = default!;
    [Dependency] private readonly HTNSystem _htn = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LegionRabbleComponent, DamageChangedEvent>(OnDamageChanged);
    }

    private void OnDamageChanged(Entity<LegionRabbleComponent> ent, ref DamageChangedEvent args)
    {
        if (ent.Comp.ExplodeAt != null)
            return;

        if (args.Damageable.TotalDamage.Float() < ent.Comp.HitPoints)
            return;

        StartFuse(ent);
    }

    private void StartFuse(Entity<LegionRabbleComponent> ent)
    {
        ent.Comp.ExplodeAt = _timing.CurTime + ent.Comp.FuseTime;

        _audio.PlayPvs(ent.Comp.ScreamSound, ent);
        _jitter.DoJitter(ent, ent.Comp.FuseTime, true);

        if (TryComp<HTNComponent>(ent, out var htn))
            _htn.SetHTNEnabled((ent.Owner, htn), false);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<LegionRabbleComponent>();
        while (query.MoveNext(out var uid, out var rabble))
        {
            if (rabble.ExplodeAt is not { } at || now < at)
                continue;

            Burst((uid, rabble));
        }
    }

    private void Burst(Entity<LegionRabbleComponent> ent)
    {
        var coords = Transform(ent).Coordinates;
        var comp = ent.Comp;

        comp.ExplodeAt = null;

        _audio.PlayPvs(comp.BurstSound, coords);

        Spawn(comp.Effect, coords);
        Spawn(comp.CoreProto, coords);

        var mapCoords = _transform.GetMapCoordinates(ent);
        var count = Math.Max(1, comp.ProjectileCount);
        var sector = 360f / count;
        for (var i = 0; i < count; i++)
        {
            var angle = Angle.FromDegrees(sector * i + _random.NextFloat(0f, sector));
            var projectile = Spawn(comp.ProjectileProto, mapCoords);
            _gun.ShootProjectile(projectile, angle.ToVec().Normalized(), Vector2.Zero, ent.Owner, ent.Owner, comp.ProjectileSpeed);
        }

        QueueDel(ent);
    }
}
