using Content.Server._DV.Feroxi;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._Pirate.Feroxi;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.EntityEffects.Effects.Body;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Feroxi;

/// <summary>
/// Hydrates a Feroxi wearing a water bowl and cracks the bowl on head hits.
/// </summary>
public sealed class FeroxiWaterBowlSystem : EntitySystem
{
    private static readonly ProtoId<DamageGroupPrototype> BruteGroup = "Brute";
    private static readonly ProtoId<DamageTypePrototype> SlashType = "Slash";

    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedToolSystem _tool = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly StomachSystem _stomach = default!;
    [Dependency] private readonly IngestionSystem _ingestion = default!;
    [Dependency] private readonly ReactiveSystem _reactive = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly MetabolizerSystem _metabolizer = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FeroxiWaterBowlComponent, InventoryRelayedEvent<DamageModifyEvent>>(OnRelayDamageModify);
        SubscribeLocalEvent<FeroxiWaterBowlComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<FeroxiWaterBowlComponent, FeroxiWaterBowlRepairDoAfterEvent>(OnRepairDoAfter);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<FeroxiWaterBowlComponent>();

        while (query.MoveNext(out var uid, out var bowl))
        {
            if (bowl.Cracked || now < bowl.NextUpdate)
                continue;

            bowl.NextUpdate = now + bowl.UpdateInterval;

            if (!_inventory.TryGetContainingEntity(uid, out var wearerUid) ||
                !_inventory.TryGetContainingSlot(uid, out var slot) ||
                (slot.SlotFlags & SlotFlags.HEAD) == 0)
            {
                continue;
            }

            var wearer = wearerUid.Value;

            if (!HasComp<FeroxiDehydrateComponent>(wearer) ||
                !TryComp<ThirstComponent>(wearer, out var thirst))
            {
                continue;
            }

            var missingThirst = thirst.ThirstThresholds[bowl.TargetThreshold] - thirst.CurrentThirst;
            if (missingThirst <= 0f)
                continue;

            if (!_solution.TryGetSolution(uid, bowl.Solution, out var solutionEntity, out var solution) ||
                solution.Volume <= FixedPoint2.Zero)
                continue;

            if (!TryComp<BodyComponent>(wearer, out var body) ||
                !_body.TryGetBodyOrganEntityComps<StomachComponent>((wearer, body), out var stomachs))
            {
                continue;
            }

            if (!TryComp<BloodstreamComponent>(wearer, out var bloodstream) ||
                !_solution.TryGetSolution(wearer, bloodstream.BloodSolutionName, out var bloodSolution) ||
                !_body.TryGetBodyOrganEntityComps<MetabolizerComponent>((wearer, body), out var metabolizers))
            {
                continue;
            }

            // Find a stomach with free space and remember how much thirst the liquid in it will give.
            StomachComponent? bestStomach = null;
            EntityUid? bestStomachUid = null;
            var bestSpace = FixedPoint2.Zero;
            var pendingThirst = 0f;

            foreach (var organ in stomachs)
            {
                if (!_solution.ResolveSolution(organ.Owner, StomachSystem.DefaultSolutionName, ref organ.Comp1.Solution, out var stomachSol))
                    continue;

                var space = stomachSol.AvailableVolume;
                if (space > bestSpace)
                {
                    bestStomach = organ.Comp1;
                    bestStomachUid = organ.Owner;
                    bestSpace = space;
                }

                pendingThirst += GetThirstRestore(stomachSol, wearer, metabolizers, bloodSolution.Value, bloodstream.BloodSolutionName);
            }

            // The liquid already in the stomach will quench this thirst by itself.
            if (bestStomachUid == null || pendingThirst >= missingThirst)
                continue;

            // Apply the same chemical checks as normal drinking before removing any liquid.
            if (!_ingestion.HasMouthAvailable(wearer, wearer) ||
                !_ingestion.CanIngestChemicals(wearer, wearer, solution))
                continue;

            // Any liquid works, not only water. Sip it slowly and put it into the stomach.
            var toDrink = FixedPoint2.Min(FixedPoint2.Min(bowl.SipAmount, solution.Volume), bestSpace);
            if (toDrink <= FixedPoint2.Zero)
                continue;

            var split = _solution.SplitSolution(solutionEntity.Value, toDrink);
            if (split.Volume <= FixedPoint2.Zero)
                continue;

            _reactive.DoEntityReaction(wearer, split, ReactionMethod.Ingestion);
            _stomach.TryTransferSolution(bestStomachUid.Value, split, bestStomach);
        }
    }

    /// <summary>
    /// How much thirst the reagents in a solution will restore when metabolized.
    /// </summary>
    private float GetThirstRestore(
        Solution solution,
        EntityUid wearer,
        List<Entity<MetabolizerComponent, OrganComponent>> metabolizers,
        Entity<SolutionComponent> bloodSolution,
        string bloodSolutionName)
    {
        var total = 0f;
        foreach (var reagent in solution.Contents)
        {
            if (!_prototypes.TryIndex(reagent.Reagent.Prototype, out ReagentPrototype? proto) || proto.Metabolisms == null)
                continue;

            foreach (var (group, entry) in proto.Metabolisms)
            {
                // Find an organ of this wearer that will metabolize this group from the bloodstream.
                Entity<MetabolizerComponent, OrganComponent>? metabolizingOrgan = null;
                foreach (var organ in metabolizers)
                {
                    if (!organ.Comp1.SolutionOnBody ||
                        organ.Comp1.SolutionName != bloodSolutionName ||
                        organ.Comp1.MetabolismGroups == null)
                    {
                        continue;
                    }

                    foreach (var metabolismGroup in organ.Comp1.MetabolismGroups)
                    {
                        if (metabolismGroup.Id == group && metabolismGroup.MetabolismRateModifier > FixedPoint2.Zero)
                        {
                            metabolizingOrgan = organ;
                            break;
                        }
                    }

                    if (metabolizingOrgan != null)
                        break;
                }

                if (metabolizingOrgan == null)
                    continue;

                foreach (var effect in entry.Effects)
                {
                    if (effect is not SatiateThirst satiate)
                        continue;

                    // Only count effects that will actually apply to this wearer.
                    if (satiate.Probability < 1f ||
                        (satiate.Conditions != null &&
                         !_metabolizer.CanMetabolizeEffect(wearer,
                             metabolizingOrgan.Value.Owner,
                             bloodSolution,
                             satiate.Conditions)))
                    {
                        continue;
                    }

                    total += reagent.Quantity.Float() * satiate.Factor / entry.MetabolismRate.Float();
                }
            }
        }

        return total;
    }

    private void OnRelayDamageModify(EntityUid uid, FeroxiWaterBowlComponent component, InventoryRelayedEvent<DamageModifyEvent> args)
    {
        if (component.Cracked)
            return;

        if (args.Args.TargetPart == null ||
            (args.Args.TargetPart.Value & TargetBodyPart.Head) == 0)
        {
            return;
        }

        // Only real physical hits crack it, not asphyxiation or other internal damage.
        var bruteGroup = _prototypes.Index(BruteGroup);
        if (!args.Args.Damage.TryGetDamageInGroup(bruteGroup, out var bruteDamage) ||
            bruteDamage <= FixedPoint2.Zero)
        {
            return;
        }

        Crack((uid, component), args.Owner);
    }

    private void OnInteractUsing(Entity<FeroxiWaterBowlComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !ent.Comp.Cracked || _doAfter.IsRunning(ent.Comp.Repair))
            return;

        // A previous tool may have disappeared. Instant repairs finish inside UseTool.
        ent.Comp.Repair = null;
        var started = _tool.UseTool(
            args.Used,
            args.User,
            ent.Owner,
            TimeSpan.FromSeconds(ent.Comp.RepairDelay),
            new[] { ent.Comp.RepairToolQuality },
            new FeroxiWaterBowlRepairDoAfterEvent(ent.Comp.CrackSerial),
            out var id,
            ent.Comp.RepairFuelCost);

        if (!started)
            return;

        args.Handled = true;
        if (_doAfter.IsRunning(id))
            ent.Comp.Repair = id;
    }

    private void OnRepairDoAfter(Entity<FeroxiWaterBowlComponent> ent, ref FeroxiWaterBowlRepairDoAfterEvent args)
    {
        if (ent.Comp.Repair is { } repair && repair != args.DoAfter.Id)
            return;

        ent.Comp.Repair = null;

        if (args.Cancelled || args.Handled || !ent.Comp.Cracked || args.CrackSerial != ent.Comp.CrackSerial)
            return;

        ent.Comp.Cracked = false;
        _metaData.SetEntityName(ent.Owner, Loc.GetString("ent-ClothingHeadFeroxiWaterBowl"));
        _metaData.SetEntityDescription(ent.Owner, Loc.GetString("ent-ClothingHeadFeroxiWaterBowl.desc"));
        _popup.PopupEntity(Loc.GetString("feroxi-water-bowl-repaired"), ent.Owner, args.User);
        args.Handled = true;
    }

    private void Crack(Entity<FeroxiWaterBowlComponent> ent, EntityUid wearer)
    {
        ent.Comp.Cracked = true;
        ent.Comp.CrackSerial++;

        _audio.PlayPvs(ent.Comp.CrackSound, ent.Owner);
        _metaData.SetEntityName(ent.Owner, Loc.GetString("feroxi-water-bowl-cracked-name"));
        _metaData.SetEntityDescription(ent.Owner, Loc.GetString("feroxi-water-bowl-cracked-desc"));

        if (!Exists(wearer))
            return;

        _popup.PopupEntity(Loc.GetString("feroxi-water-bowl-cracked"), wearer, wearer);

        var slash = new DamageSpecifier(_prototypes.Index(SlashType), ent.Comp.CrackSlashDamage);
        _damageable.TryChangeDamage(
            wearer,
            slash,
            ignoreResistances: false,
            interruptsDoAfters: true,
            origin: ent.Owner,
            targetPart: TargetBodyPart.Head);
    }
}
