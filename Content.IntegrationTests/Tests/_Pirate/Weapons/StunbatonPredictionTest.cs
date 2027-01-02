// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Weapons.DelayedKnockdown;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Timing;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

public sealed class StunbatonPredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(50f, false)] // Still switched on, but only enough charge for a heavy attack.
    [TestCase(100f, true)]
    public async Task LightSelfHitOnlySchedulesKnockdownOnServer(float charge, bool poweredHit)
    {
        var baton = await PlaceInHands("Stunbaton");
        await Server.WaitPost(() => Server.System<SharedBatterySystem>().SetCharge(ToServer(baton), charge));
        await RunTicks(5);

        await Client.WaitAssertion(() =>
        {
            var weapon = ToClient(baton);
            Assert.That(Client.System<ItemToggleSystem>().IsActivated(weapon), Is.True);
            CEntMan.EventBus.RaiseLocalEvent(weapon,
                new MeleeHitEvent([CPlayer], CPlayer, weapon, new DamageSpecifier(), null, ToClient(PlayerCoords)));

            Assert.That(CEntMan.HasComponent<DelayedKnockdownComponent>(CPlayer), Is.False);
            Assert.That(Client.System<UseDelaySystem>().IsDelayed(weapon, "stunbaton"), Is.EqualTo(poweredHit));
            Assert.That(Client.System<SharedBatterySystem>().GetCharge(weapon), Is.EqualTo(charge));
        });

        await Server.WaitAssertion(() =>
        {
            var weapon = ToServer(baton);
            SEntMan.EventBus.RaiseLocalEvent(weapon,
                new MeleeHitEvent([SPlayer], SPlayer, weapon, new DamageSpecifier(), null, ToServer(PlayerCoords)));

            Assert.That(SEntMan.HasComponent<DelayedKnockdownComponent>(SPlayer), Is.EqualTo(poweredHit));
            Assert.That(Server.System<SharedBatterySystem>().GetCharge(weapon), Is.EqualTo(poweredHit ? 0f : charge));
        });
    }
}
