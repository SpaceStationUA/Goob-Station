// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.DeviceLinking;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Systems;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

[TestOf(typeof(TriggerSystem))]
public sealed class InstantC4SignalTest : InteractionTest
{
    [Test]
    public async Task SignalStartsTimerByDefault()
    {
        await SpawnTarget("C4");
        await PressSignaller();
        await RunSeconds(2);
        Assert.That(HasComp<ActiveTimerTriggerComponent>());
    }

    [Test]
    public async Task NoDelayDetonatesOnSignal()
    {
        await SpawnTarget("C4");
        await PickNoDelay();
        await RunSeconds(2);
        Assert.That(SEntMan.Deleted(STarget!.Value), Is.False, "Picking the delay must not arm it.");

        await PressSignaller();
        await RunSeconds(1);
        Assert.That(SEntMan.Deleted(STarget!.Value));
    }

    private async Task PickNoDelay()
    {
        await Server.WaitAssertion(() =>
        {
            var text = Loc.GetString("timer-trigger-verb-set", ("time", 0d));
            Assert.That(text, Does.Not.Contain("0"), "A zero delay has its own wording.");
            var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(STarget!.Value, SPlayer, typeof(AlternativeVerb));
            verbs.Single(v => v.Text == text).Act!();
            Assert.That(Comp<TimerTriggerComponent>().Delay, Is.EqualTo(TimeSpan.Zero));
        });
        await RunTicks(5);
    }

    private async Task PressSignaller()
    {
        await Server.WaitAssertion(() =>
        {
            var links = SEntMan.System<SharedDeviceLinkSystem>();
            var signaller = SEntMan.SpawnEntity("RemoteSignaller", SEntMan.GetCoordinates(TargetCoords));
            links.SaveLinks(null, signaller, STarget!.Value, [("Pressed", "Trigger")]);
            Assert.That(SEntMan.GetComponent<DeviceLinkSourceComponent>(signaller).LinkedPorts, Does.ContainKey(STarget.Value));
            links.InvokePort(signaller, "Pressed");
        });
    }
}
