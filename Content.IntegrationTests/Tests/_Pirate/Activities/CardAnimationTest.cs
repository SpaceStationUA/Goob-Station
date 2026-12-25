// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Animations;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._EstacaoPirata.Cards.Stack;
using Content.Shared._ST.Interaction;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Activities;

public sealed class CardAnimationTest : InteractionTest
{
    [TestCase("CardSc2OfClubsBlack", "back_black")]
    [TestCase("CardHandBase", "back_nanotrasen")]
    public async Task PublicAnimationsOnlyShowTheCardBack(string prototype, string back)
    {
        var target = await SpawnTarget(prototype);
        if (prototype == "CardHandBase")
        {
            await Server.WaitAssertion(() =>
            {
                var hand = STarget!.Value;
                var coords = SEntMan.GetComponent<TransformComponent>(hand).Coordinates;
                var stacks = SEntMan.System<CardStackSystem>();
                foreach (var id in new[] { "CardSc2OfClubsNanotrasen", "CardSc3OfClubsNanotrasen" })
                    Assert.That(stacks.TryInsertCard(hand, SEntMan.SpawnAtPosition(id, coords)), Is.True);
            });
            await RunTicks(5);
        }

        await Client.WaitAssertion(() =>
        {
            var source = CTarget!.Value;
            var sprites = CEntMan.System<SpriteSystem>();
            // Reproduce the client seeing a face-up sprite when the animation arrives.
            sprites.LayerSetRsiState(source, 0, "clubs2");
            var coords = CEntMan.GetComponent<TransformComponent>(source).Coordinates;
            CEntMan.System<EntityPickupAnimationSystem>().AnimateEntityPickup(source, coords, Vector2.Zero, Angle.Zero);
            CEntMan.EventBus.RaiseEvent(EventSource.Local, new StellarInteractionParticleEvent(
                CEntMan.GetNetEntity(CPlayer), null, target, false, StellarInteractionParticleType.InHand));

            foreach (var id in new[] { "clientsideclone", "StellarInteractionParticleUse" })
            {
                var effect = CEntMan.EntityQuery<MetaDataComponent>().Single(m => m.EntityPrototype?.ID == id).Owner;
                Assert.That(sprites.LayerGetRsiState(effect, 0).ToString(), Is.EqualTo(back));
                Assert.That(sprites.LayerExists(effect, 1), Is.False);
            }

            Assert.That(sprites.LayerGetRsiState(source, 0).ToString(), Is.EqualTo("clubs2"));
        });
        await RunTicks(80);
    }
}
