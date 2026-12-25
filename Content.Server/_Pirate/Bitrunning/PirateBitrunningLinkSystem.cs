// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;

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
        SubscribeLocalEvent<PirateByteforgeComponent, ComponentShutdown>(OnForgeShutdown);
        SubscribeLocalEvent<PirateByteforgeComponent, MoveEvent>(OnForgeMoved);
        SubscribeLocalEvent<PirateQuantumServerComponent, MoveEvent>(OnServerMoved);
    }

    internal static bool ChangedTile(in MoveEvent args)
        => args.ParentChanged || args.OldPosition.Position.Floored() != args.NewPosition.Position.Floored();

    private void OnForgeInit(Entity<PirateByteforgeComponent> ent, ref MapInitEvent args)
        => _cachedServer = null;

    private void OnForgeShutdown(Entity<PirateByteforgeComponent> ent, ref ComponentShutdown args)
        => _cachedServer = null;

    private void OnForgeMoved(Entity<PirateByteforgeComponent> ent, ref MoveEvent args)
    {
        if (ChangedTile(args))
            _cachedServer = null;
    }

    private void OnServerMoved(Entity<PirateQuantumServerComponent> ent, ref MoveEvent args)
    {
        if (_cachedServer == ent.Owner && ChangedTile(args))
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
    public EntityUid? FindForge(EntityUid server)
    {
        if (_cachedServer != server)
        {
            _nearbyForges.Clear();
            var forges = EntityQueryEnumerator<PirateByteforgeComponent>();
            while (forges.MoveNext(out var forge, out _))
            {
                if (TryGetOffset(server, forge, out var offset) && InRange(offset))
                    _nearbyForges.Add((forge, offset.LengthSquared));
            }

            _cachedServer = server;
        }

        EntityUid? output = null;
        var nearest = float.PositiveInfinity;
        foreach (var (forge, distance) in _nearbyForges)
        {
            if (distance >= nearest || TerminatingOrDeleted(forge) || EntityManager.IsQueuedForDeletion(forge) ||
                !this.IsPowered(forge, EntityManager))
                continue;

            output = forge;
            nearest = distance;
        }

        return output;
    }
}
