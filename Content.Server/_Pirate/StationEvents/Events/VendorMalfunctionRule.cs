// SPDX-License-Identifier: MIT
// Adapted from Space Wizards, space-station-14 f657bb54, VendorMalfunctionRule.

using Content.Server.Power.EntitySystems;
using Content.Server.StationEvents.Events;
using Content.Server.VendingMachines;
using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Content.Shared.VendingMachines;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(VendorMalfunctionRule))]
public sealed partial class VendorMalfunctionRuleComponent : Component
{
    [DataField(required: true)]
    public HashSet<EntProtoId> Products = new();

    public readonly Dictionary<EntityUid, int> Remaining = new();
    public TimeSpan NextCheck;
}

public sealed class VendorMalfunctionRule : StationEventSystem<VendorMalfunctionRuleComponent>
{
    [Dependency] private readonly VendingMachineSystem _vending = default!;

    protected override void Started(EntityUid uid, VendorMalfunctionRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station))
            return;

        var vendors = new List<EntityUid>();
        var query = EntityQueryEnumerator<VendingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var vendor, out var machine, out var xform))
        {
            if (machine.Broken || machine.Ejecting || !xform.Anchored ||
                CompOrNull<StationMemberComponent>(xform.GridUid)?.Station != station ||
                !this.IsPowered(vendor, EntityManager))
                continue;

            foreach (var entry in machine.Inventory.Values)
            {
                if (entry.Amount == 0 || !component.Products.Contains(entry.ID))
                    continue;

                vendors.Add(vendor);
                break;
            }
        }

        RobustRandom.Shuffle(vendors);
        var count = Math.Clamp((int) (RobustRandom.NextFloat(0.05f, 0.2f) * vendors.Count), 5, 12);
        for (var i = 0; i < Math.Min(count, vendors.Count); i++)
            component.Remaining.Add(vendors[i], RobustRandom.Next(1, 7));
    }

    protected override void ActiveTick(EntityUid uid, VendorMalfunctionRuleComponent component,
        GameRuleComponent gameRule, float frameTime)
    {
        if (Timing.CurTime < component.NextCheck)
            return;

        component.NextCheck = Timing.CurTime + TimeSpan.FromSeconds(0.25);
        foreach (var (vendor, remaining) in component.Remaining)
        {
            if (!TryComp<VendingMachineComponent>(vendor, out var machine) || machine.Broken ||
                !Transform(vendor).Anchored || !this.IsPowered(vendor, EntityManager))
            {
                component.Remaining.Remove(vendor);
                continue;
            }

            // Never replace a paid order. Use normal dispensing so stock, UI and sounds stay in sync.
            if (machine.Ejecting)
                continue;

            // Even a donut machine can hold poison. Only regular, explicitly allowed products may fly out.
            VendingMachineInventoryEntry? selected = null;
            var count = 0;
            foreach (var entry in machine.Inventory.Values)
            {
                if (entry.Amount == 0 || !component.Products.Contains(entry.ID))
                    continue;

                count++;
                if (RobustRandom.Next(count) == 0)
                    selected = entry;
            }

            if (selected != null)
                _vending.TryEjectVendorItem(vendor, InventoryType.Regular, selected.ID, true, vendComponent: machine);

            if (selected == null || remaining <= 1)
                component.Remaining.Remove(vendor);
            else
                component.Remaining[vendor] = remaining - 1;
        }

        if (component.Remaining.Count == 0)
            GameTicker.EndGameRule(uid, gameRule);
    }

    protected override void Ended(EntityUid uid, VendorMalfunctionRuleComponent component,
        GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        component.Remaining.Clear();
        base.Ended(uid, component, gameRule, args);
    }
}
