using System;
using Content.Shared._Pirate.Sauna;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.IdentityManagement;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Sauna;

public sealed class SaunaOvenSystem : EntitySystem
{
    private const string WaterId = "Water";

    [Dependency] private readonly AtmosphereSystem _atmos = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedPointLightSystem _light = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly SharedStackSystem _stack = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SaunaOvenComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SaunaOvenComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<SaunaOvenComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<SaunaOvenComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<SaunaOvenComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
    }

    private void OnMapInit(Entity<SaunaOvenComponent> ent, ref MapInitEvent args)
    {
        UpdateVisuals(ent);
    }

    private void OnExamined(Entity<SaunaOvenComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(ent.Comp.Water > 0 ? "sauna-oven-examine-rocks-wet" : "sauna-oven-examine-rocks-dry"));
        args.PushMarkup(Loc.GetString(ent.Comp.Fuel > 0 ? "sauna-oven-examine-fuel" : "sauna-oven-examine-no-fuel"));
        args.PushMarkup(Loc.GetString("sauna-oven-examine-temperature", ("temp", ToCelsius(ent.Comp.TargetTemperature))));
    }

    private void OnGetVerbs(Entity<SaunaOvenComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        var user = args.User;
        var oven = ent.Comp;
        var step = (int) oven.TemperatureStep;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("sauna-oven-verb-temp-up", ("step", step)),
            Category = null,
            Priority = 2,
            Disabled = oven.TargetTemperature >= oven.MaxTemperature,
            Act = () => ChangeTemperature(ent, user, oven.TemperatureStep),
        });

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("sauna-oven-verb-temp-down", ("step", step)),
            Priority = 1,
            Disabled = oven.TargetTemperature <= oven.MinTemperature,
            Act = () => ChangeTemperature(ent, user, -oven.TemperatureStep),
        });
    }

    private void ChangeTemperature(Entity<SaunaOvenComponent> ent, EntityUid user, float delta)
    {
        var oven = ent.Comp;
        oven.TargetTemperature = Math.Clamp(oven.TargetTemperature + delta, oven.MinTemperature, oven.MaxTemperature);
        _popup.PopupEntity(
            Loc.GetString("sauna-oven-temp-set", ("temp", ToCelsius(oven.TargetTemperature))),
            ent,
            user);
    }

    private static int ToCelsius(float kelvin)
    {
        return (int) MathF.Round(kelvin - Atmospherics.T0C);
    }

    private void OnActivate(Entity<SaunaOvenComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;
        var user = args.User;

        if (ent.Comp.Lit)
        {
            SetLit(ent, false);
            PopupBoth(ent, user, "sauna-oven-turn-off-self", "sauna-oven-turn-off-others");
        }
        else if (ent.Comp.Fuel <= 0)
        {
            _popup.PopupEntity(Loc.GetString("sauna-oven-no-fuel-popup"), ent, user);
        }
        else if (ent.Comp.RequireWaterToLight && ent.Comp.Water <= 0)
        {
            _popup.PopupEntity(Loc.GetString("sauna-oven-needs-water"), ent, user);
        }
        else
        {
            SetLit(ent, true);
            PopupBoth(ent, user, "sauna-oven-turn-on-self", "sauna-oven-turn-on-others");
        }
    }

    private void OnInteractUsing(Entity<SaunaOvenComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        var used = args.Used;
        var user = args.User;
        var oven = ent.Comp;

        // Stacks of wood: only as many items as fit into the remaining fuel capacity
        if (TryComp<StackComponent>(used, out var stack)
            && oven.StackFuel.TryGetValue(stack.StackTypeId, out var perItem)
            && perItem > 0)
        {
            args.Handled = true;

            var free = oven.MaxFuel - oven.Fuel;
            var count = Math.Min(stack.Count, free / perItem);
            if (count <= 0)
            {
                _popup.PopupEntity(Loc.GetString("sauna-oven-full"), ent, user);
                return;
            }

            // TryUse removes only "count" items and deletes the stack if it becomes empty
            if (!_stack.TryUse((used, stack), count))
                return;

            oven.Fuel += perItem * count;
            PopupBoth(ent, user, "sauna-oven-add-fuel-self", "sauna-oven-add-fuel-others");
            return;
        }

        // Paper
        if (HasComp<PaperComponent>(used))
        {
            args.Handled = true;

            if (oven.MaxFuel - oven.Fuel < oven.PaperFuel)
            {
                _popup.PopupEntity(Loc.GetString("sauna-oven-full"), ent, user);
                return;
            }

            oven.Fuel += oven.PaperFuel;
            QueueDel(used);
            PopupBoth(ent, user, "sauna-oven-add-paper-self", "sauna-oven-add-paper-others");
            return;
        }

        // Water from any open container with a drainable solution
        if (_solution.TryGetDrainableSolution(used, out var soln, out var solution))
        {
            args.Handled = true;

            if (_openable.IsClosed(used, user))
                return;

            // Only whole units are taken, so what is removed equals what is credited
            var units = Math.Min(solution.GetTotalPrototypeQuantity(WaterId).Int(), oven.PourAmount);
            if (units <= 0)
            {
                _popup.PopupEntity(Loc.GetString("sauna-oven-no-water"), ent, user);
                return;
            }

            _solution.RemoveReagent(soln.Value, WaterId, FixedPoint2.New(units));
            oven.Water += units * oven.WaterTicksPerUnit;
            PopupBoth(ent, user, "sauna-oven-pour-water-self", "sauna-oven-pour-water-others");
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<SaunaOvenComponent>();
        while (query.MoveNext(out var uid, out var oven))
        {
            if (!oven.Lit || curTime < oven.NextUpdate)
                continue;

            oven.NextUpdate = curTime + oven.UpdateDelay;

            if (oven.Water > 0)
            {
                oven.Water--;
                EmitSteam(uid, oven);
            }

            oven.Fuel--;
            if (oven.Fuel <= 0)
            {
                oven.Fuel = 0;
                SetLit((uid, oven), false);
            }
            else if (oven.StopWithoutWater && oven.Water <= 0)
            {
                SetLit((uid, oven), false);
                _popup.PopupEntity(Loc.GetString("sauna-oven-dried-out"), uid, Filter.Pvs(uid), true);
            }
        }
    }

    private void EmitSteam(EntityUid uid, SaunaOvenComponent oven)
    {
        var mixture = _atmos.GetContainingMixture(uid, excite: true);
        if (mixture == null || mixture.Pressure >= oven.MaxPressure)
            return;

        var steam = new GasMixture { Temperature = oven.TargetTemperature };
        steam.AdjustMoles(Gas.WaterVapor, oven.SteamMoles);
        _atmos.Merge(mixture, steam);
    }

    private void SetLit(Entity<SaunaOvenComponent> ent, bool lit)
    {
        ent.Comp.Lit = lit;
        if (lit)
            ent.Comp.NextUpdate = _timing.CurTime + ent.Comp.UpdateDelay;
        UpdateVisuals(ent);
    }

    private void UpdateVisuals(Entity<SaunaOvenComponent> ent)
    {
        _appearance.SetData(ent, SaunaOvenVisuals.Lit, ent.Comp.Lit);
        _light.SetEnabled(ent, ent.Comp.Lit);
    }

    private void PopupBoth(EntityUid oven, EntityUid user, string selfKey, string othersKey)
    {
        _popup.PopupEntity(Loc.GetString(selfKey), oven, user);
        _popup.PopupEntity(
            Loc.GetString(othersKey, ("user", Identity.Entity(user, EntityManager))),
            oven,
            Filter.PvsExcept(user),
            true);
    }
}
