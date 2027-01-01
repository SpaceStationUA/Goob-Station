// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Station.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Preferences;
using Content.Shared.Trigger.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

public sealed class StackingExplosiveTest
{
    /// <summary>
    /// An armoured blueshield officer stays up after one or two C4, but not after three going off together.
    /// </summary>
    [Test]
    [TestCase(1, true)]
    [TestCase(2, true)]
    [TestCase(3, false)]
    public async Task ChargesAddUpTheirDamage(int charges, bool standing)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;

        // Damage is spread over the body with some randomness, so check it several times.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var map = await pair.CreateTestMap();
            EntityUid officer = default;
            await server.WaitPost(() => officer = server.System<StationSpawningSystem>()
                .SpawnPlayerMob(map.GridCoords, "BlueshieldOfficer", new HumanoidCharacterProfile(), null));
            await server.WaitRunTicks(5);
            await server.WaitPost(() =>
            {
                for (var i = 0; i < charges; i++)
                {
                    var c4 = entMan.SpawnEntity("C4", map.GridCoords);
                    server.System<TriggerSystem>().Trigger(c4, null, "timer");
                }
            });
            await server.WaitRunTicks(30);

            await server.WaitAssertion(() =>
            {
                var state = entMan.GetComponent<MobStateComponent>(officer).CurrentState;
                TestContext.Out.WriteLine($"{charges} C4: {state}, {entMan.GetComponent<DamageableComponent>(officer).TotalDamage} damage");
                Assert.That(state == MobState.Alive, Is.EqualTo(standing));
                entMan.DeleteEntity(map.MapUid);
            });
        }

        await pair.CleanReturnAsync();
    }
}
