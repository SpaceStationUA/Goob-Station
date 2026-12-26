// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Client._Pirate.Traits.UI;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Players.PlayTimeTracking;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Preferences;
using Content.Shared.Traits;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Log;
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
            using var editor = new HumanoidProfileEditor(
                client.ResolveDependency<IClientPreferencesManager>(),
                client.ResolveDependency<IConfigurationManager>(),
                client.EntMan,
                client.ResolveDependency<IFileDialogManager>(),
                client.ResolveDependency<ILogManager>(),
                client.ResolveDependency<IPlayerManager>(),
                client.ResolveDependency<IPrototypeManager>(),
                client.ResolveDependency<IResourceManager>(),
                client.ResolveDependency<JobRequirementsManager>(),
                client.ResolveDependency<MarkingManager>());
            var tab = editor.FindControl<TraitsTab>("TraitsTab");
            var warning = tab.FindControl<RichTextLabel>("SelectionWarning");
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithTraitPreferences(
                ["PainNumbness", "BloodDeficiency", "TraitColdWeakness", "Trainability", "Snoring", "TraitNightVision"]);
            var saves = 0;
            editor.Save += () => saves++;
            editor.CharacterSlot = 0;
            editor.Profile = profile;
            editor.RefreshTraits();
            Assert.That(tab.CanSave, Is.True);

            editor.Profile = editor.Profile.WithSpecies("IPC");
            editor.RefreshTraits();
            Assert.That(editor.TrySave(), Is.False);
            Assert.That(warning.Visible, Is.True);
            Assert.That(editor.Profile.TraitPreferences, Is.EquivalentTo(profile.TraitPreferences));

            editor.Profile = editor.Profile.WithSpecies("Human");
            editor.RefreshTraits();
            tab.RefreshTraits();
            var checkedTraits = tab.FindControl<BoxContainer>("CategoriesContainer").Children
                .OfType<TraitCategory>().SelectMany(category => category.GetSelectedTraitIds());
            Assert.That(checkedTraits, Is.EquivalentTo(profile.TraitPreferences));
            Assert.That(warning.Visible, Is.False);

            // Losing two points must not silently drop the eight-point night vision trait.
            editor.Profile = editor.Profile.WithoutTraitPreference("BloodDeficiency", client.ProtoMan);
            Assert.That(editor.TrySave(), Is.False);
            Assert.That(warning.Visible, Is.True);
            Assert.That(editor.Profile.TraitPreferences, Does.Contain(new ProtoId<TraitPrototype>("TraitNightVision")));
            Assert.That(saves, Is.Zero);

            editor.Profile = editor.Profile.WithTraitPreference("BloodDeficiency", client.ProtoMan);
            Assert.That(editor.TrySave(), Is.True);
            Assert.That(editor.Profile.TraitPreferences, Is.EquivalentTo(profile.TraitPreferences));
            Assert.That(saves, Is.EqualTo(1));
        });

        await pair.CleanReturnAsync();
    }
}
