// SPDX-License-Identifier: AGPL-3.0-only
// Ported from AdventureTimeSS14/space_station_ADT#3847.

using Content.Shared.Atmos;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Clumsy;
using Content.Shared.EntityEffects.Effects.Solution;
using Content.Shared.Fluids;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Components;
using Content.Shared.NameModifier.EntitySystems;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Random.Helpers;
using Content.Shared.Temperature;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.FlamingDrinks;

public abstract class SharedADTFlamingDrinkSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly NameModifierSystem _nameModifier = default!;
    [Dependency] private readonly ReactiveSystem _reactive = default!;
    [Dependency] private readonly SharedPointLightSystem _light = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedPuddleSystem _puddle = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ADTFlamingDrinkComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<ADTFlamingDrinkComponent, UseInHandEvent>(OnUseInHand, before: [typeof(IngestionSystem)]);
        SubscribeLocalEvent<ADTFlamingDrinkComponent, AfterInteractEvent>(OnAfterInteract, before: [typeof(IngestionSystem)]);
        SubscribeLocalEvent<ADTFlamingDrinkComponent, SolutionChangedEvent>(OnSolutionChanged);
        SubscribeLocalEvent<ADTFlamingDrinkComponent, TileFireEvent>(OnTileFire);
        SubscribeLocalEvent<ADTFlamingDrinkComponent, IsHotEvent>(OnIsHot);
        SubscribeLocalEvent<ADTFlamingDrinkComponent, RefreshNameModifiersEvent>(OnRefreshName);
    }

    private void OnInteractUsing(Entity<ADTFlamingDrinkComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || ent.Comp.Lit)
            return;

        var isHot = new IsHotEvent();
        RaiseLocalEvent(args.Used, isHot);

        if (isHot.IsHot)
            args.Handled = TryLight(ent);
    }

    private void OnUseInHand(Entity<ADTFlamingDrinkComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !ent.Comp.Lit)
            return;

        args.Handled = true;

        if (TryClumsySpill(ent, args.User))
            return;

        SetLit(ent, false);
        _popup.PopupPredicted(
            Loc.GetString("adt-flaming-drink-cover-self"),
            Loc.GetString("adt-flaming-drink-cover-others", ("user", Identity.Entity(args.User, EntityManager))),
            args.User,
            args.User);
    }

    private void OnAfterInteract(Entity<ADTFlamingDrinkComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || !ent.Comp.Lit || !HasComp<MobStateComponent>(args.Target))
            return;

        args.Handled = TryClumsySpill(ent, args.User);
    }

    private void OnSolutionChanged(Entity<ADTFlamingDrinkComponent> ent, ref SolutionChangedEvent args)
    {
        if (_timing.ApplyingState || !ent.Comp.Lit || CanBurn(ent))
            return;

        SetLit(ent, false);
        _popup.PopupEntity(Loc.GetString("adt-flaming-drink-out"), ent);
    }

    private void OnTileFire(Entity<ADTFlamingDrinkComponent> ent, ref TileFireEvent args)
    {
        TryLight(ent);
    }

    private void OnIsHot(Entity<ADTFlamingDrinkComponent> ent, ref IsHotEvent args)
    {
        args.IsHot |= ent.Comp.Lit;
    }

    private void OnRefreshName(Entity<ADTFlamingDrinkComponent> ent, ref RefreshNameModifiersEvent args)
    {
        if (ent.Comp.Lit)
            args.AddModifier("adt-flaming-drink-name");
    }

    private bool TryLight(Entity<ADTFlamingDrinkComponent> ent)
    {
        if (ent.Comp.Lit || !CanBurn(ent))
            return false;

        SetLit(ent, true);
        _popup.PopupEntity(Loc.GetString("adt-flaming-drink-lit"), ent);
        return true;
    }

    private bool CanBurn(Entity<ADTFlamingDrinkComponent> ent)
    {
        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.Solution, out _, out var solution) || solution.Volume < ent.Comp.MinVolume)
            return false;

        return GetAlcohol(ent.Comp, solution) >= solution.Volume.Float() * ent.Comp.MinStrength;
    }

    private float GetAlcohol(ADTFlamingDrinkComponent drink, Solution solution)
    {
        var alcohol = 0f;
        foreach (var (reagent, quantity) in solution.Contents)
        {
            if (reagent.Prototype == drink.Alcohol)
            {
                alcohol += quantity.Float();
                continue;
            }

            // Pirate uses AdjustReagent per metabolic cycle instead of ADT's metabolite ratios.
            if (!ProtoMan.TryIndex(reagent.Prototype, out var proto)
                || proto.Metabolisms == null
                || !proto.Metabolisms.TryGetValue(drink.AlcoholGroup, out var group)
                || group.MetabolismRate <= 0)
                continue;

            foreach (var effect in group.Effects)
            {
                if (effect is AdjustReagent adjust && adjust.Reagent == drink.Alcohol && adjust.Amount > 0)
                    alcohol += quantity.Float() * (adjust.Amount.Float() / group.MetabolismRate.Float());
            }
        }

        return alcohol;
    }

    private bool TryClumsySpill(Entity<ADTFlamingDrinkComponent> ent, EntityUid user)
    {
        if (!HasComp<ClumsyComponent>(user))
            return false;

        if (!SharedRandomExtensions.PredictedProb(_timing, ent.Comp.ClumsySpillChance, GetNetEntity(ent), GetNetEntity(user)))
            return false;

        SetLit(ent, false);
        _popup.PopupPredicted(
            Loc.GetString("adt-flaming-drink-spill-self"),
            Loc.GetString("adt-flaming-drink-spill-others", ("user", Identity.Entity(user, EntityManager))),
            user,
            user,
            PopupType.MediumCaution);

        if (_net.IsClient || !_solution.TryGetSolution(ent.Owner, ent.Comp.Solution, out var soln, out var solution))
            return true;

        var spilled = _solution.SplitSolution(soln.Value, solution.Volume);
        _reactive.DoEntityReaction(user, spilled, ReactionMethod.Touch);
        _puddle.TrySpillAt(user, spilled, out _);
        IgniteUser(ent, user);
        return true;
    }

    private void SetLit(Entity<ADTFlamingDrinkComponent> ent, bool lit)
    {
        ent.Comp.Lit = lit;
        Dirty(ent);
        UpdateFlame(ent);

        if (_net.IsClient)
            return;

        _nameModifier.RefreshNameModifiers(ent.Owner);

        var light = _light.EnsureLight(ent);
        _light.SetColor(ent, ent.Comp.LightColor, light);
        _light.SetRadius(ent, ent.Comp.LightRadius, light);
        _light.SetEnergy(ent, ent.Comp.LightEnergy, light);
        _light.SetCastShadows(ent, false, light);
        _light.SetEnabled(ent, lit, light);
    }

    protected virtual void UpdateFlame(Entity<ADTFlamingDrinkComponent> ent)
    {
    }

    protected virtual void IgniteUser(Entity<ADTFlamingDrinkComponent> ent, EntityUid user)
    {
    }
}
