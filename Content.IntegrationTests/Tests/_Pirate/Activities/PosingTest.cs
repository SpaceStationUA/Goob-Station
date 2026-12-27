// SPDX-License-Identifier: AGPL-3.0-only

using System.Numerics;
using Content.Client._Pirate.Posing;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._Pirate.Input;
using Content.Shared._Pirate.Posing;
using Content.Shared.ActionBlocker;
using Content.Shared.Standing;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Activities;

public sealed class PosingTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task PoseMovesOnlyTheSpriteAndRestoresControls()
    {
        await AddGravity();
        await RunTicks(5);
        var initialOffset = Vector2.Zero;
        var initialRotation = Angle.Zero;
        await Client.WaitAssertion(() =>
        {
            // The test grid starts weightless. Finish the float animation before measuring the standing pose.
            Client.System<AnimationPlayerSystem>().Stop(CPlayer, "gravity");
            var sprite = CEntMan.GetComponent<SpriteComponent>(CPlayer);
            initialOffset = sprite.Offset;
            initialRotation = sprite.Rotation;
        });

        await PressKey(PosingKeyFunctions.TogglePosing);
        for (var i = 0; i < 8; i++)
            await PressKey(PosingKeyFunctions.PosingOffsetRight);
        await PressKey(PosingKeyFunctions.PosingRotatePositive);
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var pose = SEntMan.GetComponent<PosingComponent>(SPlayer);
            Assert.That(pose.Posing, Is.True);
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.False);
            Assert.That(pose.CurrentOffset, Is.EqualTo(new Vector2(0.3f, 0)));
            Assert.That(pose.CurrentAngle.Degrees, Is.EqualTo(-5).Within(0.001));
        });
        await Client.WaitAssertion(() =>
        {
            Client.System<PosingSystem>().FrameUpdate(0f);
            Assert.That(InputManager.Contexts.ActiveContext.Name, Is.EqualTo("posing"));
            var sprite = CEntMan.GetComponent<SpriteComponent>(CPlayer);
            Assert.That(sprite.Offset, Is.EqualTo(initialOffset + new Vector2(0.3f, 0)));
            Assert.That((sprite.Rotation - initialRotation).Degrees, Is.EqualTo(-5).Within(0.001));
        });

        await PressKey(PosingKeyFunctions.TogglePosing);
        await RunTicks(5);
        await Server.WaitAssertion(() => Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True));
        await Client.WaitAssertion(() =>
        {
            Client.System<PosingSystem>().FrameUpdate(0f);
            Assert.That(InputManager.Contexts.ActiveContext.Name, Is.EqualTo("human"));
            var sprite = CEntMan.GetComponent<SpriteComponent>(CPlayer);
            Assert.That(sprite.Offset, Is.EqualTo(initialOffset));
            Assert.That(sprite.Rotation, Is.EqualTo(initialRotation));
        });

        await PressKey(PosingKeyFunctions.TogglePosing);
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var pose = SEntMan.GetComponent<PosingComponent>(SPlayer);
            Assert.That(pose.Posing, Is.True);
            Assert.That(Server.System<StandingStateSystem>().Down(SPlayer, force: true), Is.True);
            Assert.That(pose.Posing, Is.False);
        });
    }
}
