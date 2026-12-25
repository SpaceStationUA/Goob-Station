// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Shared._Pirate.Bitrunning;
using Effect = Content.Shared._Pirate.Bitrunning.PirateBitrunningBossEffect;
using Kind = Content.Server._Pirate.Bitrunning.PirateBitrunningBossKind;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningBossSystem
{
    // Scratch space for one telegraph. All patterns have a fixed size and at most five pending waves.
    private readonly HashSet<Vector2i> _tiles = new();

    private void Attack(EntityUid uid, PirateBitrunningBossComponent boss, Vector2 origin,
        Vector2 aim, Vector2 direction, float damage, TimeSpan now)
    {
        var angry = damage >= 0.5f;
        var delay = boss.Kind switch
        {
            Kind.AshDrake => Drake(uid, boss, origin, aim, direction, angry),
            Kind.BloodDrunkMiner => Miner(uid, boss, origin, aim, direction, now),
            Kind.Bubblegum => Bubblegum(boss, origin, aim, direction, angry),
            Kind.Colossus => Colossus(boss, origin, direction, damage),
            Kind.Hierophant => Hierophant(boss, origin, aim, damage),
            Kind.Wendigo => Wendigo(boss, origin, aim, direction, angry),
            _ => 1,
        };

        boss.NextAttack = now + TimeSpan.FromSeconds(delay);
    }

    private double Drake(EntityUid uid, PirateBitrunningBossComponent boss, Vector2 origin,
        Vector2 aim, Vector2 direction, bool angry)
    {
        switch (boss.Pattern++ % (angry ? 4 : 3))
        {
            case 0:
                Warn(boss, Effect.Fire, Rays(origin, direction, 3, 0.24f), 30, 0.8);
                break;
            case 1:
                // A swooping drake takes no damage until it lands.
                boss.Airborne = true;
                _appearance.SetData(uid, PirateBitrunningBossVisuals.Airborne, true);
                Warn(boss, Effect.Lava, Area(aim, 2), 40, 1.1, aim);
                Warn(boss, Effect.Fire, Ring(aim, 3), 20, 0.7, offset: 1.1);
                break;
            case 2:
                foreach (var avatar in _avatars)
                    AddArea(Tile(Transform(avatar).LocalPosition), 1);
                Warn(boss, Effect.Lava, Finish(), 30, 0.9);
                break;
            default:
                Spiral(boss, Effect.Fire, origin, 8, 3, 0.26f, 20);
                break;
        }

        return angry ? 1.9 : 2.5;
    }

    private double Miner(EntityUid uid, PirateBitrunningBossComponent boss, Vector2 origin,
        Vector2 aim, Vector2 direction, TimeSpan now)
    {
        if (now >= boss.NextSawChange)
        {
            boss.SawOpen = !boss.SawOpen;
            boss.NextSawChange = now + TimeSpan.FromSeconds(boss.SawOpen ? 6 : 8);
            _appearance.SetData(uid, PirateBitrunningBossVisuals.SawOpen, boss.SawOpen);
        }

        var distance = Vector2.Distance(origin, aim);
        if (distance < 2f)
        {
            var interval = boss.SawOpen ? 0.5 : 0.3;
            var tiles = Area(origin, 1);
            for (var i = 0; i < (boss.SawOpen ? 3 : 5); i++)
                Warn(boss, Effect.Saw, tiles, boss.SawOpen ? 24 : 14, interval, offset: i * interval);
        }
        else if (boss.Pattern++ % 2 == 0)
        {
            var length = MathF.Min(distance, 6f);
            Warn(boss, Effect.Charge, Rays(origin, direction, 1, 0f, length), 20, 0.4,
                origin + direction * length);
        }
        else
        {
            for (var i = -1; i <= 1; i++)
                Warn(boss, Effect.Kinetic, Rays(origin, Rotate(direction, i * 0.09f), 1, 0f),
                    18, 0.5, offset: (i + 1) * 0.2);
        }

        return 1.6;
    }

    private double Bubblegum(PirateBitrunningBossComponent boss, Vector2 origin, Vector2 aim,
        Vector2 direction, bool angry)
    {
        if (boss.ComboLeft > 0)
        {
            boss.ComboLeft--;
            var length = MathF.Min(Vector2.Distance(origin, aim), 10f);
            AddRay(origin, direction, length);
            if (angry)
            {
                // Phantom charges converge on the target from both sides.
                var side = new Vector2(-direction.Y, direction.X) * 4;
                AddRay(origin + side, Vector2.Normalize(aim - origin - side), length + 4);
                AddRay(origin - side, Vector2.Normalize(aim - origin + side), length + 4);
            }

            Warn(boss, Effect.Charge, Finish(), 30, 0.6, origin + direction * length);
            return boss.ComboLeft > 0 ? 0.85 : 1.6;
        }

        if (boss.Pattern++ % 2 == 0)
        {
            // Blood remains marked until the demon resurfaces from it.
            foreach (var avatar in _avatars)
                AddArea(Tile(Transform(avatar).LocalPosition), 1);
            var blood = Finish();
            Warn(boss, Effect.Blood, blood, 25, 0.9);
            Warn(boss, Effect.Blood, blood, 25, 1.1, aim, offset: 0.9);
            return 2.4;
        }

        boss.ComboLeft = 3;
        return 0.2;
    }

    private double Colossus(PirateBitrunningBossComponent boss, Vector2 origin, Vector2 direction, float damage)
    {
        if (damage >= 0.9f)
        {
            // Final judgement, alternating cardinal and diagonal death bolts.
            Spiral(boss, Effect.DeathBolt, origin, 8, 5, MathF.PI / 8, 25);
            return 2.6;
        }

        var enraged = damage >= 2f / 3;
        switch (boss.Pattern++ % 3)
        {
            case 0:
                Warn(boss, Effect.DeathBolt, Rays(origin, Vector2.UnitY, 8, MathF.PI / 4), 30, 0.8);
                break;
            case 1:
                Warn(boss, Effect.DeathBolt, Rays(origin, direction, 5, 0.16f), 30, 0.8);
                break;
            default:
                Spiral(boss, Effect.DeathBolt, origin, enraged ? 8 : 4, 4, 0.28f, 25);
                break;
        }

        return enraged ? 1.6 : 2.2;
    }

    private double Hierophant(PirateBitrunningBossComponent boss, Vector2 origin, Vector2 aim, float damage)
    {
        var phase = damage >= 0.8f ? 3 : damage >= 0.4f ? 2 : 1;
        if (boss.ComboLeft > 0)
        {
            // Follow the target one tile at a time. Only the next step tracks their new position.
            var step = Tile(aim) - boss.Chaser;
            boss.Chaser += new Vector2i(Math.Sign(step.X), Math.Sign(step.Y));
            Warn(boss, Effect.Blast, Area(boss.Chaser, 1), 15, 0.5);
            return --boss.ComboLeft == 0 ? 1 : 0.5;
        }

        switch (boss.Pattern++ % 4)
        {
            case 0:
                var count = phase > 1 ? 8 : 4;
                Warn(boss, Effect.Blast, Rays(aim, Vector2.UnitY, count, MathF.Tau / count), 20, 0.7);
                break;
            case 1:
                Warn(boss, Effect.Blast, Area(aim, 2), 25, 0.7, aim);
                break;
            case 2:
                boss.Chaser = Tile(origin);
                boss.ComboLeft = 3 + phase;
                return 0.1;
            default:
                for (var i = 0; i < 4; i++)
                    Warn(boss, Effect.Blast, Ring(aim, 4 - i), 20, 0.7, offset: i * 0.4);
                break;
        }

        return 2.2 - phase * 0.3;
    }

    private double Wendigo(PirateBitrunningBossComponent boss, Vector2 origin,
        Vector2 aim, Vector2 direction, bool angry)
    {
        switch (boss.Pattern++ % (angry ? 4 : 3))
        {
            case 0:
                Warn(boss, Effect.Slam, Area(aim, 2), 20, 0.85, aim);
                for (var i = 0; i < 3; i++)
                    Warn(boss, Effect.Ice, Ring(aim, i + 3), 18, 0.6, offset: 0.6 + i * 0.3);
                break;
            case 1:
                Spiral(boss, Effect.Ice, origin, 4, 4, MathF.PI / 4, 20);
                break;
            case 2:
                Spiral(boss, Effect.Ice, origin, 5, 3, 0.24f, 20);
                break;
            default:
                Warn(boss, Effect.Ice, Rays(origin, direction, 5, 0.19f), 25, 0.6);
                break;
        }

        return angry ? 1.6 : 2.3;
    }

    private void Spiral(PirateBitrunningBossComponent boss, Effect effect, Vector2 origin,
        int rays, int waves, float rotation, int damage)
    {
        for (var wave = 0; wave < waves; wave++)
        {
            var angle = wave * rotation;
            var start = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            Warn(boss, effect, Rays(origin, start, rays, MathF.Tau / rays), damage, 0.7, offset: wave * 0.4);
        }
    }

    private static Vector2 Rotate(Vector2 direction, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector2(direction.X * cos - direction.Y * sin, direction.X * sin + direction.Y * cos);
    }

    private Vector2i[] Rays(Vector2 origin, Vector2 direction, int count, float spacing, float length = CombatRange)
    {
        var start = count % 2 == 0 ? 0 : -count / 2;
        for (var i = start; i < start + count; i++)
            AddRay(origin, Rotate(direction, i * spacing), length);

        return Finish();
    }

    private void AddRay(Vector2 origin, Vector2 direction, float length)
    {
        for (var range = 0f; range < length; range += 0.5f)
            _tiles.Add(Tile(origin + direction * range));

        _tiles.Add(Tile(origin + direction * length));
    }

    private Vector2i[] Area(Vector2 center, int radius)
    {
        AddArea(Tile(center), radius);
        return Finish();
    }

    private void AddArea(Vector2i center, int radius)
    {
        for (var y = -radius; y <= radius; y++)
        for (var x = -radius; x <= radius; x++)
            _tiles.Add(center + new Vector2i(x, y));
    }

    private Vector2i[] Ring(Vector2 center, int radius)
    {
        var tile = Tile(center);
        for (var i = -radius; i <= radius; i++)
        {
            _tiles.Add(tile + new Vector2i(i, -radius));
            _tiles.Add(tile + new Vector2i(i, radius));
            _tiles.Add(tile + new Vector2i(-radius, i));
            _tiles.Add(tile + new Vector2i(radius, i));
        }

        return Finish();
    }

    private Vector2i[] Finish()
    {
        var result = _tiles.ToArray();
        _tiles.Clear();
        return result;
    }
}
