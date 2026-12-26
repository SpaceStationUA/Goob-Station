// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.HisGrace;
using Content.Goobstation.Shared.HisGrace;
using Content.Goobstation.Shared.Sprinting;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Temperature.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Movement;

public sealed class MovementSpeedPredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ClientRefreshKeepsReagentSpeedOnApplicationAndUpdate()
    {
        // Apply hyperzine, then change the modifier on the same status entity.
        foreach (var modifier in new[] { 1.25f, 0.8f })
        {
            await Server.WaitAssertion(() =>
            {
                var effects = SEntMan.System<MovementModStatusSystem>();
                Assert.That(effects.TryUpdateMovementSpeedModDuration(SPlayer, MovementModStatusSystem.ReagentSpeed,
                    TimeSpan.FromSeconds(10), modifier), Is.True);
            });
            await AssertPredictedSpeed(modifier);
        }
    }

    [Test]
    public async Task HisGraceKeepsCurrentHungerBonusWhileSprinting()
    {
        // The vacuum on the test map can trigger a delayed cold slowdown between assertions.
        await Server.WaitPost(() => SEntMan.RemoveComponent<TemperatureSpeedComponent>(SPlayer));
        await AddGravity();
        var toolbox = await SpawnTarget("HisGrace", PlayerCoords);
        await Pickup(toolbox);
        await Server.WaitPost(() => HandSys.TryUseItemInHand(SPlayer));
        await AssertPredictedSpeed(1.4f);

        var sprint = 1f;
        await Server.WaitAssertion(() =>
        {
            var sprinter = SEntMan.GetComponent<SprinterComponent>(SPlayer);
            sprinter.LastSprint = STiming.CurTime - sprinter.TimeBetweenSprints;
            Server.System<SharedSprintingSystem>().ToggleSprint(SPlayer, sprinter, true);
            Assert.That(sprinter.IsSprinting, Is.True);
            sprint = sprinter.SprintSpeedMultiplier;
        });
        await AssertPredictedSpeed(1.4f * sprint);

        await Server.WaitPost(() =>
        {
            var uid = ToServer(toolbox);
            var grace = SEntMan.GetComponent<HisGraceComponent>(uid);
            grace.Hunger = grace.StateThresholds[HisGraceState.Ravenous].Threshold;
            var ev = new HisGraceHungerChangedEvent();
            SEntMan.EventBus.RaiseLocalEvent(uid, ref ev);
        });
        await AssertPredictedSpeed(1.6f * sprint);

        await Server.WaitPost(() => SEntMan.RemoveComponent<HisGraceUserComponent>(SPlayer));
        await AssertPredictedSpeed(sprint);
    }

    private async Task AssertPredictedSpeed(float modifier)
    {
        await Server.WaitAssertion(() =>
        {
            var movement = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(movement.SprintSpeedModifier, Is.EqualTo(modifier).Within(0.001f));
        });
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var movement = CEntMan.GetComponent<MovementSpeedModifierComponent>(CPlayer);
            Assert.That(movement.SprintSpeedModifier, Is.EqualTo(modifier).Within(0.001f));
            // Starting a sprint or changing equipment rebuilds speed locally before the server responds.
            CEntMan.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(CPlayer);
            Assert.That(movement.WalkSpeedModifier, Is.EqualTo(modifier).Within(0.001f));
            Assert.That(movement.SprintSpeedModifier, Is.EqualTo(modifier).Within(0.001f));
        });
    }
}
