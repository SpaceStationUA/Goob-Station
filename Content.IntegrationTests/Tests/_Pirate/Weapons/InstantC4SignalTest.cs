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
    public async Task SignalDetonatesAtOnceByDefault()
    {
        await SpawnTarget("C4");
        await RunSeconds(2);
        Assert.That(SEntMan.Deleted(STarget!.Value), Is.False, "It must not go off by itself.");

        await PressSignaller();
        await RunSeconds(1);
        Assert.That(SEntMan.Deleted(STarget!.Value));
    }

    [Test]
    public async Task SignalStartsChosenDelay()
    {
        await SpawnTarget("C4");
        await PickDelay(10);
        await PressSignaller();
        await RunSeconds(2);
        Assert.That(HasComp<ActiveTimerTriggerComponent>());
    }

    [Test]
    public async Task NoDelayCanBePickedAgain()
    {
        await SpawnTarget("C4");
        await PickDelay(10);
        await PickDelay(0);
        await PressSignaller();
        await RunSeconds(1);
        Assert.That(SEntMan.Deleted(STarget!.Value));
    }

    private async Task PickDelay(double seconds)
    {
        await Server.WaitAssertion(() =>
        {
            var text = Loc.GetString("timer-trigger-verb-set", ("time", seconds));
            Assert.That(text.Contains(seconds.ToString()), Is.EqualTo(seconds > 0), "A zero delay has its own wording.");
            var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(STarget!.Value, SPlayer, typeof(AlternativeVerb));
            verbs.Single(v => v.Text == text).Act!();
            Assert.That(Comp<TimerTriggerComponent>().Delay, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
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
