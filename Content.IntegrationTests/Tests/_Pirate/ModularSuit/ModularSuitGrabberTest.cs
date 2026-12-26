// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Server.ModularSuit;
using Content.Pirate.Shared.ModularSuit;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.ModularSuit;

[TestFixture]
public sealed class ModularSuitGrabberTest
{
    [Test]
    public async Task DeletingDeployedGrabberReleasesCargo()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var containers = server.System<SharedContainerSystem>();
        EntityUid crate = default, tool = default;

        await server.WaitAssertion(() =>
        {
            var wearer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var suit = em.SpawnAttachedTo("ClothingModularControllerStandard", map.GridCoords);
            var module = em.SpawnAttachedTo("GrabberSuitModule", map.GridCoords);
            var modules = containers.GetContainer(suit, SharedModularSuitSystem.ModuleContainer);
            Assert.That(containers.Insert(module, modules), Is.True);

#pragma warning disable RA0002 // Set up an installed, active module as in ModularSuitEmpShieldIntegrationTest.
            var controller = em.GetComponent<ModularSuitComponent>(suit);
            controller.Wearer = wearer;
            controller.Active = true;
            em.GetComponent<ModularSuitModuleComponent>(module).IsActive = true;
#pragma warning restore RA0002

            var installed = new ModularSuitInstalledEvent(suit, wearer);
            em.EventBus.RaiseLocalEvent(module, ref installed);
            tool = em.GetComponent<ModularSuitItemModuleComponent>(module).HandItem!.Value;
            crate = em.SpawnAttachedTo("CrateGenericSteel", map.GridCoords);
            var storage = containers.GetContainer(tool, ModularSuitGrabberModuleSystem.Container);
            Assert.That(containers.Insert(crate, storage), Is.True);

            em.DeleteEntity(module);
            Assert.That(storage.ContainedEntities, Is.Empty);
        });

        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(tool), Is.False);
            Assert.That(em.EntityExists(crate), Is.True);
            Assert.That(containers.TryGetContainingContainer(crate, out _), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
