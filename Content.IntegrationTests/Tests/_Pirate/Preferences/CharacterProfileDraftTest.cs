// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Server.Preferences.Managers;
using Content.Shared.Preferences;
using Content.Shared.Traits;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Preferences;

[TestFixture]
public sealed class CharacterProfileDraftTest
{
    [Test]
    public async Task LobbyPreservesDraftUntilPlayerConfirmsSlotChange()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var client = pair.Client;
        var preferences = client.ResolveDependency<IClientPreferencesManager>();
        var serverPreferences = pair.Server.ResolveDependency<IServerPreferencesManager>();
        var user = client.User!.Value;
        ProtoId<TraitPrototype>[] traits =
            ["PainNumbness", "BloodDeficiency", "TraitColdWeakness", "Trainability", "Snoring", "TraitNightVision"];
        LobbyGui lobby = default!;
        CharacterSetupGui setup = default!;
        HumanoidProfileEditor editor = default!;
        HumanoidCharacterProfile draft = default!;

        await client.WaitPost(() =>
        {
            preferences.UpdateCharacter(HumanoidCharacterProfile.DefaultWithSpecies("Human"), 0);
            preferences.CreateCharacter(HumanoidCharacterProfile.DefaultWithSpecies("Human"));
        });
        await pair.RunTicksSync(5);
        var original = serverPreferences.GetPreferences(user).SelectedCharacter;
        await client.WaitAssertion(() =>
        {
            lobby = (LobbyGui) client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            editor = setup.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            Assert.That(editor.IsDirty, Is.False, "Loading and normalizing the profile must not create edits.");
            draft = editor.Profile!.WithTraitPreferences(["TraitNightVision"]);
            editor.Profile = draft;
            editor.IsDirty = true;
        });

        await Click(() => lobby.CharacterPreview.CharacterSetupButton);
        await Click(() => lobby.ReadyButton);
        await client.WaitAssertion(() =>
        {
            Assert.That(lobby.ReadyButton.Pressed, Is.False);
            Assert.That(setup.SavePanel?.IsOpen, Is.True);
            setup.SavePanel!.Close();
            Assert.That(editor.Profile, Is.SameAs(draft));
        });

        await Click(OtherSlot);
        await Click(() => setup.SavePanel!.CancelButton);
        await client.WaitAssertion(() =>
        {
            Assert.That(preferences.Preferences!.SelectedCharacterIndex, Is.Zero);
            Assert.That(editor.Profile, Is.SameAs(draft));
        });

        // Saving an over-budget draft cannot silently remove the trait and switch away.
        await Click(OtherSlot);
        await Click(() => setup.SavePanel!.SaveButton);
        await client.WaitAssertion(() =>
        {
            Assert.That(editor.CharacterSlot, Is.Zero);
            Assert.That(editor.Profile, Is.SameAs(draft));
            Assert.That(editor.IsSaving, Is.False);
            // Invalid markup throws during local validation. The player must be able to correct it and retry.
            draft = draft.WithTraitPreferences(traits);
            editor.Profile = draft.WithPersonalityDescription("[");
            editor.TrySave();
            Assert.That(editor.IsSaving, Is.False);
            Assert.That(editor.IsDirty, Is.True);
            Assert.That(editor.FindControl<RichTextLabel>("SaveStatus").Visible, Is.True);
            editor.Profile = draft;
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
            Assert.That(serverPreferences.GetPreferences(user).SelectedCharacter, Is.SameAs(original)));

        await Click(OtherSlot);
        await Click(() => setup.SavePanel!.SaveButton);
        await client.WaitAssertion(() =>
        {
            Assert.That(editor.IsSaving, Is.True);
            Assert.That(editor.CharacterSlot, Is.Zero);
            Assert.That(preferences.Preferences!.SelectedCharacterIndex, Is.Zero);
        });

        for (var i = 0; i < 60 && editor.IsSaving; i++)
            await pair.RunTicksSync(1);

        await client.WaitAssertion(() =>
        {
            Assert.That(editor.IsSaving, Is.False);
            Assert.That(editor.CharacterSlot, Is.EqualTo(1));
            AssertSaved(preferences.Preferences!);
        });
        await pair.RunTicksSync(5); // Deliver the selection sent after the acknowledgement.
        await pair.Server.WaitAssertion(() => AssertSaved(serverPreferences.GetPreferences(user)));

        // Simulate a stale editor. The server has already removed this slot.
        await client.WaitPost(() =>
        {
            client.ResolveDependency<IClientNetManager>().ClientSendMessage(new MsgDeleteCharacter { Slot = 1 });
            draft = editor.Profile!.WithTraitPreferences(["Snoring"]);
            editor.Profile = draft;
            editor.IsDirty = true;
        });
        await Click(OtherSlot);
        await Click(() => setup.SavePanel!.SaveButton);
        await pair.RunTicksSync(10);
        await client.WaitAssertion(() =>
        {
            Assert.That(editor.IsSaving, Is.False);
            Assert.That(editor.IsDirty, Is.True);
            Assert.That(editor.Profile, Is.SameAs(draft));
            Assert.That(editor.CharacterSlot, Is.EqualTo(1));
            Assert.That(editor.FindControl<RichTextLabel>("SaveStatus").Visible, Is.True);
        });
        await pair.Server.WaitAssertion(() => Assert.That(serverPreferences.GetPreferences(user).Characters.ContainsKey(1), Is.False));
        await pair.CleanReturnAsync();

        void AssertSaved(PlayerPreferences saved)
        {
            Assert.That(saved.SelectedCharacterIndex, Is.EqualTo(1));
            Assert.That(((HumanoidCharacterProfile) saved.Characters[0]).TraitPreferences, Is.EquivalentTo(traits));
        }

        CharacterPickerButton OtherSlot() => setup.FindControl<BoxContainer>("Characters")
            .Children.OfType<CharacterPickerButton>().Single(button => !button.Pressed);

        async Task Click(Func<BaseButton> find)
        {
            BaseButton button = default!;
            await client.WaitPost(() =>
            {
                button = find();
                button.Mode = BaseButton.ActionMode.Press;
                button.MuteSounds = true;
            });
            var screen = new ScreenCoordinates(Vector2.Zero, default);
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(
                    EngineKeyFunctions.UIClick, state, screen, false, Vector2.Zero, Vector2.Zero));
        }
    }
}
