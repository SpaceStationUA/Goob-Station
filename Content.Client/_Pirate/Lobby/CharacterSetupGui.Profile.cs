// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Preferences;

namespace Content.Client.Lobby.UI;

public sealed partial class CharacterSetupGui
{
    internal CharacterSetupGuiSavePanel? SavePanel { get; private set; }

    internal void ReloadProfile()
    {
        SavePanel?.Close();
        ReloadCharacterPickers();
        _profileEditor.SetProfile(
            (HumanoidCharacterProfile?) _preferencesManager.Preferences?.SelectedCharacter,
            _preferencesManager.Preferences?.SelectedCharacterIndex);
    }

    /// <summary>Protect the current draft before leaving it in the lobby or in game.</summary>
    internal void ConfirmProfileChange(Action proceed)
    {
        if (_profileEditor.IsSaving)
            return;

        if (SavePanel is { IsOpen: true } open)
        {
            open.MoveToFront();
            return;
        }

        if (!_profileEditor.TryCloseCustomMarkings())
            return;

        if (_profileEditor.Profile == null || !_profileEditor.IsDirty)
        {
            proceed();
            return;
        }

        var panel = SavePanel = new CharacterSetupGuiSavePanel();
        panel.OnClose += () => SavePanel = null;
        panel.SaveButton.OnPressed += _ => Confirm(true);
        panel.NoSaveButton.OnPressed += _ => Confirm(false);
        panel.OpenCentered();

        void Confirm(bool save)
        {
            if (panel != SavePanel)
                return;

            panel.Close();
            // The player may have opened a drawing while the question was visible.
            if (!_profileEditor.TryCloseCustomMarkings())
                return;

            if (save)
                _profileEditor.TrySave(proceed);
            else
                proceed();
        }
    }
}
