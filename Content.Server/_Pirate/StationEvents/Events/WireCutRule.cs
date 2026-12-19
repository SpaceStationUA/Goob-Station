// SPDX-License-Identifier: MIT
// Adapted from ss14Starlight/space-station-14 #7213.
using Content.Server.Silicons.StationAi;
using Content.Server.Speech;
using Content.Server.StationEvents.Events;
using Content.Server.Wires;
using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Content.Shared.VendingMachines;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(WireCutRule))]
public sealed partial class WireCutRuleComponent : Component
{
    [DataField]
    public int MinWires = 10;

    [DataField]
    public int MaxWires = 20;
}

public sealed class WireCutRule : StationEventSystem<WireCutRuleComponent>
{
    [Dependency] private readonly WiresSystem _wires = default!;

    protected override void Started(EntityUid uid, WireCutRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station))
            return;

        // Pirate: no locker wire layout. Only cut speaker and AI controls on vending machines.
        var candidates = new List<Wire>();
        var query = EntityQueryEnumerator<VendingMachineComponent, WiresComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var wires, out var xform))
        {
            if (CompOrNull<StationMemberComponent>(xform.GridUid)?.Station != station)
                continue;

            foreach (var wire in wires.WiresList)
            {
                if (!wire.IsCut && wire.Action is SpeechWireAction or AiInteractWireAction)
                    candidates.Add(wire);
            }
        }

        RobustRandom.Shuffle(candidates);
        var remaining = RobustRandom.Next(component.MinWires, component.MaxWires + 1);
        foreach (var wire in candidates)
        {
            if (!TerminatingOrDeleted(wire.Owner) && _wires.TryCutWire(uid, wire) && --remaining == 0)
                break;
        }
    }
}
