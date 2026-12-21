// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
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
}
