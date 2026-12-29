// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Lockpicking;
using Content.Server.Radio;
using Content.Shared._Pirate.Lockpicking;
using Content.Shared.Access.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Movement.Components;
using Content.Shared.Stacks;
using Content.Shared.Storage.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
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
        var pick = ToServer(await PlaceInHands(Basic));

        await Interact(awaitDoAfters: false);
        await RunTicks(5);
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(10)));
        Assert.That(CEntMan.GetComponent<LockpickingComponent>(CPlayer).Sequence, Is.EqualTo(Game.Sequence));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Game.Rounds, Is.EqualTo(1));
            Assert.That(Game.Sequence, Has.Length.EqualTo(4));
            Press(Game.Sequence[0], BoundKeyState.Up);
            Assert.That(Game.Progress, Is.Zero);
            Press(Game.Sequence[0]);
            Assert.That(Game.Progress, Is.EqualTo(1));
            Fumble();
            Assert.That(Game.Progress, Is.Zero);
            Fumble();
            Assert.That(Game.Fumbles, Is.EqualTo(2));
            Assert.That(IsTargetLocked());
            EnterRow();
        });
        await RunTicks(5);

        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
        Assert.That(CEntMan.HasComponent<LockpickingComponent>(CPlayer), Is.False);
        Assert.That(IsTargetLocked(), Is.False);
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick), Is.False);
        Assert.That(HasComp<LockpickTracesComponent>(), Is.False);
    }

    [Test]
    public async Task ThirdMistakeBreaksBasicLockpick()
    {
        await SpawnTarget("LockerEngineer");
        var pick = ToServer(await PlaceInHands(Basic));

        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            Fumble();
            Fumble();
            Fumble();
            EnterRow(); // More input in the same tick cannot turn a failure into a success.
        });
        await RunTicks(5);

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.Deleted(pick));
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
    }

    [Test]
    public async Task WaitingAloneNeverUnlocks()
    {
        await SpawnTarget("LockerEngineer");
        var pick = ToServer(await PlaceInHands(Basic));

        await Interact();

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.Deleted(pick));
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ElectronicLockpickOnlyBreaksOnFailureAndLeavesTraces(bool success)
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var pick = ToServer(await PlaceInHands(Electronic));

        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            Fumble();
            EnterRow();
            Assert.That(Game.Round, Is.EqualTo(2));
            Press(Game.Sequence[0]);
            Fumble();
            Assert.That(Game.Round, Is.EqualTo(2));
            Assert.That(Game.Progress, Is.Zero);
            Assert.That(Game.Fumbles, Is.EqualTo(2));
            Assert.That(IsTargetLocked());
            if (success)
            {
                EnterRow();
                EnterRow();
            }
            else
                Fumble();
        });
        await RunTicks(5);

        Assert.That(IsTargetLocked(), Is.EqualTo(!success));
        Assert.That(SEntMan.EntityExists(pick), Is.EqualTo(success));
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
        var pick = ToServer(await PlaceInHands(lockpick));

        await Interact(awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.EntityExists(pick));
    }

    [Test]
    public async Task InterruptedAttemptCostsNothing()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var pick = ToServer(await PlaceInHands(Electronic));

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Not.Empty);
        Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick));
        await CancelDoAfters();
        await RunTicks(5);

        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
        Assert.That(HasComp<LockpickTracesComponent>(), Is.False);

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick), Is.False);
    }

    [Test]
    public async Task OneLockpickCannotPickTwoLocksAtOnce()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var first = STarget!.Value;
        var pick = ToServer(await PlaceInHands(Electronic));
        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1));

        var coords = SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(0, 1));
        await SpawnTarget("LockerHeadOfPersonnel", SEntMan.GetNetCoordinates(coords));
        Assert.That(STarget, Is.Not.EqualTo(first));

        await Server.WaitAssertion(() =>
        {
            StartPicking(SPlayer, pick, STarget!.Value);
            Assert.That(ActiveDoAfters, Is.Empty, "a second click stops picking");
            Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
            Assert.That(SEntMan.HasComponent<ActiveLockpickComponent>(pick), Is.False);

            StartPicking(SPlayer, pick, STarget!.Value);
            Assert.That(ActiveDoAfters.Single().Args.Target, Is.EqualTo(STarget));
            Assert.That(SEntMan.GetComponent<ActiveLockpickComponent>(pick).Target, Is.EqualTo(STarget));
            EnterRow();
            EnterRow();
            EnterRow();
        });
        await RunTicks(5);

        Assert.That(SEntMan.GetComponent<LockComponent>(first).Locked);
        Assert.That(IsTargetLocked(), Is.False);
        Assert.That(SEntMan.EntityExists(pick));
    }

    [Test]
    public async Task HandingLockpickOverKeepsOnlyTheNewAttempt()
    {
        await SpawnTarget("LockerHeadOfPersonnel");
        var pick = ToServer(await PlaceInHands(Electronic));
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
            Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
            var blocker = SEntMan.System<ActionBlockerSystem>();
            Assert.That(blocker.CanMove(other), Is.False);
            system.Cancel(active.DoAfter);
            Assert.That(blocker.CanMove(other), Is.True);
        });
    }

    [Test]
    public async Task DroppingPickOnLastKeyCancelsBeforeUnlock()
    {
        await SpawnTarget("LockerEngineer");
        var pick = ToServer(await PlaceInHands(Basic));
        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            EnterRow();
            Assert.That(HandSys.TryDrop(SPlayer, pick, checkActionBlocker: false));
        });
        await RunTicks(5);

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
    }

    [Test]
    public async Task DeletingPickReleasesUser()
    {
        await SpawnTarget("LockerEngineer");
        var pick = ToServer(await PlaceInHands(Basic));
        await Interact(awaitDoAfters: false);
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer));
        await Server.WaitPost(() => SEntMan.DeleteEntity(pick));
        await RunTicks(5);

        Assert.That(IsTargetLocked());
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
    }

    [TestCase("LockerHeadOfSecurity", 40, 3)]
    [TestCase("LockerCaptain", 90, 5)]
    public async Task HeadLockersArePickedWithoutRadioAlert(string locker, int seconds, int rounds)
    {
        await SpawnTarget(locker);
        await PlaceInHands(Electronic);
        var radio = SEntMan.System<LockpickRadioListenerSystem>();
        radio.Heard.Clear();

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Game.Rounds, Is.EqualTo(rounds));
            for (var i = 0; i < rounds; i++)
            {
                Assert.That(IsTargetLocked());
                Assert.That(Game.Round, Is.EqualTo(i + 1));
                Assert.That(Game.Sequence, Has.Length.EqualTo(4 + i));
                EnterRow();
            }
        });
        await RunTicks(5);

        Assert.That(IsTargetLocked(), Is.False);
        Assert.That(radio.Heard, Is.Empty);
    }

    [TestCase(Basic, "AirlockMaintLocked", 3, 20)]
    [TestCase(Basic, "AirlockEngineeringGlassLocked", 3, 20)]
    [TestCase(Basic, "WindoorBarLocked", 3, 20)]
    [TestCase(Electronic, "AirlockEngineeringLocked", 3, 20)]
    [TestCase(Electronic, "AirlockSecurityLocked", 5, 40)]
    [TestCase(Electronic, "AirlockChiefEngineerLocked", 5, 40)]
    [TestCase(Electronic, "AirlockCaptainLocked", 6, 60)]
    public async Task PickOpensDoorWithoutChangingAccess(string tool, string prototype, int rounds, int seconds)
    {
        await SpawnPoweredDoor(prototype);
        var pick = ToServer(await PlaceInHands(tool));
        await Interact(awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Game.Rounds, Is.EqualTo(rounds));
            for (var i = 0; i < rounds; i++)
            {
                Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
                Assert.That(Game.Sequence, Has.Length.EqualTo(Math.Min(6 + i, 8)));
                EnterRow();
            }
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var doors = SEntMan.System<SharedDoorSystem>();
            Assert.That(Comp<DoorComponent>().State, Is.AnyOf(DoorState.Opening, DoorState.Open));
            Assert.That(doors.HasAccess(STarget!.Value, SPlayer), Is.False);
            Assert.That(Comp<AirlockComponent>().EmergencyAccess, Is.False);
            Assert.That(HasComp<LockpickTracesComponent>(), Is.EqualTo(tool == Electronic));
            Assert.That(SEntMan.EntityExists(pick));
        });
    }

    [TestCase(Basic, "AirlockSecurityLocked")]
    [TestCase(Basic, "AirlockCommandLocked")]
    [TestCase(Basic, "AirlockHeadOfPersonnelLocked")]
    [TestCase(Basic, "AirlockCaptainLocked")]
    [TestCase(Electronic, "AirlockArmoryLocked")]
    [TestCase(Electronic, "WindoorSecureArmoryLocked")]
    [TestCase(Electronic, "AirlockCentralCommandLocked")]
    [TestCase(Electronic, "AirlockSyndicateLocked")]
    [TestCase(Electronic, "Airlock")]
    public async Task UnsuitableDoorDoesNotStartGame(string tool, string prototype)
    {
        await SpawnPoweredDoor(prototype);
        var pick = ToServer(await PlaceInHands(tool));
        await Interact(awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
    }

    [Test]
    public async Task BoltingDuringPickingStopsGameWithoutBreakingPick()
    {
        await SpawnPoweredDoor("AirlockSecurityLocked");
        var pick = ToServer(await PlaceInHands(Electronic));
        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            EnterRow();
            SEntMan.System<SharedDoorSystem>().SetBoltsDown((STarget!.Value, Comp<DoorBoltComponent>()), true);
        });
        await RunTicks(5);

        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(SEntMan.HasComponent<LockpickingComponent>(SPlayer), Is.False);
        Assert.That(SEntMan.EntityExists(pick));
        Assert.That(HasComp<LockpickTracesComponent>(), Is.False);
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
    }

    [Test]
    public async Task ThirdMistakeLeavesDoorClosed()
    {
        await SpawnPoweredDoor("AirlockSecurityLocked");
        var pick = ToServer(await PlaceInHands(Electronic));
        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            Fumble();
            EnterRow();
            Fumble();
            Fumble();
        });
        await RunTicks(5);

        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
        Assert.That(SEntMan.Deleted(pick));
        Assert.That(HasComp<LockpickTracesComponent>());
    }

    private async Task SpawnPoweredDoor(string prototype)
    {
        await SpawnTarget(prototype);
        await SpawnEntity("APCBasic", SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(5);
        Assert.That(Comp<AirlockComponent>().Powered, Is.True);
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

    private LockpickingComponent Game => SEntMan.GetComponent<LockpickingComponent>(SPlayer);

    private void EnterRow()
    {
        foreach (var direction in Game.Sequence)
            Press(direction);
    }

    private void Fumble()
    {
        Press(Game.Sequence[Game.Progress] == Direction.North ? Direction.South : Direction.North);
    }

    private void Press(Direction direction, BoundKeyState state = BoundKeyState.Down)
    {
        var key = direction switch
        {
            Direction.West => EngineKeyFunctions.MoveLeft,
            Direction.East => EngineKeyFunctions.MoveRight,
            Direction.South => EngineKeyFunctions.MoveDown,
            _ => EngineKeyFunctions.MoveUp,
        };
        var message = new ClientFullInputCmdMessage(STiming.CurTick, 0, default) { State = state };
        foreach (var handler in SEntMan.System<SharedInputSystem>().BindRegistry.GetHandlers(key))
            handler.HandleCmdMessage(SEntMan, ServerSession, message);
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

[TestOf(typeof(LockpickSystem))]
public sealed class LockpickMovementTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task LastArrowDoesNotMovePlayerAfterUnlocking()
    {
        await AddGravity();
        await SpawnTarget("LockerEngineer");
        await PlaceInHands("LockpickBasic");
        await Interact(awaitDoAfters: false);
        await RunTicks(5);

        var mover = SEntMan.GetComponent<InputMoverComponent>(SPlayer);
        Assert.That(mover.CanMove, Is.False);
        var row = CEntMan.GetComponent<LockpickingComponent>(CPlayer).Sequence;
        foreach (var direction in row)
        {
            await SetMovementKey(direction.AsFlag(), BoundKeyState.Down);
            await RunTicks(5);
            Assert.That(mover.HasDirectionalMovement, Is.False);
            await SetMovementKey(direction.AsFlag(), BoundKeyState.Up);
            await RunTicks(1);
        }

        Assert.That(Comp<LockComponent>().Locked, Is.False);
        Assert.That(mover.CanMove, Is.True);
    }
}
