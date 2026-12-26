// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Client._Pirate.Traits.UI;
using Content.Shared.Preferences;
using Content.Shared.Traits;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Traits;

[TestFixture]
public sealed class TraitSelectionPersistenceTest
{
    [TestCase("Tajaran", "TraitNightVision")]
    [TestCase("IPC", "Vampirism")]
    public async Task LoadingProfileDoesNotUsePreviousSpeciesConditions(
        string previousSpecies,
        string traitId)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;

        await client.WaitAssertion(() =>
        {
            using var traitsTab = new TraitsTab();
            var previousProfile = HumanoidCharacterProfile.DefaultWithSpecies(previousSpecies);
            var selectedTrait = new ProtoId<TraitPrototype>(traitId);
            var nextProfile = HumanoidCharacterProfile.DefaultWithSpecies("Human")
                .WithTraitPreferences([selectedTrait]);

            traitsTab.UpdateConditions(previousProfile);

            HashSet<ProtoId<TraitPrototype>> changedTraits = null;
            traitsTab.OnTraitsChanged += traits => changedTraits = new HashSet<ProtoId<TraitPrototype>>(traits);

            traitsTab.SetSelectedTraits(nextProfile.TraitPreferences);
            traitsTab.UpdateConditions(nextProfile);

            Assert.That(changedTraits,
                Is.Null,
                $"Loading {traitId} must not clear it using conditions from {previousSpecies}");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TemporarySpeciesAndBudgetChangesKeepTheDraftUntilItCanBeSaved()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;

        await client.WaitAssertion(() =>
        {
            using var tab = new TraitsTab();
            var warning = tab.FindControl<RichTextLabel>("SelectionWarning");
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithTraitPreferences(
                ["PainNumbness", "BloodDeficiency", "TraitColdWeakness", "Trainability", "Snoring", "TraitNightVision"]);
            tab.OnTraitsChanged += _ => Assert.Fail("Refreshing requirements must not change the draft.");
            tab.SetSelectedTraits(profile.TraitPreferences);
            tab.UpdateConditions(profile);
            Assert.That(tab.CanSave, Is.True);

            tab.UpdateConditions(profile.WithSpecies("IPC"));
            Assert.That(tab.CanSave, Is.False);
            Assert.That(warning.Visible, Is.True);

            tab.UpdateConditions(profile);
            tab.RefreshTraits();
            var checkedTraits = tab.FindControl<BoxContainer>("CategoriesContainer").Children
                .OfType<TraitCategory>().SelectMany(category => category.GetSelectedTraitIds());
            Assert.That(checkedTraits, Is.EquivalentTo(profile.TraitPreferences));
            Assert.That(warning.Visible, Is.False);

            // Losing two points must not silently drop the eight-point night vision trait.
            var overBudget = profile.WithoutTraitPreference("BloodDeficiency", client.ProtoMan);
            tab.SetSelectedTraits(overBudget.TraitPreferences);
            tab.UpdateConditions(overBudget);
            Assert.That(tab.CanSave, Is.False);
            Assert.That(warning.Visible, Is.True);
            Assert.That(checkedTraits, Is.EquivalentTo(overBudget.TraitPreferences));
        });

        await pair.CleanReturnAsync();
    }
}
