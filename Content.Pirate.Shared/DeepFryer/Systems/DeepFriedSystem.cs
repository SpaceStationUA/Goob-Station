// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6

using Content.Shared.NameModifier.EntitySystems;

using Content.Shared.Examine;
using Content.Shared.Nutrition.EntitySystems;
using Content.Pirate.Shared.DeepFryer.Components;

namespace Content.Pirate.Shared.DeepFryer.Systems;

public sealed partial class DeepFriedSystem : EntitySystem
{
    private const string Flavor = "DeepFried";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DeepFriedComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<DeepFriedComponent, RefreshNameModifiersEvent>(OnRefreshName);
        SubscribeLocalEvent<DeepFriedComponent, FlavorProfileModificationEvent>(OnFlavorMod);
    }

    private void OnRefreshName(Entity<DeepFriedComponent> ent, ref RefreshNameModifiersEvent args)
    {
        args.AddModifier("deep-fried-item");
    }

    private void OnExamined(Entity<DeepFriedComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("deep-fried-examine"));
    }

    private void OnFlavorMod(Entity<DeepFriedComponent> ent, ref FlavorProfileModificationEvent args)
    {
        args.Flavors.Add(Flavor);
    }
}
