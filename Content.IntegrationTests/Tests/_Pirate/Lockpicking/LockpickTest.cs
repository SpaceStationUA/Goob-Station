// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Lockpicking;
using Content.Server.Radio;
using Content.Shared._Pirate.Lockpicking;
using Content.Shared.Access.Components;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Stacks;
using Content.Shared.Storage.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Lockpicking;

[TestOf(typeof(LockpickSystem))]
public sealed class LockpickTest : InteractionTest
{
    private const string Basic = "LockpickBasic";
    private const string Electronic = "LockpickElectronic";

    [Test]
    public async Task BasicLockpickSurvivesSuccess()
    {
        await SpawnTarget("LockerEngineer");
        var pick = await HoldLockpick(Basic, 1f);

        await Interact();

        Assert.That(IsTargetLocked(), Is.False);
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick), Is.False);
        Assert.That(SEntMan.GetComponent<LockpickableComponent>(STarget!.Value).HasTraces, Is.False);
    }

    [Test]
    public async Task BasicLockpickBreaksOnFailure()
    {
        await SpawnTarget("LockerEngineer");
        var pick = await HoldLockpick(Basic, 0f);

        await Interact();

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.Deleted(pick));
    }

    [TestCase(1f)]
    [TestCase(0f)]
    public async Task ElectronicLockpickIsUsedUpAndLeavesTraces(float chance)
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var pick = await HoldLockpick(Electronic, chance);

        await Interact();

        Assert.That(IsTargetLocked(), Is.EqualTo(chance == 0f));
        Assert.That(SEntMan.Deleted(pick));
        await Server.WaitAssertion(() =>
        {
            var text = SEntMan.System<ExamineSystemShared>().GetExamineText(STarget!.Value, SPlayer).ToString();
            Assert.That(text, Does.Contain(Loc.GetString("lockpick-traces").Split(']')[1].Split('[')[0]));
        });
    }

    [TestCase(Basic, "LockerHeadOfPersonnel")]
    [TestCase(Basic, "LockerCaptain")]
    [TestCase(Basic, "LockerSecurity")]
    [TestCase(Electronic, "LockerWarden")]
    [TestCase(Electronic, "GunSafeBaseSecure")]
    [TestCase(Electronic, "CrateWeaponSecure")]
    [TestCase(Electronic, "CrateParticleDecelerators")]
    [TestCase(Electronic, "LockerSyndicatePersonal")]
    public async Task TooComplexLockIsNotPicked(string lockpick, string locker)
    {
        await SpawnTarget(locker);
        await Server.WaitPost(() => SEntMan.System<LockSystem>().Lock(STarget!.Value, null));
        var pick = await HoldLockpick(lockpick, 1f);

        await Interact(awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.EntityExists(pick));
    }

    [Test]
    public async Task InterruptedAttemptCostsNothing()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var pick = await HoldLockpick(Electronic, 1f);

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Not.Empty);
        Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick));
        await CancelDoAfters();
        await RunTicks(5);

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick), Is.False);
    }

    [Test]
    public async Task OneLockpickCannotPickTwoLocksAtOnce()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var first = STarget!.Value;
        var pick = await HoldLockpick(Electronic, 1f);
        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1));

        var coords = SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(0, 1));
        await SpawnTarget("LockerHeadOfPersonnel", SEntMan.GetNetCoordinates(coords));
        Assert.That(STarget, Is.Not.EqualTo(first));

        for (var i = 0; i < 2; i++)
        {
            await Interact(awaitDoAfters: false);
            await RunTicks(5);
            Assert.That(ActiveDoAfters.Count(), Is.LessThanOrEqualTo(1));
            Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick), Is.EqualTo(ActiveDoAfters.Any()),
                "a lock must not be picked silently");
        }
    }

    [Test]
    public async Task HandingLockpickOverKeepsOnlyTheNewAttempt()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var pick = await HoldLockpick(Electronic, 1f);
        var coords = SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(1, 1));
        var other = await SpawnEntity("MobHuman", coords);
        var system = SEntMan.System<SharedDoAfterSystem>();

        await Server.WaitAssertion(() =>
        {
            StartPicking(SPlayer, pick, STarget!.Value);
            var first = SEntMan.GetComponent<ActiveLockpickComponent>(pick).DoAfter;
            Assert.That(system.IsRunning(first));

            // The first attempt only notices the missing lockpick on the next update.
            Assert.That(HandSys.TryDrop(SPlayer, pick, checkActionBlocker: false));
            Assert.That(HandSys.TryPickupAnyHand(other, pick, checkActionBlocker: false, animate: false));
            StartPicking(other, pick, STarget!.Value);
            Assert.That(system.IsRunning(first), Is.False);
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<ActiveLockpickComponent>(pick, out var active), "the new attempt must stay noticeable");
            Assert.That(active!.DoAfter.Uid, Is.EqualTo(other));
            Assert.That(system.IsRunning(active.DoAfter));
        });
    }

    [Test]
    public async Task ElectronicLockpickOpensOneLockEvenIfTwoAttemptsFinishTogether()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var first = STarget!.Value;
        var pick = await HoldLockpick(Electronic, 1f);
        var second = await SpawnEntity("LockerHeadOfPersonnel", SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(0, 1)));

        await Server.WaitAssertion(() =>
        {
            foreach (var target in new[] { first, second })
            {
                var ev = new LockpickDoAfterEvent();
                var args = new DoAfterArgs(SEntMan, SPlayer, 40f, ev, pick, target, pick);
                ev.DoAfter = new Content.Shared.DoAfter.DoAfter(0, args, TimeSpan.Zero);
                SEntMan.EventBus.RaiseLocalEvent(pick, ev);
            }

            Assert.That(SEntMan.GetComponent<LockComponent>(first).Locked, Is.False);
            Assert.That(SEntMan.GetComponent<LockComponent>(second).Locked);
        });
    }

    [TestCase("LockerHeadOfSecurity", 40)]
    [TestCase("LockerCaptain", 90)]
    public async Task HeadLockersArePickedWithoutRadioAlert(string locker, int seconds)
    {
        await SpawnTarget(locker);
        await HoldLockpick(Electronic, 1f);
        var radio = SEntMan.System<LockpickRadioListenerSystem>();
        radio.Heard.Clear();

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(seconds)));

        await AwaitDoAfters();
        Assert.That(IsTargetLocked(), Is.False);
        Assert.That(radio.Heard, Is.Empty);
    }

    [Test]
    public async Task LockpickIsCutFromOneRod()
    {
        await SpawnTarget("PartRodMetal10");
        await InteractUsing(Cut);

        Assert.That(SEntMan.GetComponent<StackComponent>(STarget!.Value).Count, Is.EqualTo(9));
        await FindEntity(Basic);
    }

    [Test]
    public async Task CraftElectronicLockpick()
    {
        foreach (var ingredient in new[] { "Multitool", "PowerCellSmall", Basic })
        {
            await SpawnEntity(ingredient, SEntMan.GetCoordinates(PlayerCoords));
        }

        await SpawnEntity((Cable, 5), SEntMan.GetCoordinates(PlayerCoords));
        await CraftItem(Electronic);
        await FindEntity(Electronic);
    }

    /// <summary>
    /// The permission is inherited, so make sure that it does not reach what should stay shut.
    /// </summary>
    [Test]
    public async Task OnlyIntendedLocksCanBePicked()
    {
        var forbidden = new HashSet<string> { "Armory", "SyndicateAgent", "NuclearOperative", "Interdyne", "InterdyneCommand", "InterdyneOfficer" };

        await Server.WaitAssertion(() =>
        {
            var checkedLocks = 0;
            Assert.Multiple(() =>
            {
                foreach (var proto in ProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (proto.Abstract ||
                        !proto.TryGetComponent<LockpickableComponent>(out var pickable, Factory) ||
                        pickable.Tier == LockpickTier.None)
                        continue;

                    checkedLocks++;
                    Assert.That(proto.TryGetComponent<EntityStorageComponent>(out _, Factory), $"{proto.ID} is not a storage");
                    if (!proto.TryGetComponent<AccessReaderComponent>(out var reader, Factory))
                        continue;

                    var access = reader.AccessLists.SelectMany(list => list).Select(id => id.Id).ToHashSet();
                    Assert.That(access.Overlaps(forbidden), Is.False, $"{proto.ID} must not be pickable");

                    string[] complex = ["Captain", "HeadOfPersonnel", "HeadOfSecurity", "ChiefEngineer", "ChiefMedicalOfficer",
                        "ResearchDirector", "Quartermaster", "Command", "Security", "Detective"];
                    if (access.Overlaps(complex))
                        Assert.That(pickable.Tier, Is.EqualTo(LockpickTier.Electronic), $"{proto.ID} needs an electronic lockpick");
                }
            });
            Assert.That(checkedLocks, Is.GreaterThan(30));
        });
    }

    private void StartPicking(EntityUid user, EntityUid pick, EntityUid target)
    {
        var ev = new AfterInteractEvent(user, pick, target, SEntMan.GetComponent<TransformComponent>(target).Coordinates, true);
        SEntMan.EventBus.RaiseLocalEvent(pick, ev);
    }

    private bool IsTargetLocked()
    {
        return SEntMan.GetComponent<LockComponent>(STarget!.Value).Locked;
    }

    private async Task<EntityUid> HoldLockpick(string prototype, float successChance)
    {
        var pick = ToServer(await PlaceInHands(prototype));
        await Server.WaitPost(() => SEntMan.GetComponent<LockpickComponent>(pick).SuccessChance = successChance);
        return pick;
    }

    private sealed class LockpickRadioListenerSystem : EntitySystem
    {
        public readonly List<(string Channel, EntityUid Source)> Heard = new();

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<RadioSendAttemptEvent>((ref RadioSendAttemptEvent ev) => Heard.Add((ev.Channel.ID, ev.RadioSource)));
        }
    }
}
