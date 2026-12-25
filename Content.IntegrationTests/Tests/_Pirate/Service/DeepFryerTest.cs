// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Cooking;
using Content.Goobstation.Shared.Cooking.Components;
using Content.Server.Power.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Whitelist;

namespace Content.IntegrationTests.Tests._Pirate.Service;

[TestFixture]
public sealed class DeepFryerTest
{
    [Test]
    public async Task OilPowerAndDiskProtection()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var appliances = server.System<CookingApplianceSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var whitelist = server.System<EntityWhitelistSystem>();
        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity("KitchenDeepFryer", map.GridCoords);
            var fryer = em.GetComponent<DeepFryerComponent>(uid);
            var appliance = em.GetComponent<CookingApplianceComponent>(uid);
            var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
            var disk = em.SpawnEntity("NukeDisk", map.GridCoords);
            var potato = em.SpawnEntity("FoodPotato", map.GridCoords);
            Assert.That(whitelist.CheckBoth(disk, appliance.Blacklist, appliance.Whitelist), Is.False);
            Assert.That(whitelist.CheckBoth(potato, appliance.Blacklist, appliance.Whitelist), Is.True);

            power.Powered = false;
            Assert.That(appliances.IsActive((uid, appliance)), Is.False);
            power.Powered = true;
            Assert.That(appliances.IsActive((uid, appliance)), Is.True);
            Assert.That(solutions.TryGetSolution(uid, fryer.Solution, out var vat, out _), Is.True);
            solutions.RemoveReagent(vat!.Value, "Cornoil", 51);
            Assert.That(appliances.IsActive((uid, appliance)), Is.False);
            solutions.TryAddReagent(vat.Value, "OilOlive", 1);
            Assert.That(appliances.IsActive((uid, appliance)), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
