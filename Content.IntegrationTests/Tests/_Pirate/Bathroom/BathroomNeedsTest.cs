// SPDX-License-Identifier: AGPL-3.0-or-later

#pragma warning disable RA0002 // Tests set up the state directly.

using System.Linq;
using Content.Client._Pirate.Bathroom;
using Content.Client.Alerts;
using Content.Client.UserInterface.Systems.Alerts.Controls;
using Content.Client.UserInterface.Systems.Alerts.Widgets;
using Content.Goobstation.Shared.SecondSkin;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Botany.Components;
using Content.Server.Electrocution;
using Content.Shared._Pirate.Bathroom;
using Content.Shared.Alert;
using Content.Server.Atmos.Components;
using Content.Server.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Disposal.Unit.Events;
using Content.Shared.Drunk;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.Components;
using Content.Shared.StepTrigger.Components;
using Content.Shared.Temperature.Components;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using BathroomNeedsSystem = Content.Server._Pirate.Bathroom.BathroomNeedsSystem;

namespace Content.IntegrationTests.Tests._Pirate.Bathroom;

[TestOf(typeof(BathroomNeedsSystem))]
public sealed class BathroomNeedsTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private BathroomNeedsComponent Needs => SEntMan.GetComponent<BathroomNeedsComponent>(SPlayer);
    private BathroomNeedsSystem System => SEntMan.System<BathroomNeedsSystem>();

    public override async Task Setup()
    {
        await base.Setup();
        // The test map has no air: damage interrupts do-afters, and the cold slows down.
        await Server.WaitPost(() =>
        {
            SEntMan.RemoveComponent<BarotraumaComponent>(SPlayer);
            SEntMan.RemoveComponent<RespiratorComponent>(SPlayer);
            SEntMan.RemoveComponent<TemperatureSpeedComponent>(SPlayer);
        });
    }

    [Test]
    public async Task DrinksFillBladderAndFoodFillsBowel()
    {
        await Ingest("DrinkWaterBottleFull", 20);
        Assert.That(Needs.PendingBladder, Is.EqualTo(8).Within(0.01));
        Assert.That(Needs.PendingBowel, Is.Zero);

        await Ingest("FoodBreadPlain", 10);
        Assert.That(Needs.PendingBowel, Is.EqualTo(6).Within(0.01));

        await RunSeconds(5);
        Assert.That(Needs.Bladder, Is.GreaterThan(0.3));
        Assert.That(Needs.Bowel, Is.GreaterThan(0.3));
        Assert.That(Needs.PendingBladder, Is.LessThan(8));
    }

    [Test]
    public async Task NoHungerMeansNoBowel()
    {
        await Server.WaitPost(() => SEntMan.RemoveComponent<HungerComponent>(SPlayer));
        await SetNeeds(0, 0);
        await RunSeconds(4);
        Assert.That(Needs.Bowel, Is.Zero);
        Assert.That(Needs.Bladder, Is.GreaterThan(0));
    }

    [Test]
    public async Task OneIconShowsBothNeeds()
    {
        // The icon is there from the start, even while both needs are low.
        await SetNeeds(0, 0);
        await RunSeconds(2);
        Assert.That(IconShown());
        await Client.WaitAssertion(() =>
        {
            var alerts = UiMan.GetActiveUIWidgetOrNull<AlertsUI>();
            Assert.That(alerts, Is.Not.Null);
            Assert.That(alerts!.AlertContainer.Children.Cast<AlertControl>().Count(c => c.Alert.ID == "PirateBathroomNeeds"), Is.EqualTo(1));
        });

        await SetNeeds(60, 30);

        await Client.WaitAssertion(() =>
        {
            var proto = Client.ProtoMan.Index<AlertPrototype>("PirateBathroomNeeds");
            var tooltip = new GetAlertDescriptionEvent(proto, string.Empty);
            CEntMan.EventBus.RaiseLocalEvent(CPlayer, ref tooltip);
            Assert.That(tooltip.Description, Does.Contain("60%"));
            Assert.That(tooltip.Description, Does.Contain("30%"));

            var view = CEntMan.Spawn(proto.AlertViewEntity);
            var sprite = CEntMan.GetComponent<SpriteComponent>(view);
            var sys = CEntMan.System<SpriteSystem>();
            var ev = new UpdateAlertSpriteEvent((view, sprite), CPlayer, proto);
            CEntMan.EventBus.RaiseLocalEvent(CPlayer, ref ev);
            Assert.That(sys.LayerMapTryGet((view, sprite), BathroomAlertLayers.BladderFill, out var bladder, true));
            Assert.That(sys.LayerMapTryGet((view, sprite), BathroomAlertLayers.BowelFill, out var bowel, true));
            Assert.That(sprite[bladder].Scale.Y, Is.EqualTo(sprite[bowel].Scale.Y * 2).Within(0.01));
            CEntMan.DeleteEntity(view);
        });

        await Server.WaitPost(() =>
        {
            SEntMan.RemoveComponent<HungerComponent>(SPlayer);
            SEntMan.RemoveComponent<ThirstComponent>(SPlayer);
        });
        await RunSeconds(2);
        Assert.That(IconShown(), Is.False, "Nothing to show for a mob that never needs the toilet.");
    }

    [Test]
    public async Task StrongNeedSlowsDown()
    {
        await SetNeeds(60, 0);
        var normal = Sprint();
        await SetNeeds(80, 0);
        Assert.That(Sprint(), Is.EqualTo(normal * Needs.StrongSpeedModifier).Within(0.01));
        await SetNeeds(0, 80);
        Assert.That(Sprint(), Is.EqualTo(normal * Needs.StrongSpeedModifier).Within(0.01));
        await SetNeeds(0, 0);
        Assert.That(Sprint(), Is.EqualTo(normal).Within(0.01));
    }

    [Test]
    public async Task BladderTakesFiveSecondsAndIsRewarded()
    {
        await SpawnToilet();
        await SetNeeds(60, 0);
        var normal = Sprint();

        await Verb("bathroom-verb-bladder");
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(5)));
        await RunSeconds(6);

        Assert.That(Needs.Bladder, Is.LessThan(1));
        Assert.That(Comp<ToiletWasteComponent>().Unflushed);
        Assert.That(Sprint(), Is.EqualTo(normal * Needs.ReliefSpeedModifier).Within(0.01));

        await Server.WaitPost(() => Needs.ReliefEnd = STiming.CurTime);
        await RunSeconds(2);
        Assert.That(Sprint(), Is.EqualTo(normal).Within(0.01));
    }

    [Test]
    public async Task GoingTooEarlyIsNotRewarded()
    {
        await SpawnToilet();
        await SetNeeds(30, 0);
        await Verb("bathroom-verb-bladder");
        await RunSeconds(6);
        Assert.That(Needs.Bladder, Is.LessThan(1));
        Assert.That(Needs.Relieved, Is.False);
    }

    [Test]
    public async Task BowelNeedsSittingForFifteenSeconds()
    {
        await SpawnToilet();
        await SetNeeds(0, 60);
        await Server.WaitAssertion(() => Assert.That(GetVerb("bathroom-verb-bowel").Disabled));

        await Sit();
        await Verb("bathroom-verb-bowel");
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(15)));
        await RunSeconds(16);

        Assert.That(Needs.Bowel, Is.LessThan(1));
        Assert.That(Comp<ToiletWasteComponent>().Dung, Is.EqualTo(1));
    }

    [Test]
    public async Task StandingUpInterruptsBowel()
    {
        await SpawnToilet();
        await SetNeeds(0, 60);
        await Sit();
        await Verb("bathroom-verb-bowel");
        await RunSeconds(3);
        await Server.WaitPost(() => SEntMan.System<SharedBuckleSystem>().Unbuckle(SPlayer, SPlayer));
        await RunSeconds(1);
        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(Needs.Bowel, Is.GreaterThan(59));
    }

    [Test]
    public async Task FullBladderMakesSlipperyPuddle()
    {
        await SetNeeds(100, 0);
        await RunSeconds(2);
        Assert.That(Needs.Bladder, Is.LessThan(1));
        var (puddle, amount) = Puddle();
        Assert.That(amount, Is.GreaterThan(FixedPoint2.New(15)));
        Assert.That(SEntMan.GetComponent<StepTriggerComponent>(puddle).Active);
    }

    [Test]
    public async Task FullBowelDropsDung()
    {
        await SetNeeds(0, 100);
        await RunSeconds(2);
        Assert.That(Needs.Bowel, Is.LessThan(1));
        Assert.That(CountDung(), Is.EqualTo(1));
    }

    [Test]
    public async Task NoAccidentWhileOnTheToilet()
    {
        await SpawnToilet();
        await SetNeeds(0, 99);
        await Sit();
        await Verb("bathroom-verb-bowel");
        await SetNeeds(0, 100);
        await RunSeconds(16);
        Assert.That(CountDung(), Is.Zero);
        Assert.That(Comp<ToiletWasteComponent>().Dung, Is.EqualTo(1));
    }

    [Test]
    public async Task CloggedToiletNeedsPlunger()
    {
        await SpawnToilet();
        Comp<ToiletWasteComponent>().ClogChance = 1;
        await SetNeeds(60, 60);
        await Sit();
        await Verb("bathroom-verb-bowel");
        await RunSeconds(16);
        Assert.That(Comp<ToiletWasteComponent>().Clogged);

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetVerb("bathroom-verb-bladder").Disabled);
            Assert.That(GetVerb("bathroom-verb-flush").Disabled);
            var flush = new BeforeDisposalFlushEvent();
            SEntMan.EventBus.RaiseLocalEvent(STarget!.Value, flush);
            Assert.That(flush.Cancelled);
        });

        await Server.WaitPost(() => SEntMan.System<SharedBuckleSystem>().Unbuckle(SPlayer, SPlayer));
        await RunTicks(5);
        await InteractUsing("Plunger");
        Assert.That(Comp<ToiletWasteComponent>().Clogged, Is.False);
        // The regular plunger loot is still there for the next plunge.
        Assert.That(HasComp<Shared.Plunger.Components.PlungerUseComponent>());

        await Verb("bathroom-verb-flush");
        Assert.That(Comp<ToiletWasteComponent>().Unflushed, Is.False);
        Assert.That(Comp<ToiletWasteComponent>().Dung, Is.Zero);
    }

    [Test]
    public async Task UnflushedToiletSmells()
    {
        await SpawnToilet();
        await SetNeeds(60, 0);
        await Verb("bathroom-verb-bladder");
        await RunSeconds(8);
        var disgust = SEntMan.GetComponent<DisgustComponent>(SPlayer);
        Assert.That(disgust.Level, Is.Zero, "It must not smell right away.");

        await Server.WaitPost(() => Comp<ToiletWasteComponent>().NextSmell = STiming.CurTime);
        await RunSeconds(1);
        Assert.That(disgust.Level, Is.GreaterThan(5));

        await Verb("bathroom-verb-flush");
        await Server.WaitPost(() =>
        {
            disgust.Level = 0;
            Comp<ToiletWasteComponent>().NextSmell = STiming.CurTime;
        });
        await RunSeconds(2);
        Assert.That(disgust.Level, Is.Zero);
    }

    [Test]
    public async Task DungFromToiletFeedsPlants()
    {
        await SpawnToilet();
        await Server.WaitPost(() =>
        {
            Comp<ToiletWasteComponent>().Unflushed = true;
            Comp<ToiletWasteComponent>().Dung = 1;
        });
        await Verb("bathroom-verb-take-dung");
        Assert.That(Comp<ToiletWasteComponent>().Dung, Is.Zero);
        var dung = HandSys.GetActiveItem((SPlayer, Hands));
        Assert.That(SEntMan.GetComponent<MetaDataComponent>(dung!.Value).EntityPrototype?.ID, Is.EqualTo("PirateDung"));

        await Delete(STarget!.Value);
        await SpawnTarget("hydroponicsTray");
        await Server.WaitPost(() => Comp<PlantHolderComponent>().NutritionLevel = 10);
        await Interact();
        await RunSeconds(20);
        Assert.That(Comp<PlantHolderComponent>().NutritionLevel, Is.GreaterThan(10));
        Assert.That(SEntMan.Deleted(dung.Value));
    }

    [Test]
    public async Task UrineSampleShowsPoisonThatIsGone()
    {
        await SetNeeds(60, 0);
        await Server.WaitPost(() =>
        {
            var blood = SEntMan.System<SharedBloodstreamSystem>();
            Assert.That(blood.TryAddToBloodstream(SPlayer, new Solution("Amatoxin", 0.5)));
            Assert.That(blood.TryAddToBloodstream(SPlayer, new Solution("Nutriment", 0.5)));
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(SPlayer, "bloodstream", out _, out var left));
            Assert.That(left!.GetTotalPrototypeQuantity("Amatoxin"), Is.EqualTo(FixedPoint2.Zero));
        });

        var beaker = ToServer(await PlaceInHands("Beaker"));
        await Verb("bathroom-verb-sample", SPlayer);
        await RunSeconds(6);

        await Server.WaitAssertion(() =>
        {
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out _, out var sample));
            Assert.That(sample!.GetTotalPrototypeQuantity("PirateUrine"), Is.GreaterThan(FixedPoint2.New(10)));
            Assert.That(sample.GetTotalPrototypeQuantity("Amatoxin"), Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(sample.GetTotalPrototypeQuantity("Nutriment"), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(sample.GetTotalPrototypeQuantity("Blood"), Is.EqualTo(FixedPoint2.Zero));
        });
        Assert.That(Needs.Bladder, Is.LessThan(20));
    }

    [TestCase(30, true)]
    [TestCase(5, false)]
    public async Task StrongShockScares(int damage, bool accident)
    {
        await SetNeeds(40, 0);
        await Server.WaitPost(() =>
        {
            Needs.FrightChance = 1;
            SEntMan.System<ElectrocutionSystem>().TryDoElectrocution(SPlayer, null, damage, TimeSpan.FromSeconds(1), true, ignoreInsulation: true);
        });
        await RunSeconds(2);
        Assert.That(Needs.Bladder < 1, Is.EqualTo(accident));
    }

    [TestCase(40, true)]
    [TestCase(5, false)]
    public async Task ExplosionScares(int damage, bool accident)
    {
        await SetNeeds(40, 0);
        await Server.WaitPost(() =>
        {
            Needs.FrightChance = 1;
            var spec = new DamageSpecifier { DamageDict = { ["Blunt"] = damage } };
            var ev = new BeforeExplodeEvent(spec, "Default", new());
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, ref ev);
        });
        await RunSeconds(2);
        Assert.That(Needs.Bladder < 1, Is.EqualTo(accident));
    }

    [TestCase(300, 40, 0, true)]
    [TestCase(300, 0, 40, true)]
    [TestCase(300, 10, 10, false)]
    [TestCase(100, 40, 40, false)]
    public async Task VeryDrunkMayHaveAccident(int drunkSeconds, float bladder, float bowel, bool accident)
    {
        await SetNeeds(bladder, bowel);
        await Server.WaitPost(() =>
        {
            Needs.DrunkChance = 1;
            Needs.DrunkInterval = TimeSpan.FromSeconds(3);
            Needs.NextDrunkCheck = STiming.CurTime + Needs.DrunkInterval;
            SEntMan.System<SharedDrunkSystem>().TryApplyDrunkenness(SPlayer, TimeSpan.FromSeconds(drunkSeconds));
        });
        await RunSeconds(1);
        Assert.That(Needs.Bladder + Needs.Bowel, Is.GreaterThan(bladder + bowel - 1), "It must not happen right away.");

        await RunSeconds(6);
        Assert.That(Needs.Bladder + Needs.Bowel < 2, Is.EqualTo(accident));
        Assert.That(CountDung(), Is.EqualTo(accident && bowel > 0 ? 1 : 0));
    }

    [Test]
    public async Task LaxativeIsBrewedAndWorks()
    {
        await Server.WaitAssertion(() =>
        {
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            var beaker = SEntMan.SpawnEntity("LargeBeaker", SEntMan.GetCoordinates(TargetCoords));
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out var ent, out var mix));
            Assert.That(solutions.TryAddSolution(ent!.Value, new Solution("SodiumHydroxide", 10)));
            Assert.That(solutions.TryAddSolution(ent.Value, new Solution("SulfuricAcid", 5)));
            Assert.That(mix!.GetTotalPrototypeQuantity("PirateLaxative"), Is.EqualTo(FixedPoint2.New(15)));
            Assert.That(SEntMan.System<SharedBloodstreamSystem>().TryAddToBloodstream(SPlayer, new Solution("PirateLaxative", 10)));
        });
        await RunSeconds(25);
        // Ten units bring a person close to an accident without causing it.
        Assert.That(Needs.Bowel, Is.InRange(Needs.StrongThreshold, 95));
    }

    [Test]
    public async Task SpeciesDiffer()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Has("MobIPC"), Is.False);
            Assert.That(Has("MobSkeletonPerson"), Is.False);
            foreach (var id in new[] { "MobHuman", "MobReptilian", "MobVox", "MobDiona", "MobSlimePerson" })
            {
                Assert.That(Has(id), id);
            }

            Assert.That(Get("MobReptilian").BowelMultiplier, Is.LessThan(1));
            Assert.That(Get("MobDiona").BladderMultiplier, Is.LessThan(1));
            Assert.That(Get("MobDwarf").BladderMultiplier, Is.GreaterThan(1));
        });

        // The multiplier applies to food as well.
        await Server.WaitPost(() => Needs.BladderMultiplier = 2);
        await Ingest("DrinkWaterBottleFull", 10);
        Assert.That(Needs.PendingBladder, Is.EqualTo(8).Within(0.01));

        bool Has(string id) => ProtoMan.Index<EntityPrototype>(id).TryGetComponent<BathroomNeedsComponent>(out _, Factory);

        BathroomNeedsComponent Get(string id)
        {
            Assert.That(ProtoMan.Index<EntityPrototype>(id).TryGetComponent<BathroomNeedsComponent>(out var comp, Factory));
            return comp!;
        }
    }

    private async Task SpawnToilet()
    {
        await SpawnTarget("ToiletEmpty");
        Comp<ToiletWasteComponent>().ClogChance = 0;
    }

    private async Task SetNeeds(float bladder, float bowel)
    {
        await Server.WaitPost(() =>
        {
            System.SetNeed(SPlayer, BathroomNeed.Bladder, bladder);
            System.SetNeed(SPlayer, BathroomNeed.Bowel, bowel);
        });
        await RunTicks(5);
    }

    private async Task Ingest(string prototype, int amount)
    {
        await Server.WaitPost(() =>
        {
            var food = SEntMan.SpawnEntity(prototype, SEntMan.GetCoordinates(TargetCoords));
            var ev = new IngestingEvent(food, new Solution("Water", amount), false);
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, ref ev);
        });
    }

    private async Task Sit()
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(SPlayer, SPlayer, STarget!.Value)));
        await RunTicks(5);
    }

    private InteractionVerb GetVerb(string text, EntityUid? target = null)
    {
        var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(target ?? STarget!.Value, SPlayer, typeof(InteractionVerb));
        return (InteractionVerb) verbs.Single(v => v.Text == Loc.GetString(text));
    }

    private async Task Verb(string text, EntityUid? target = null)
    {
        await Server.WaitAssertion(() =>
        {
            var verb = GetVerb(text, target);
            Assert.That(verb.Disabled, Is.False, verb.Message);
            verb.Act!();
        });
        await RunTicks(5);
    }

    private bool IconShown() => SEntMan.System<AlertsSystem>().IsShowingAlert(SPlayer, "PirateBathroomNeeds");

    private float Sprint() => SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer).CurrentSprintSpeed;

    private int CountDung() => SEntMan.EntityQuery<ProduceComponent>()
        .Count(c => SEntMan.GetComponent<MetaDataComponent>(c.Owner).EntityPrototype?.ID == "PirateDung");

    private (EntityUid, FixedPoint2) Puddle()
    {
        var query = SEntMan.EntityQueryEnumerator<PuddleComponent>();
        var solutions = SEntMan.System<SharedSolutionContainerSystem>();
        while (query.MoveNext(out var uid, out var puddle))
        {
            if (solutions.TryGetSolution(uid, puddle.SolutionName, out _, out var solution)
                && solution.GetTotalPrototypeQuantity("PirateUrine") is var amount
                && amount > FixedPoint2.Zero)
                return (uid, amount);
        }

        Assert.Fail("No puddle");
        return default;
    }
}
