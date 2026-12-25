// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from AdventureTimeSS14/space_station_ADT #3616, 9db63d6362.

using System.Linq;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.StationEvents.Components;
using Content.Server.StationEvents.Events;
using Content.Shared._Pirate.Cargo;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Cargo;

[RegisterComponent]
public sealed partial class StationCategorySurgeComponent : Component
{
    public CargoCategorySurge? Surge;
}

[RegisterComponent]
public sealed partial class CargoCategorySurgeRuleComponent : Component
{
    public EntityUid? Station;
    [DataField] public int MaxCategories = 3;
    [DataField] public float ExpensiveProbability = 0.5f;
    [DataField] public int ExpensiveMinPercent = 50;
    [DataField] public int ExpensiveMaxPercent = 100;
    [DataField] public int CheapMinPercent = 25;
    [DataField] public int CheapMaxPercent = 50;
}

public sealed class CargoCategorySurgeRuleSystem : StationEventSystem<CargoCategorySurgeRuleComponent>
{
    [Dependency] private readonly CargoSystem _cargo = default!;

    protected override void Started(EntityUid uid, CargoCategorySurgeRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station, s =>
                TryComp<StationCargoOrderDatabaseComponent>(s, out var db) && db.Markets.Contains("market") &&
                !HasComp<StationCategorySurgeComponent>(s)) ||
            !TryComp<StationEventComponent>(uid, out var stationEvent) || stationEvent.EndTime is not { } endTime)
            return;

        var expensive = RobustRandom.Prob(component.ExpensiveProbability);
        var categories = new HashSet<string>();
        foreach (var product in PrototypeManager.EnumeratePrototypes<CargoProductPrototype>())
        {
            if (product.Group != "market" || product.Cost <= 0 || string.IsNullOrWhiteSpace(product.Category))
                continue;

            // Pirate: keep rescue and repair supplies affordable during an emergency.
            if (expensive && product.Category is "cargoproduct-category-name-medical" or
                "cargoproduct-category-name-emergency" or "cargoproduct-category-name-atmospherics" or
                "cargoproduct-category-name-engineering" or "cargoproduct-category-name-materials")
                continue;

            categories.Add(product.Category);
        }

        if (categories.Count == 0)
            return;

        var count = Math.Min(component.MaxCategories, RobustRandom.Next(1, categories.Count + 1));
        var pool = categories.ToList();
        var picked = new string[count];
        for (var i = 0; i < count; i++)
            picked[i] = RobustRandom.PickAndTake(pool);

        var percent = expensive
            ? RobustRandom.Next(component.ExpensiveMinPercent, component.ExpensiveMaxPercent + 1)
            : -RobustRandom.Next(component.CheapMinPercent, component.CheapMaxPercent + 1);

        component.Station = station;
        AddComp<StationCategorySurgeComponent>(station.Value).Surge = new CargoCategorySurge(picked, percent);
        _cargo.UpdateOrders(station.Value);

        var message = Loc.GetString(expensive ? "cargo-surge-announced-expensive" : "cargo-surge-announced-cheap",
            ("categories", string.Join(", ", picked.Select(id => Loc.GetString(id)))),
            ("percent", Math.Abs(percent)), ("minutes", (int) (endTime - Timing.CurTime).TotalMinutes));
        ChatSystem.DispatchStationAnnouncement(station.Value, message, Loc.GetString("cargo-surge-sender"),
            colorOverride: Color.FromHex(expensive ? "#c8323c" : "#57c84d"));
    }

    protected override void Ended(EntityUid uid, CargoCategorySurgeRuleComponent component,
        GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);
        if (component.Station is not { } station || TerminatingOrDeleted(station) ||
            !TryComp<StationCategorySurgeComponent>(station, out var active) || active.Surge is not { } surge)
            return;

        RemComp<StationCategorySurgeComponent>(station);
        _cargo.UpdateOrders(station);
        var message = Loc.GetString("cargo-surge-ended",
            ("categories", string.Join(", ", surge.Categories.Select(id => Loc.GetString(id)))));
        ChatSystem.DispatchStationAnnouncement(station, message, Loc.GetString("cargo-surge-sender"),
            colorOverride: Color.FromHex("#18abf5"));
    }
}
