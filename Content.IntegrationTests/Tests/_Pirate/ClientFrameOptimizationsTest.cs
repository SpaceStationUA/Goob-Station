// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client._Pirate.ZLevels.Core;
using Content.Client.StatusIcon;
using ContentDrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Content.Goobstation.Shared.StatusIcon.Components;
using Content.Server.Disposal.Unit;
using Content.Server.Power.Components;
using Content.Server.VendingMachines;
using Content.Shared._Pirate.Away;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Disposal.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.StatusIcon;
using Content.Shared.VendingMachines;
using Robust.Client.Graphics;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ClientFrameOptimizationsTest
{
    [TestPrototypes]
    private const string TestPrototypes = @"
- type: entity
  id: ClientFrameOptimizationsPausedBattery
  components:
  - type: Battery
    maxCharge: 100
    startingCharge: 99
  - type: BatterySelfRecharger
    autoRechargeRate: 200

- type: entity
  id: ClientFrameOptimizationsCooldownBattery
  components:
  - type: Battery
    maxCharge: 100
    startingCharge: 0
  - type: BatterySelfRecharger
    autoRechargeRate: 500

- type: entity
  id: ClientFrameOptimizationsZItem
  parent: BaseItem
  components:
  - type: CEZItemPhysics
    localPosition: 0.5
";

    [Test]
    public async Task ForceHideIconsAndStatusOverlayCacheStayConsistent()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();

        EntityUid localMob = default;
        EntityUid hiddenRemote = default;
        EntityUid visibleRemote = default;

        await server.WaitPost(() =>
        {
            var ents = server.EntMan;
            var coords = map.GridCoords;

            localMob = ents.SpawnAtPosition("MobHuman", coords);
            hiddenRemote = ents.SpawnAtPosition("MobHuman", coords);
            visibleRemote = ents.SpawnAtPosition("MobHuman", coords);

            // AwayComponent guarantees at least one status icon without relying on equipment HUDs.
            // Keep the away window alive for the duration of the test; the default Until would expire immediately.
            var awayUntil = server.Timing.CurTime + TimeSpan.FromMinutes(5);
            foreach (var uid in new[] { localMob, hiddenRemote, visibleRemote })
                ents.EnsureComponent<AwayComponent>(uid).Until = awayUntil;

            // The local player must still see their own icons even while the component is present.
            ents.EnsureComponent<ForceHideIconsComponent>(localMob);
            ents.EnsureComponent<ForceHideIconsComponent>(hiddenRemote);
            server.PlayerMan.SetAttachedEntity(pair.Player!, localMob);
        });

        await pair.RunTicksSync(10);

        var clientLocal = pair.ToClientUid(localMob);
        var clientHidden = pair.ToClientUid(hiddenRemote);
        var clientVisible = pair.ToClientUid(visibleRemote);
        var viewBox = new Box2(-1000f, -1000f, 1000f, 1000f);
        var baselineIconCount = 0;
        var baselineEntityCount = 0;

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var statusIcons = ents.System<StatusIconSystem>();
            var player = client.ResolveDependency<IPlayerManager>();
            var eye = client.ResolveDependency<IEyeManager>().CurrentEye;

            Assert.That(player.LocalEntity, Is.EqualTo(clientLocal));
            Assert.That(ents.HasComponent<ForceHideIconsComponent>(clientLocal), Is.True);
            Assert.That(ents.HasComponent<ForceHideIconsComponent>(clientHidden), Is.True);
            Assert.That(ents.HasComponent<ForceHideIconsComponent>(clientVisible), Is.False);

            Assert.That(statusIcons.GetStatusIcons(clientLocal), Is.Not.Empty,
                "ForceHideIcons must not hide the local player's own icons.");
            Assert.That(statusIcons.GetStatusIcons(clientHidden), Is.Empty,
                "ForceHideIcons must hide remote entities' icons.");
            Assert.That(statusIcons.GetStatusIcons(clientVisible), Is.Not.Empty);

            var overlays = client.ResolveDependency<IOverlayManager>();
            Assert.That(overlays.TryGetOverlay<StatusIconOverlay>(out var overlay), Is.True);
            Assert.That(overlay, Is.Not.Null);

            var firstIcons = overlay!.PrepareIconsForBenchmark(map.MapId, viewBox, eye);
            var firstEntities = overlay.LastPreparedEntityCount;
            var cachedIcons = overlay.PrepareIconsForBenchmark(map.MapId, viewBox, eye);
            var cachedEntities = overlay.LastPreparedEntityCount;

            Assert.That(cachedIcons, Is.EqualTo(firstIcons), "Same-tick overlay cache must be stable.");
            Assert.That(cachedEntities, Is.EqualTo(firstEntities), "Same-tick overlay cache must be stable.");
            Assert.That(firstEntities, Is.EqualTo(2),
                "The local entity and the visible remote must be counted, while the hidden remote is excluded.");

            baselineIconCount = firstIcons;
            baselineEntityCount = firstEntities;
        });

        await server.WaitPost(() => server.EntMan.RemoveComponent<ForceHideIconsComponent>(hiddenRemote));
        await pair.RunTicksSync(3);

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var statusIcons = ents.System<StatusIconSystem>();
            var eye = client.ResolveDependency<IEyeManager>().CurrentEye;
            var overlay = client.ResolveDependency<IOverlayManager>().GetOverlay<StatusIconOverlay>();
            var unhidden = pair.ToClientUid(hiddenRemote);

            Assert.That(ents.HasComponent<ForceHideIconsComponent>(unhidden), Is.False);
            Assert.That(statusIcons.GetStatusIcons(unhidden), Is.Not.Empty,
                "Removing ForceHideIcons must immediately restore the icon query result.");

            var iconCount = overlay.PrepareIconsForBenchmark(map.MapId, viewBox, eye);
            Assert.That(iconCount, Is.GreaterThan(baselineIconCount),
                "The next tick's overlay cache must include the now-visible remote entity.");
            Assert.That(overlay.LastPreparedEntityCount, Is.EqualTo(baselineEntityCount + 1));
        });

        await server.WaitPost(() => server.EntMan.EnsureComponent<ForceHideIconsComponent>(hiddenRemote));
        await pair.RunTicksSync(3);

        await client.WaitAssertion(() =>
        {
            var eye = client.ResolveDependency<IEyeManager>().CurrentEye;
            var overlay = client.ResolveDependency<IOverlayManager>().GetOverlay<StatusIconOverlay>();
            Assert.That(client.EntMan.HasComponent<ForceHideIconsComponent>(pair.ToClientUid(hiddenRemote)), Is.True);

            var iconCount = overlay.PrepareIconsForBenchmark(map.MapId, viewBox, eye);
            Assert.That(iconCount, Is.EqualTo(baselineIconCount),
                "Re-adding ForceHideIcons must be reflected when the overlay cache refreshes.");
            Assert.That(overlay.LastPreparedEntityCount, Is.EqualTo(baselineEntityCount));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BatteryActiveTrackingHandlesFullPauseAndRechargeResume()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var batteries = server.System<SharedBatterySystem>();
        var metadata = server.System<MetaDataSystem>();
        var tickRate = server.Timing.TickRate;

        EntityUid pausedBattery = default;
        EntityUid cooldownBattery = default;

        await server.WaitPost(() =>
        {
            pausedBattery = server.EntMan.SpawnAtPosition("ClientFrameOptimizationsPausedBattery", map.GridCoords);
            cooldownBattery = server.EntMan.SpawnAtPosition("ClientFrameOptimizationsCooldownBattery", map.GridCoords);
        });

        // The paused entity keeps its raw charge rate; computed charge reaches max but state stays stale.
        // After unpausing, the active scan must resume and publish the Full transition.
        await server.WaitAssertion(() =>
        {
            var battery = server.EntMan.GetComponent<BatteryComponent>(pausedBattery);
            Assert.That(battery.ChargeRate, Is.GreaterThan(0f));
            Assert.That(battery.State, Is.EqualTo(BatteryState.Neither));
            metadata.SetEntityPaused(pausedBattery, true);
        });

        await pair.RunTicksSync((int) Math.Ceiling(tickRate * 0.75f));

        await server.WaitAssertion(() =>
        {
            var battery = server.EntMan.GetComponent<BatteryComponent>(pausedBattery);
            Assert.That(batteries.GetCharge(pausedBattery), Is.EqualTo(battery.MaxCharge).Within(0.001f));
            Assert.That(battery.State, Is.EqualTo(BatteryState.Neither),
                "A paused battery must not be updated by the active scan.");
            metadata.SetEntityPaused(pausedBattery, false);
        });

        await pair.RunTicksSync(3);

        await server.WaitAssertion(() =>
        {
            var battery = server.EntMan.GetComponent<BatteryComponent>(pausedBattery);
            Assert.That(battery.State, Is.EqualTo(BatteryState.Full),
                "The active battery scan must publish the Full transition once unpaused.");
        });

        // A self-recharger on cooldown drops its applied charge rate and resumes after NextAutoRecharge.
        TimeSpan cooldown = TimeSpan.FromMilliseconds(250);

        await server.WaitAssertion(() =>
        {
            var battery = server.EntMan.GetComponent<BatteryComponent>(cooldownBattery);
            var recharger = server.EntMan.GetComponent<BatterySelfRechargerComponent>(cooldownBattery);

            Assert.That(battery.ChargeRate, Is.GreaterThan(0f));
            batteries.SetChargeCooldown((cooldownBattery, recharger), cooldown);

            Assert.That(battery.ChargeRate, Is.EqualTo(0f));
            Assert.That(recharger.NextAutoRecharge, Is.Not.Null);
        });

        await pair.RunTicksSync((int) Math.Ceiling(cooldown.TotalSeconds * tickRate) + 2);

        await server.WaitAssertion(() =>
        {
            var battery = server.EntMan.GetComponent<BatteryComponent>(cooldownBattery);
            var recharger = server.EntMan.GetComponent<BatterySelfRechargerComponent>(cooldownBattery);

            Assert.That(recharger.NextAutoRecharge, Is.Null);
            Assert.That(battery.ChargeRate, Is.GreaterThan(0f),
                "The active recharger scan must restore the charge rate after the cooldown expires.");
        });

        await pair.RunTicksSync((int) Math.Ceiling(tickRate * 0.4f));

        await server.WaitAssertion(() =>
        {
            var battery = server.EntMan.GetComponent<BatteryComponent>(cooldownBattery);
            Assert.That(batteries.GetCharge(cooldownBattery), Is.EqualTo(battery.MaxCharge).Within(0.001f));
            Assert.That(battery.State, Is.EqualTo(BatteryState.Full));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StomachDigestionIsDelayedThenTransfersAndDeactivates()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var tickRate = server.Timing.TickRate;

        EntityUid mob = default;
        EntityUid stomach = default;
        var fiber = new ReagentId("Fiber", null);

        await server.WaitAssertion(() =>
        {
            var ents = server.EntMan;
            mob = ents.SpawnAtPosition("MobHuman", map.GridCoords);
            stomach = ents.System<SharedBodySystem>().GetBodyOrgans(mob)
                .Single(organ => ents.HasComponent<StomachComponent>(organ.Id)).Id;

            var stomachComp = ents.GetComponent<StomachComponent>(stomach);
            stomachComp.DigestionDelay = TimeSpan.FromMilliseconds(250);

            // Speed up periodic digestion to 100 ms without touching component internals directly.
            var multiplier = new ApplyMetabolicMultiplierEvent(0.1f);
            ents.EventBus.RaiseLocalEvent(stomach, ref multiplier);
            Assert.That(stomachComp.AdjustedUpdateInterval, Is.EqualTo(TimeSpan.FromMilliseconds(100)));

            Assert.That(ents.System<StomachSystem>().TryTransferSolution(stomach, new Solution("Fiber", FixedPoint2.New(1))), Is.True);

            Assert.That(solutions.TryGetSolution(stomach, StomachSystem.DefaultSolutionName, out var stomachSolution, out _), Is.True);
            Assert.That(stomachSolution!.Value.Comp.Solution.GetReagentQuantity(fiber), Is.EqualTo(FixedPoint2.New(1)));
            Assert.That(solutions.TryGetSolution(mob, BloodstreamComponent.DefaultBloodSolutionName, out var bloodSolution, out _), Is.True);
            Assert.That(bloodSolution!.Value.Comp.Solution.GetReagentQuantity(fiber), Is.EqualTo(FixedPoint2.Zero));
        });

        // After ~150 ms the stomach has ticked once (100 ms) but is still below DigestionDelay.
        await pair.RunTicksSync((int) Math.Ceiling(tickRate * 0.15f));

        await server.WaitAssertion(() =>
        {
            var stomachComp = server.EntMan.GetComponent<StomachComponent>(stomach);
            Assert.That(stomachComp.ReagentDeltas.Count, Is.EqualTo(1));

            Assert.That(solutions.TryGetSolution(stomach, StomachSystem.DefaultSolutionName, out var stomachSolution, out _), Is.True);
            Assert.That(stomachSolution!.Value.Comp.Solution.GetReagentQuantity(fiber), Is.EqualTo(FixedPoint2.New(1)));

            Assert.That(solutions.TryGetSolution(mob, BloodstreamComponent.DefaultBloodSolutionName, out var bloodSolution, out _), Is.True);
            Assert.That(bloodSolution!.Value.Comp.Solution.GetReagentQuantity(fiber), Is.EqualTo(FixedPoint2.Zero),
                "Reagents must not reach the bloodstream before DigestionDelay elapses.");
        });

        await pair.RunTicksSync((int) Math.Ceiling(tickRate * 0.5f));

        var nextUpdateAfterDigestion = TimeSpan.Zero;

        await server.WaitAssertion(() =>
        {
            var stomachComp = server.EntMan.GetComponent<StomachComponent>(stomach);
            Assert.That(stomachComp.ReagentDeltas, Is.Empty);

            Assert.That(solutions.TryGetSolution(stomach, StomachSystem.DefaultSolutionName, out var stomachSolution, out _), Is.True);
            Assert.That(stomachSolution!.Value.Comp.Solution.GetReagentQuantity(fiber), Is.EqualTo(FixedPoint2.Zero));

            Assert.That(solutions.TryGetSolution(mob, BloodstreamComponent.DefaultBloodSolutionName, out var bloodSolution, out _), Is.True);
            Assert.That(bloodSolution!.Value.Comp.Solution.GetReagentQuantity(fiber), Is.EqualTo(FixedPoint2.New(1)),
                "Expired reagents must transfer into the bloodstream.");

            nextUpdateAfterDigestion = stomachComp.NextUpdate;
        });

        // An empty stomach leaves the active set, so its NextUpdate must stop advancing.
        await pair.RunTicksSync((int) Math.Ceiling(tickRate * 0.3f));

        await server.WaitAssertion(() =>
        {
            var stomachComp = server.EntMan.GetComponent<StomachComponent>(stomach);
            Assert.That(stomachComp.NextUpdate, Is.EqualTo(nextUpdateAfterDigestion),
                "An idle stomach must be removed from the active scan.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VendingTimersCompleteOnServerAndClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var tickRate = server.Timing.TickRate;

        EntityUid vendor = default;
        var delay = TimeSpan.FromSeconds(1);

        await server.WaitAssertion(() =>
        {
            var ents = server.EntMan;
            vendor = ents.SpawnAtPosition("VendingMachineCola", map.GridCoords);

            // Test maps have no APC; removing the receiver keeps the machine powered on both sides.
            ents.RemoveComponent<ApcPowerReceiverComponent>(vendor);

            var component = ents.GetComponent<VendingMachineComponent>(vendor);
            component.DenyDelay = delay;
            component.EjectDelay = delay;
        });

        await pair.RunTicksSync(10);
        var clientVendor = pair.ToClientUid(vendor);
        var itemId = string.Empty;

        await server.WaitAssertion(() =>
        {
            var ents = server.EntMan;
            var component = ents.GetComponent<VendingMachineComponent>(vendor);
            var vending = ents.System<VendingMachineSystem>();

            Assert.That(component.Inventory, Is.Not.Empty);
            // Mild stock randomization can leave individual entries empty, so pick any in-stock item.
            itemId = component.Inventory.First(entry => entry.Value.Amount > 0).Key;

            vending.Deny((vendor, component));
            vending.TryEjectVendorItem(vendor, InventoryType.Regular, itemId, throwItem: false, user: null, vendComponent: component);

            Assert.That(component.Denying, Is.True);
            Assert.That(component.Ejecting, Is.True);
            Assert.That(component.DenyEnd, Is.Not.Null);
            Assert.That(component.EjectEnd, Is.Not.Null);
        });

        // Give the client time to receive the active timers without letting the one-second delay elapse.
        await pair.RunTicksSync(5);

        await client.WaitAssertion(() =>
        {
            var component = client.EntMan.GetComponent<VendingMachineComponent>(clientVendor);
            Assert.That(component.Denying, Is.True, "The client must receive the active deny timer.");
            Assert.That(component.Ejecting, Is.True, "The client must receive the active eject timer.");
            Assert.That(component.DenyEnd, Is.Not.Null);
            Assert.That(component.EjectEnd, Is.Not.Null);
        });

        var waitTicks = (int) Math.Ceiling(delay.TotalSeconds * tickRate) + 2;
        await pair.RunTicksSync(waitTicks);
        await pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            var component = server.EntMan.GetComponent<VendingMachineComponent>(vendor);
            Assert.That(component.Denying, Is.False, "The server deny timer must complete.");
            Assert.That(component.Ejecting, Is.False, "The server eject timer must complete.");
            Assert.That(component.DenyEnd, Is.Null);
            Assert.That(component.EjectEnd, Is.Null);
            Assert.That(component.NextItemToEject, Is.Null);
        });

        await client.WaitAssertion(() =>
        {
            var component = client.EntMan.GetComponent<VendingMachineComponent>(clientVendor);
            Assert.That(component.Denying, Is.False, "The client deny timer must complete.");
            Assert.That(component.Ejecting, Is.False, "The client eject timer must complete.");
            Assert.That(component.DenyEnd, Is.Null);
            Assert.That(component.EjectEnd, Is.Null);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DisposalTimersCompleteOnServerAndClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var tickRate = server.Timing.TickRate;

        EntityUid unit = default;
        var delay = TimeSpan.FromSeconds(1);

        await server.WaitAssertion(() =>
        {
            var ents = server.EntMan;
            var xforms = ents.System<SharedTransformSystem>();

            unit = ents.SpawnAtPosition("DisposalUnit", map.GridCoords);
            ents.SpawnAtPosition("DisposalTrunk", map.GridCoords);

            ents.RemoveComponent<ApcPowerReceiverComponent>(unit);
            xforms.AnchorEntity(unit, ents.GetComponent<TransformComponent>(unit));

            var component = ents.GetComponent<DisposalUnitComponent>(unit);
            component.ManualFlushTime = delay;
            component.AutomaticEngageTime = delay;
            component.FlushDelay = TimeSpan.Zero;
            component.DisablePressure = true;

            ents.System<DisposalUnitSystem>().ManualEngage(unit, component);

            Assert.That(component.Engaged, Is.True);
            Assert.That(component.NextFlush, Is.Not.Null);
        });

        // Allow the initial state to reach the client while the one-second flush timer is still active.
        await pair.RunTicksSync(10);
        var clientUnit = pair.ToClientUid(unit);

        await client.WaitAssertion(() =>
        {
            var component = client.EntMan.GetComponent<DisposalUnitComponent>(clientUnit);
            Assert.That(component.Engaged, Is.True, "The client must receive the engaged handle state.");
            Assert.That(component.NextFlush, Is.Not.Null, "The client must receive the active flush timer.");
        });

        var waitTicks = (int) Math.Ceiling(delay.TotalSeconds * tickRate) + 2;
        await pair.RunTicksSync(waitTicks);
        await pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            var ents = server.EntMan;
            var component = ents.GetComponent<DisposalUnitComponent>(unit);
            var system = ents.System<DisposalUnitSystem>();

            Assert.That(component.Engaged, Is.False, "The server flush timer must disengage.");
            Assert.That(component.NextFlush, Is.Null, "The server flush timer must complete.");
            Assert.That(system.GetState(unit, component), Is.EqualTo(DisposalsPressureState.Ready));
        });

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var component = ents.GetComponent<DisposalUnitComponent>(clientUnit);
            var system = ents.System<Content.Client.Disposal.Unit.DisposalUnitSystem>();

            Assert.That(component.Engaged, Is.False, "The client flush timer must disengage.");
            Assert.That(component.NextFlush, Is.Null, "The client flush timer must complete.");
            Assert.That(system.GetState(clientUnit, component), Is.EqualTo(DisposalsPressureState.Ready));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ZLevelItemVisualsApplyAndRestore()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        var map = await pair.CreateTestMap();

        EntityUid item = default;

        await client.WaitPost(() =>
        {
            // A client-local item keeps this test focused on the visual pass rather than Z-physics simulation.
            item = client.EntMan.SpawnAtPosition("ClientFrameOptimizationsZItem", map.CGridCoords);
        });

        await pair.RunTicksSync(2);

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var component = ents.GetComponent<CEZItemPhysicsComponent>(item);
            var sprite = ents.GetComponent<SpriteComponent>(item);

            Assert.That(component.LocalPosition, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(component.VisualsInitialized, Is.True);
            Assert.That(component.VisualsApplied, Is.True);
            Assert.That(component.NoRotDefault, Is.False);
            Assert.That(component.DrawDepthDefault, Is.EqualTo((int) ContentDrawDepth.Items));
            Assert.That(component.SpriteOffsetDefault, Is.EqualTo(Vector2.Zero));

            Assert.That(sprite.NoRotation, Is.True);
            Assert.That(sprite.DrawDepth, Is.EqualTo((int) ContentDrawDepth.OverMobs));
            Assert.That(sprite.Offset.X, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(sprite.Offset.Y, Is.EqualTo(0.5f * CEClientZLevelsSystem.ZLevelOffset).Within(0.0001f));
        });

        // Settling on the ground must restore the original sprite state and drop visual tracking.
        await client.WaitAssertion(() =>
        {
            var component = client.EntMan.GetComponent<CEZItemPhysicsComponent>(item);
            component.LocalPosition = 0f;
        });

        await pair.RunTicksSync(2);

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var component = ents.GetComponent<CEZItemPhysicsComponent>(item);
            var sprite = ents.GetComponent<SpriteComponent>(item);

            Assert.That(component.VisualsApplied, Is.False);
            Assert.That(sprite.NoRotation, Is.False);
            Assert.That(sprite.DrawDepth, Is.EqualTo((int) ContentDrawDepth.Items));
            Assert.That(sprite.Offset, Is.EqualTo(Vector2.Zero));

            // State application is what re-adds an otherwise idle item to the active Z visual set.
            component.LocalPosition = 0.25f;
            var afterState = new AfterAutoHandleStateEvent(null!);
            client.EntMan.EventBus.RaiseComponentEvent(item, component, ref afterState);
        });

        await pair.RunTicksSync(2);

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var component = ents.GetComponent<CEZItemPhysicsComponent>(item);
            var sprite = ents.GetComponent<SpriteComponent>(item);

            Assert.That(component.VisualsApplied, Is.True);
            Assert.That(sprite.NoRotation, Is.True);
            Assert.That(sprite.DrawDepth, Is.EqualTo((int) ContentDrawDepth.OverMobs));
            Assert.That(sprite.Offset.Y, Is.EqualTo(0.25f * CEClientZLevelsSystem.ZLevelOffset).Within(0.0001f));

            ents.DeleteEntity(item);
        });

        await pair.CleanReturnAsync();
    }
}
