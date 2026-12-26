// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.Globalization;
using System.Linq;
using Content.Client._Pirate.MarkingToggles;
using Content.Shared._Pirate.CustomMarkings;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.MarkingToggles;

/// <summary>A player hides and shows their own species and custom markings mid-round.</summary>
[TestFixture]
[TestOf(typeof(Server._Pirate.MarkingToggles.MarkingToggleSystem))]
public sealed class MarkingToggleTest
{
    private const string MobProto = "MobHuman";
    private const string Hair = "HumanHairAfro";
    private const string Injury = "HeadTwisting";
    private const string Eyes = "LesserShadowlingEyes";
    private const int MaxWaitTicks = 60;

    private static readonly CustomMarking Custom = new(new string('7', CustomMarkingRules.HashLength), CustomMarkingPlacement.Skin);

    [Test]
    public async Task TogglesOwnMarkings()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entMan = server.EntMan;
        var humanoidSys = entMan.System<SharedHumanoidAppearanceSystem>();
        var map = await pair.CreateTestMap();
        var body = EntityUid.Invalid;

        await server.WaitPost(() =>
        {
            body = entMan.SpawnEntity(MobProto, map.GridCoords);
            var humanoid = entMan.GetComponent<HumanoidAppearanceComponent>(body);
            // Duplicate cosmetics share one layer. A forced status cue protects even a duplicate cosmetic.
            humanoid.MarkingSet.Markings[MarkingCategories.Hair] = [new(Hair, 1), new(Hair, 1)];
            humanoid.MarkingSet.Markings[MarkingCategories.Head] = [new(Injury, 1)];
            humanoidSys.AddMarking(body, Injury, Color.Red, forced: true);
            humanoidSys.AddMarking(body, Eyes, Color.Red, forced: true);
            humanoid.CustomMarkings.Add(Custom);
            entMan.Dirty(body, humanoid);
            server.PlayerMan.SetAttachedEntity(pair.Player!, body);
        });
        await pair.RunTicksSync(5);

        var clientBody = pair.ToClientUid(body);
        var toggles = client.System<MarkingToggleSystem>();

        // The verb is on the player's own body.
        var localization = client.ResolveDependency<ILocalizationManager>();
        var previousCulture = localization.DefaultCulture;
        await client.WaitAssertion(() =>
        {
            try
            {
                localization.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var verbText = localization.GetString("wf-marking-toggle-verb");
                var verbs = client.System<SharedVerbSystem>().GetLocalVerbs(clientBody, clientBody, typeof(Verb));
                Assert.That(verbs.Any(v => v.Text == verbText), Is.True);
            }
            finally
            {
                localization.SetCulture(previousCulture!);
            }
        });

        await client.WaitPost(() =>
        {
            toggles.SetVisible(MarkingCategories.Head, Injury, false);
            toggles.SetVisible(MarkingCategories.Head, Eyes, false);
            toggles.SetVisible(MarkingCategories.Hair, Hair, false);
            toggles.SetVisible(Custom, false);
        });
        await WaitFor(pair, () => BothHairCopies(client.EntMan, clientBody, false) && Hidden(client.EntMan, clientBody),
            "the client to see both markings hidden");

        await server.WaitAssertion(() =>
        {
            Assert.That(BothHairCopies(entMan, body, false), Is.True);
            var head = entMan.GetComponent<HumanoidAppearanceComponent>(body).MarkingSet.Markings[MarkingCategories.Head];
            Assert.That(head, Has.Count.EqualTo(3));
            Assert.That(head.Select(m => m.Visible), Has.All.True, "forced markings cannot be hidden through a network request");
            var trauma = entMan.SpawnEntity("FaceMutilation", map.GridCoords);
            var injury = entMan.GetComponent<TraumaComponent>(trauma);
            injury.TraumaTarget = body;
            injury.MarkingId = Injury;
            var healed = new TraumaBeingRemovedEvent((trauma, injury), body, injury.TraumaSeverity, injury.TraumaType);
            entMan.EventBus.RaiseLocalEvent(trauma, ref healed);
            Assert.That(head.Single(marking => marking.MarkingId == Injury).Forced, Is.False, "healing leaves the cosmetic intact");
            entMan.DeleteEntity(trauma);
            Assert.That(Hidden(entMan, body), Is.True);
            Assert.That(entMan.GetComponent<HumanoidAppearanceComponent>(body).CustomMarkings, Does.Contain(Custom),
                "a hidden custom marking is still worn");
        });

        await client.WaitPost(() =>
        {
            toggles.SetVisible(MarkingCategories.Hair, Hair, true);
            toggles.SetVisible(Custom, true);
        });
        await WaitFor(pair, () => BothHairCopies(client.EntMan, clientBody, true) && !Hidden(client.EntMan, clientBody),
            "the client to see both markings shown again");

        await server.WaitAssertion(() =>
        {
            var humanoid = entMan.GetComponent<HumanoidAppearanceComponent>(body);
            humanoid.MarkingSet.Markings[MarkingCategories.Tail] = [new Marking("LizardTailSmooth", 2) { Visible = false }];
            var appearance = server.System<Content.Server.Humanoid.HumanoidAppearanceSystem>();
            foreach (var id in new[] { "LizardTailSmoothAnimated", "LizardTailSmooth" })
            {
                appearance.SetMarkingId(body, MarkingCategories.Tail, 0, id);
                var tail = humanoid.MarkingSet.Markings[MarkingCategories.Tail].Single();
                Assert.That(tail.MarkingId, Is.EqualTo(id));
                Assert.That(tail.Visible, Is.False, "switching wagging on or off must not reveal a hidden tail");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static bool BothHairCopies(IEntityManager entMan, EntityUid body, bool visible)
    {
        var humanoid = entMan.GetComponent<HumanoidAppearanceComponent>(body);
        return humanoid.MarkingSet.Markings.TryGetValue(MarkingCategories.Hair, out var hair)
               && hair.Count(m => m.MarkingId == Hair && m.Visible == visible) == 2;
    }

    private static bool Hidden(IEntityManager entMan, EntityUid body)
    {
        return entMan.GetComponent<HumanoidAppearanceComponent>(body).HiddenCustomMarkings.Contains(Custom);
    }

    private static async Task WaitFor(Pair.TestPair pair, Func<bool> condition, string what)
    {
        for (var i = 0; i < MaxWaitTicks && !condition(); i++)
        {
            await pair.RunTicksSync(1);
        }

        Assert.That(condition(), Is.True, $"Timed out waiting for {what}.");
    }
}
