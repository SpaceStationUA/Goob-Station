// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.GameTicking;

namespace Content.Server._Pirate.Bitrunning;

/// <summary>
/// Nova links a console to a cardinal neighbour and netpods and forges to the server's four-tile square.
/// </summary>
public sealed class PirateBitrunningLinkSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private const int Range = 4;
    private EntityUid? _cachedServer;
    private readonly List<(EntityUid Forge, float Distance)> _nearbyForges = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateByteforgeComponent, MapInitEvent>(OnForgeInit);
        SubscribeLocalEvent<PirateByteforgeComponent, MoveEvent>(OnForgeMoved);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args) => InvalidateForges();

    internal static bool ChangedTile(in MoveEvent args)
        => args.ParentChanged || args.OldPosition.Position.Floored() != args.NewPosition.Position.Floored();

    private void OnForgeInit(Entity<PirateByteforgeComponent> ent, ref MapInitEvent args)
        => _cachedServer = null;

    internal void InvalidateForges()
    {
        _cachedServer = null;
        _nearbyForges.Clear();
    }

    private void OnForgeMoved(Entity<PirateByteforgeComponent> ent, ref MoveEvent args)
    {
        if (ChangedTile(args))
            _cachedServer = null;
    }

    public bool Adjacent(EntityUid server, EntityUid console)
        => TryGetOffset(server, console, out var offset) && offset.LengthSquared == 1;

    public bool InRange(EntityUid server, EntityUid machine)
        => TryGetOffset(server, machine, out var offset) && InRange(offset);

    private static bool InRange(Vector2i offset)
        => offset != Vector2i.Zero && Math.Abs(offset.X) <= Range && Math.Abs(offset.Y) <= Range;

    private bool TryGetOffset(EntityUid server, EntityUid machine, out Vector2i offset)
    {
        var source = Transform(server);
        var target = Transform(machine);
        offset = default;
        if (source.GridUid == null || source.GridUid != target.GridUid)
            return false;

        offset = _transform.GetGridOrMapTilePosition(machine, target) - _transform.GetGridOrMapTilePosition(server, source);
        return true;
    }

    // One domain can be active. Cache its nearby machines, but check their power on every delivery or breach.
    public EntityUid? FindForge(EntityUid server, out bool hasNearby)
    {
        if (_cachedServer != server)
        {
            InvalidateForges();
            var forges = EntityQueryEnumerator<PirateByteforgeComponent>();
            while (forges.MoveNext(out var forge, out _))
            {
                if (TryGetOffset(server, forge, out var offset) && InRange(offset))
                    _nearbyForges.Add((forge, offset.LengthSquared));
            }

            // Do not cache an empty list: a forge can appear without changing the server's tile.
            if (_nearbyForges.Count > 0)
                _cachedServer = server;
        }

        EntityUid? output = null;
        hasNearby = false;
        var nearest = float.PositiveInfinity;
        foreach (var (forge, distance) in _nearbyForges)
        {
            if (TerminatingOrDeleted(forge) || EntityManager.IsQueuedForDeletion(forge))
                continue;

            hasNearby = true;
            if (distance >= nearest || !this.IsPowered(forge, EntityManager))
                continue;

            output = forge;
            nearest = distance;
        }

        if (!hasNearby)
            _cachedServer = null;

        return output;
    }
}
