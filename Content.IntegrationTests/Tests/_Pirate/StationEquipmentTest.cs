// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.OverTemperature;
using Content.Server._Pirate.PowerToggle;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Power.Components;
using Content.Shared._Pirate.MedipenRefiller;
using Content.Shared._Pirate.OverTemperature;
using Content.Shared._Pirate.QuantumTelepad;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.SprayPainter;
using Content.Shared.Temperature;
using Content.Shared.Temperature.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class StationEquipmentTest
{
    [Test]
    public async Task OverheatedLatheLocksOutRestartUntilItCools()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var lathe = em.SpawnAttachedTo("AutolatheHyperConvection", map.GridCoords);
            var receiver = em.GetComponent<ApcPowerReceiverComponent>(lathe);
            var thermal = em.GetComponent<OverTemperatureComponent>(lathe);
            Assert.That(em.GetComponent<TemperatureDamageComponent>(lathe).Enabled, Is.False);
            Assert.That(em.HasComponent<TogglePowerComponent>(lathe), Is.True);

            em.EventBus.RaiseLocalEvent(lathe, new OnTemperatureChangeEvent(500, 300, 200));
            Assert.That(thermal.Status, Is.EqualTo(OverTemperatureStatus.Crit));
            Assert.That(receiver.PowerDisabled, Is.True);
            var restart = new AttemptTogglePowerEvent(true);
            em.EventBus.RaiseLocalEvent(lathe, ref restart);
            Assert.That(restart.Cancelled, Is.True);

            em.EventBus.RaiseLocalEvent(lathe, new OnTemperatureChangeEvent(300, 500, -200));
            Assert.That(thermal.Status, Is.EqualTo(OverTemperatureStatus.Okay));
            Assert.That(receiver.PowerDisabled, Is.True, "Cooling alone must not restart the machine.");
            restart = new AttemptTogglePowerEvent(true);
            em.EventBus.RaiseLocalEvent(lathe, ref restart);
            Assert.That(restart.Cancelled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MedipenRequiresPowerAndCannotOverdrawOrRefillUsedPens()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var solutions = server.System<SharedSolutionContainerSystem>();
            var slots = server.System<ItemSlotsSystem>();
            var filler = em.SpawnAttachedTo("MedipenRefiller", map.GridCoords);
            var pen = em.SpawnAttachedTo("FillableMedipen", map.GridCoords);
            var beaker = em.SpawnAttachedTo("Beaker", map.GridCoords);
            var receiver = em.GetComponent<ApcPowerReceiverComponent>(filler);
            var penComp = em.GetComponent<MedipenComponent>(pen);
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out var source, out var input), Is.True);
            Assert.That(solutions.TryGetSolution(pen, "pen", out _, out var output), Is.True);
            Assert.That(solutions.TryAddReagent(source!.Value, "Water", FixedPoint2.New(20)), Is.True);
            Assert.That(slots.TryInsert(filler, "medipenSlot", pen, null), Is.True);
            Assert.That(slots.TryInsert(filler, "beakerSlot", beaker, null), Is.True);

            void Fill(int volume) => em.EventBus.RaiseLocalEvent(filler, new MedipenRefillerFillMedipenMessage(volume));
            receiver.Powered = false;
            Fill(5);
            Assert.That(input!.Volume.Int(), Is.EqualTo(20));
            receiver.Powered = true;
            var settings = em.GetComponent<MedipenRefillerComponent>(filler);
            var initialDose = settings.CurrentVolume;
            em.EventBus.RaiseLocalEvent(filler,
                new MedipenRefillerApplySettingsMessage("test", settings.CurrentColor, int.MaxValue));
            Assert.That(settings.CurrentVolume, Is.EqualTo(initialDose));
            Fill(0);
            Fill(5);
            Assert.That(output!.Volume.Int(), Is.EqualTo(5));
            penComp.Used = true;
            Fill(1);
            Assert.That(input.Volume.Int(), Is.EqualTo(15));
            penComp.Used = false;
            Fill(int.MaxValue);
            Fill(1);
            Assert.That(output.Volume.Int(), Is.EqualTo(15));
            Assert.That(input.Volume.Int(), Is.EqualTo(5));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task QuantumTransferReservesBothPadsAndUnlinkReleasesBoth()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var links = server.System<DeviceLinkSystem>();
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var source = em.SpawnAttachedTo("QuantumTelepad", map.GridCoords);
            var destination = em.SpawnAttachedTo("QuantumTelepad", map.GridCoords);
            var from = em.GetComponent<QuantumTelepadComponent>(source);
            var to = em.GetComponent<QuantumTelepadComponent>(destination);
            em.GetComponent<ApcPowerReceiverComponent>(source).Powered = true;
            em.GetComponent<ApcPowerReceiverComponent>(destination).Powered = true;
            void ToggleLink() => Assert.That(links.ToggleLink(null, source, destination, "QuantumTelepad", "QuantumTelepad"), Is.True);

            ToggleLink();
            em.EventBus.RaiseLocalEvent(source, new ActivateInWorldEvent(user, source, true));
            Assert.That(from.State, Is.EqualTo(QuantumTelepadState.Teleporting));
            Assert.That(to.State, Is.EqualTo(QuantumTelepadState.ReceiveTeleporting));
            Assert.That(to.Partner, Is.EqualTo(source));
            ToggleLink();
            Assert.That(from.State, Is.EqualTo(QuantumTelepadState.Idle));
            Assert.That(to.State, Is.EqualTo(QuantumTelepadState.Idle));
            Assert.That(from.Partner, Is.Null);
            Assert.That(to.Partner, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PaintedPlasticRetainsItsPrototype()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var plastic = em.SpawnAttachedTo("WallPlastic", map.GridCoords);
            var gold = em.SpawnAttachedTo("WallGold", map.GridCoords);
            var spray = em.SpawnAttachedTo("SprayPainter", map.GridCoords);
            var paint = new EntityPaintedEvent(null, spray, "WallGold", "Walls");
            em.EventBus.RaiseLocalEvent(plastic, ref paint);

            var metadata = em.GetComponent<MetaDataComponent>(plastic);
            Assert.That(metadata.EntityPrototype?.ID, Is.EqualTo("WallPlastic"));
            Assert.That(metadata.EntityName, Is.EqualTo(em.GetComponent<MetaDataComponent>(gold).EntityName));
        });
        await pair.CleanReturnAsync();
    }
}
