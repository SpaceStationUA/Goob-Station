// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Feroxi;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Feroxi;

public sealed class FeroxiWaterBowlTest : InteractionTest
{
    [Test]
    public async Task RepairAfterWelderDeletionAndRepeatedInstantRepairs()
    {
        await SpawnTarget("ClothingHeadFeroxiWaterBowl");
        var bowl = Comp<FeroxiWaterBowlComponent>();

        void Crack()
        {
            var damage = new DamageSpecifier(ProtoMan.Index<DamageTypePrototype>("Blunt"), 5);
            var hit = new DamageModifyEvent(SPlayer, damage, targetPart: TargetBodyPart.Head);
            SEntMan.EventBus.RaiseLocalEvent(STarget!.Value, new InventoryRelayedEvent<DamageModifyEvent>(hit, SPlayer));
            Assert.That(bowl.Cracked, Is.True);
        }

        await Server.WaitAssertion(Crack);
        await InteractUsing(Weld, awaitDoAfters: false);
        Assert.That(bowl.Repair, Is.Not.Null);
        await DeleteHeldEntity();
        await RunTicks(5);
        Assert.That(bowl.Cracked, Is.True);

        await Server.WaitPost(() => SEntMan.System<TagSystem>().AddTag(SPlayer, "InstantDoAfters"));
        await InteractUsing(Weld);
        Assert.That(bowl.Cracked, Is.False);
        Assert.That(bowl.Repair, Is.Null);

        await Server.WaitAssertion(Crack);
        await InteractUsing(Weld);
        Assert.That(bowl.Cracked, Is.False);
        Assert.That(bowl.Repair, Is.Null);
    }
}
