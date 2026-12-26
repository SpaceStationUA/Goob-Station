// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;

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
        LobbyGui lobby = default!;
        CharacterSetupGui setup = default!;
        HumanoidProfileEditor editor = default!;
        HumanoidCharacterProfile draft = default!;

        await client.WaitAssertion(() =>
        {
            preferences.CreateCharacter(HumanoidCharacterProfile.DefaultWithSpecies("Human"));
            lobby = (LobbyGui) client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            editor = setup.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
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
            editor.Profile = draft.WithTraitPreferences(["Snoring"]);
        });

        await Click(OtherSlot);
        await Click(() => setup.SavePanel!.SaveButton);
        await client.WaitAssertion(() =>
        {
            Assert.That(editor.CharacterSlot, Is.EqualTo(1));
            var saved = (HumanoidCharacterProfile) preferences.Preferences!.Characters[0];
            Assert.That(saved.TraitPreferences.Select(id => id.Id), Is.EquivalentTo(new[] { "Snoring" }));
        });
        await pair.CleanReturnAsync();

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
