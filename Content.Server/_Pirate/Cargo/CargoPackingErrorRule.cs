// SPDX-License-Identifier: MIT
// Adapted from Moffstation c76ab7b2.
using System.Linq;
using Content.Server.StationEvents.Events;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.EntityTable;
using Content.Shared.GameTicking.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Cargo;

[RegisterComponent]
public sealed partial class CargoPackingErrorRuleComponent : Component
{
    [DataField(required: true)]
    public ProtoId<EntityTablePrototype> SpawnTable;
}

[RegisterComponent]
public sealed partial class CargoPackingErrorComponent : Component
{
    [DataField]
    public List<EntProtoId> Animals = new();
}

/// <summary>One pending event per crate, even when several orders arrive on the same tick.</summary>
public sealed class CargoPackingErrorRule : StationEventSystem<CargoPackingErrorRuleComponent>
{
    [Dependency] private readonly EntityTableSystem _tables = default!;

    public override void Initialize()
    {
        base.Initialize();
        // Storage already handles this event for tamper seals.
        SubscribeLocalEvent<MetaDataComponent, CargoDeliveryEvent>(OnDelivery);
        SubscribeLocalEvent<CargoPackingErrorComponent, StorageAfterOpenEvent>(OnOpen);
    }

    private void OnDelivery(Entity<MetaDataComponent> crate, ref CargoDeliveryEvent args)
    {
        if (args.Order.Account == "Medical" || !TryComp<EntityStorageComponent>(crate, out var storage) ||
            storage.Open || HasComp<CargoPackingErrorComponent>(crate))
            return;

        var rules = EntityQueryEnumerator<CargoPackingErrorRuleComponent, GameRuleComponent>();
        while (rules.MoveNext(out var uid, out var rule, out var gameRule))
        {
            if (!GameTicker.IsGameRuleActive(uid, gameRule))
                continue;

            // Spare medical supplies even when ordered from another department's budget.
            var product = args.Order.ProductId;
            if (PrototypeManager.EnumeratePrototypes<CargoProductPrototype>().Any(p =>
                    p.Product.Id == product && p.Category == "cargoproduct-category-name-medical"))
                return;

            var surprise = AddComp<CargoPackingErrorComponent>(crate);
            surprise.Animals.AddRange(_tables.GetSpawns(PrototypeManager.Index(rule.SpawnTable)));
            GameTicker.EndGameRule(uid, gameRule);
            return;
        }
    }

    private void OnOpen(Entity<CargoPackingErrorComponent> crate, ref StorageAfterOpenEvent args)
    {
        var position = Transform(crate).Coordinates;
        foreach (var animal in crate.Comp.Animals)
            Spawn(animal, position);

        crate.Comp.Animals.Clear();
        RemCompDeferred<CargoPackingErrorComponent>(crate);
    }
}
