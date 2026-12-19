// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Pirate.Server.Power.CombustionTurbine;
using Content.Pirate.Shared.Power.CombustionTurbine;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Server.Power.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.IgnitionSource;
using Content.Shared.Wires;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Atmos;

[TestFixture]
public sealed class CombustionTurbineTest
{
    [Test]
    public async Task AssembledTurbineExpandsGasAndDisconnectsSafely()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var turbine = server.System<CombustionTurbineSystem>();
        var maps = server.System<SharedMapSystem>();
        var atmos = server.System<AtmosphereSystem>();
        EntityUid rotor = default;
        EntityUid compressor = default;
        EntityUid console = default;

        await server.WaitAssertion(() =>
        {
            for (var y = -2; y <= 2; y++)
                maps.SetTile(map.Grid, new Vector2i(0, y), map.Tile.Tile);

            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            // The six-tile test grid is below AutomaticAtmosSystem's seven-tile threshold.
            em.EnsureComponent<GridAtmosphereComponent>(map.Grid.Owner);
            rotor = em.SpawnEntity("CombustionTurbineRotorFilled", map.GridCoords);
            var comp = em.GetComponent<CombustionTurbineRotorComponent>(rotor);
            turbine.UpdateAssembly((rotor, comp));
            Assert.That(comp.Assembly, Is.EqualTo(CombustionTurbineAssembly.MissingCompressor));

            compressor = em.SpawnEntity("CombustionTurbineCompressorFilledTier2", map.GridCoords.Offset(new Vector2(0, 1)));
            em.SpawnEntity("CombustionTurbineOutletFilled", map.GridCoords.Offset(new Vector2(0, -1)));
            console = em.SpawnEntity("ComputerCombustionTurbine", map.GridCoords.Offset(new Vector2(1, 0)));
        });
        await server.WaitRunTicks(90);

        await server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<CombustionTurbineRotorComponent>(rotor);
            turbine.UpdateAssembly((rotor, comp));
            Assert.That(comp.Assembly, Is.EqualTo(CombustionTurbineAssembly.Ready));
            Assert.That(comp.MaxRpm, Is.EqualTo(100000f / 3).Within(0.1f));
            Assert.That(comp.IntakeMultiplier, Is.EqualTo(1.2f));

            var links = server.System<SharedDeviceLinkSystem>();
            Assert.That(links.ToggleLink(null, console, rotor, "CombustionTurbineConsoleSender", "CombustionTurbineConsoleReceiver"), Is.True);
            var control = em.GetComponent<CombustionTurbineConsoleComponent>(console);
            Assert.That(turbine.GetLinkedRotor((console, control))?.Owner, Is.EqualTo(rotor));

            var grid = map.Grid.Owner;
            var inlet = atmos.GetTileMixture(grid, null, new Vector2i(0, 2))!;
            var outlet = atmos.GetTileMixture(grid, null, new Vector2i(0, -2))!;
            inlet.SetMoles(Gas.Nitrogen, 100);
            inlet.Temperature = 2000f;
            var initial = inlet.TotalMoles + outlet.TotalMoles;
            var user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var consolePower = em.GetComponent<ApcPowerReceiverComponent>(console);
            var toggle = new CombustionTurbineToggleMessage(true)
            {
                Actor = user,
                UiKey = CombustionTurbineConsoleUiKey.Key,
            };
            consolePower.Powered = false;
            em.EventBus.RaiseLocalEvent(console, toggle);
            Assert.That(comp.Enabled, Is.False);

            consolePower.Powered = true;
            em.GetComponent<ApcPowerReceiverComponent>(rotor).Powered = true;
            em.EventBus.RaiseLocalEvent(console, toggle);
            Assert.That(comp.Enabled, Is.True);
            Assert.That(comp.RotorEnergy, Is.Zero);

            const float dt = 0.25f;
            var tick = new AtmosDeviceUpdateEvent(dt,
                (grid, em.GetComponent<GridAtmosphereComponent>(grid), em.GetComponent<GasTileOverlayComponent>(grid)),
                null);
            em.EventBus.RaiseLocalEvent(rotor, ref tick);
            var starterEnergy = comp.StarterLoad * dt;
            Assert.That(comp.Rpm, Is.Positive);
            Assert.That(comp.MolesPerSecond, Is.Zero, "Only the starter turns the stationary rotor.");

            em.EventBus.RaiseLocalEvent(rotor, ref tick);
            starterEnergy += comp.StarterLoad * dt;
            Assert.That(comp.RotorEnergy, Is.GreaterThan(starterEnergy), "Expansion must add useful work.");
            Assert.That(comp.LastGeneration, Is.Positive);
            Assert.That(em.GetComponent<PowerSupplierComponent>(rotor).MaxSupply, Is.Positive);
            Assert.That(comp.MolesPerSecond, Is.Positive);
            Assert.That(comp.ExhaustTemperature, Is.LessThan(inlet.Temperature));
            Assert.That(inlet.TotalMoles + outlet.TotalMoles, Is.EqualTo(initial).Within(0.01f));

            outlet.SetMoles(Gas.Nitrogen, 1000);
            outlet.Temperature = 2000f;
            em.EventBus.RaiseLocalEvent(rotor, ref tick);
            Assert.That(comp.MolesPerSecond, Is.Zero, "Back pressure should stall the turbine.");

            var wires = server.System<SharedWiresSystem>();
            Assert.That(wires.TogglePanel(compressor, em.GetComponent<WiresPanelComponent>(compressor), true), Is.True);
            var slots = server.System<ItemSlotsSystem>();
            Assert.That(slots.TryGetSlot(compressor, "turbine_part", out var slot), Is.True);
            Assert.That(slot!.Locked, Is.False);
            em.EventBus.RaiseLocalEvent(rotor, ref tick);
            Assert.That(comp.Assembly, Is.EqualTo(CombustionTurbineAssembly.PanelOpen));
            Assert.That(comp.Enabled, Is.False);

            var disabled = new AtmosDeviceDisabledEvent();
            em.EventBus.RaiseLocalEvent(rotor, ref disabled);
            Assert.That(em.GetComponent<PowerSupplierComponent>(rotor).MaxSupply, Is.Zero);
            Assert.That(comp.Rpm, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FloorIgniterHonorsPowerAndSwitchSignals()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity("IgniterFloor", map.GridCoords);
            var source = em.GetComponent<IgnitionSourceComponent>(uid);
            var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
            power.Powered = false;
            var on = new SignalReceivedEvent("On");
            em.EventBus.RaiseLocalEvent(uid, ref on);
            Assert.That(source.Ignited, Is.False);

            power.Powered = true;
            var restored = new Content.Shared.Power.PowerChangedEvent(true, 50);
            em.EventBus.RaiseLocalEvent(uid, ref restored);
            Assert.That(source.Ignited, Is.True);
            var off = new SignalReceivedEvent("Off");
            em.EventBus.RaiseLocalEvent(uid, ref off);
            Assert.That(source.Ignited, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
