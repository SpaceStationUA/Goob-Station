// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Pager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Radio.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Service;

public sealed class StationServiceTest : InteractionTest
{
    [Test]
    public async Task WelcomeKeyKeepsDepartmentChannel()
    {
        await SpawnTarget("ClothingHeadsetMedical");
        await InteractUsing("PirateGreetingKey");
        var headset = Comp<EncryptionKeyHolderComponent>();
        Assert.That(headset.Channels.Contains("PirateGreeting"), Is.True);
        Assert.That(headset.Channels.Contains("Common"), Is.True);
        Assert.That(headset.DefaultChannel, Is.EqualTo("Medical"));
    }

    [Test]
    public async Task PdaTogglesPersonalBellLink()
    {
        var bell = await SpawnTarget("DeskBell");
        var pda = ToServer(await PlaceInHands("PassengerPDA"));
        await Interact();
        Assert.That(Comp<PagerBellComponent>(bell).LinkedPdas.Contains(pda), Is.True);
        await Interact();
        Assert.That(Comp<PagerBellComponent>(bell).LinkedPdas, Is.Empty);
    }

    [Test]
    public async Task GlassRackKeepsOverflowInGlasses()
    {
        var rack = ToServer(await SpawnTarget("PirateGlassDryingRack"));
        await Server.WaitAssertion(() =>
        {
            var storage = Server.System<SharedStorageSystem>();
            var solutions = Server.System<SharedSolutionContainerSystem>();
            var coords = SEntMan.GetCoordinates(TargetCoords);
            for (var i = 0; i < 3; i++)
            {
                var glass = SEntMan.SpawnAttachedTo("DrinkGlass", coords);
                Assert.That(solutions.TryGetDrainableSolution(glass, out var source, out var drink), Is.True);
                Assert.That(solutions.TryAddReagent(source!.Value, "Water", 30), Is.True);
                Assert.That(storage.Insert(rack, glass, out _, playSound: false), Is.True);
                Assert.That(drink!.Volume, Is.EqualTo(FixedPoint2.New(i == 2 ? 30 : 0)));
            }

            Assert.That(solutions.TryGetSolution(rack, "tray", out _, out var tray), Is.True);
            Assert.That(tray!.Volume, Is.EqualTo(FixedPoint2.New(60)));
            var paper = SEntMan.SpawnAttachedTo("Paper", coords);
            Assert.That(storage.CanInsert(rack, paper, out _), Is.False);
        });
    }
}
