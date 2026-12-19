// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from funky-station/forky-station #164.
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Pinpointer;
using Content.Server.StationEvents.Events;
using Content.Shared.Chemistry.Components;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(UtilityLineRuptureRule))]
public sealed partial class UtilityLineRuptureRuleComponent : Component
{
    public TimeSpan RuptureTime;
    public EntityCoordinates? Target;

    // Pirate: keep the spill local, even in a tiny room.
    [DataField]
    public int SpillVolume = 100;

    [DataField]
    public List<string> PossibleReagents = ["WeldingFuel", "Acetone", "Phlogiston"];
}

public sealed class UtilityLineRuptureRule : StationEventSystem<UtilityLineRuptureRuleComponent>
{
    [Dependency] private readonly FlammableSystem _flammable = default!;
    [Dependency] private readonly NavMapSystem _navMap = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly PuddleSystem _puddles = default!;

    protected override void Started(EntityUid uid, UtilityLineRuptureRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (component.PossibleReagents.Count == 0 || !TryFindRandomTile(out _, out var station, out _, out var coords))
            return;

        var pos = _transform.ToMapCoordinates(coords);
        if (!_navMap.TryGetNearestBeacon(pos, out _, out _))
            return;

        component.Target = coords;
        component.RuptureTime = Timing.CurTime + TimeSpan.FromSeconds(10);
        var location = FormattedMessage.RemoveMarkupPermissive(_navMap.GetNearestBeaconString(pos));
        ChatSystem.DispatchStationAnnouncement(station.Value,
            Loc.GetString("pirate-utility-line-rupture", ("location", location)),
            Loc.GetString("pirate-utility-line-sender"), colorOverride: Color.FromHex("#f9a524"));
    }

    protected override void ActiveTick(EntityUid uid, UtilityLineRuptureRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        if (component.Target is not { } coords || Timing.CurTime < component.RuptureTime)
            return;

        component.Target = null;
        if (!coords.IsValid(EntityManager))
            return;

        var solution = new Solution();
        solution.AddReagent(RobustRandom.Pick(component.PossibleReagents), component.SpillVolume);
        if (!_puddles.TrySpillAt(coords, solution, out _))
            return;

        // Pirate puddles have no TileFireEvent handler. A single short-lived flame can
        // be put out with water and does not turn the surrounding atmosphere into fuel.
        var flame = SpawnAttachedTo("UtilityLineFlame", coords);
        _flammable.SetFireStacks(flame, 2f, ignite: true);
    }
}
