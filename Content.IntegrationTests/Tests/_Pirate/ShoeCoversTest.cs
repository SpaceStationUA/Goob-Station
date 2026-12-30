// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Shared.ShoeCovers.Components;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class ShoeCoversTest : InteractionTest
{
    [TestCase("ClothingShoesColorWhite", true)]
    [TestCase("ClothingShoesClown", false)]
    public async Task OnlyWrapEligibleShoesOnce(string prototype, bool eligible)
    {
        await SpawnTarget(prototype);
        var shoes = STarget!.Value;
        var covers = ToServer(await PlaceInHands("ShoeCovers"));
        await Interact();
        await RunTicks(2);
        Assert.That(SEntMan.HasComponent<WrappedShoesComponent>(shoes), Is.EqualTo(eligible));
        Assert.That(SEntMan.EntityExists(covers), Is.EqualTo(!eligible));
        if (!eligible)
            return;

        var spare = ToServer(await PlaceInHands("ShoeCovers"));
        await Interact();
        await RunTicks(2);
        Assert.That(SEntMan.EntityExists(spare), Is.True);
    }
}
