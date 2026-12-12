// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable

using System.Globalization;
using System.Linq;
using Content.Pirate.Shared.Spy;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Shared._Pirate.Spy;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class SpyAdminVerbTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task MakeSpyUsesSharedBoardWithoutChangingNaturalSelection(bool existingRule)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var localization = server.ResolveDependency<ILocalizationManager>();
            var culture = localization.DefaultCulture;
            try
            {
                localization.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var em = server.EntMan;
                var ticker = server.System<GameTicker>();
                EntityUid original = default;
                if (existingRule)
                    Assert.That(ticker.StartGameRule("SpyRuleRoundstart", out original), Is.True);

                var session = pair.Player!;
                var player = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var minds = server.System<MindSystem>();
                var mind = minds.CreateMind(session.UserId, session.Name);
                minds.TransferTo(mind, player, mind: mind.Comp);
                var pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
                Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(player, pda), Is.True);

                var verbs = server.System<SharedVerbSystem>();
                var text = localization.GetString("admin-verb-text-make-spy");
                Verb? MakeSpyVerb() => verbs.GetLocalVerbs(player, player, typeof(Verb))
                    .SingleOrDefault(v => v.Category == VerbCategory.Antag && v.Text == text);

                var verb = MakeSpyVerb();
                Assert.That(verb, Is.Not.Null);
                verb!.Act!();
                Assert.That(MakeSpyVerb(), Is.Null);

                var rule = ticker.GetActiveGameRules().Single(id => em.HasComponent<SpyRuleComponent>(id));
                var selection = em.GetComponent<AntagSelectionComponent>(rule);
                if (existingRule)
                    Assert.That(rule, Is.EqualTo(original));
                else
                    Assert.That(selection.AssignmentComplete, Is.True);
                Assert.That(selection.Definitions.Single().LateJoinAdditional, Is.EqualTo(existingRule));
                Assert.That(server.System<SharedRoleSystem>().MindHasRole<SpyRoleComponent>(mind.Owner, out var role), Is.True);
                Assert.That(role!.Value.Comp2.Rule, Is.EqualTo(rule));
                Assert.That(em.GetComponent<SpyUplinkComponent>(pda).Rule, Is.EqualTo(rule));
            }
            finally
            {
                localization.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
