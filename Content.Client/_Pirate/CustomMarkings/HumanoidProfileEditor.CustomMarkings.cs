// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.CustomMarkings.UI;
using Content.Shared._Pirate.CustomMarkings;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.Lobby.UI;

/// <summary>
/// The Custom markings card on the Markings tab: the player's markings as tiles to put on and take off, and the
/// button that opens their library.
/// </summary>
public sealed partial class HumanoidProfileEditor
{
    private CustomMarkingLibraryWindow? _customMarkingWindow;
    internal BaseWindow? CustomMarkingPrompt => _customMarkingWindow?.ClosePrompt;
    private int? _customMarkingSlot;
    private CustomMarkingQuickList? _customMarkingList;

    private void InitializeCustomMarkings()
    {
        CustomMarkingsButton.OnPressed += _ => OpenCustomMarkings();
        _customMarkingList = new CustomMarkingQuickList();
        _customMarkingList.OnWornChanged += SetCustomMarkings;
        CustomMarkingsBody.AddChild(_customMarkingList);
        UpdateCustomMarkings();
    }

    /// <summary>Syncs the button with the loaded profile and closes a library opened for the previous one.</summary>
    private void UpdateCustomMarkings()
    {
        // Saving reloads the same slot. ReloadPreview will refresh its library without losing a drawing.
        if (Profile == null || CharacterSlot != _customMarkingSlot)
            CloseCustomMarkings();

        CustomMarkingsCard.Visible = _cfgManager.GetCVar(CustomMarkingCVars.Enabled);
        UpdateCustomMarkingsButton();
        _customMarkingList?.SetWorn(Profile?.CustomMarkings ?? new List<CustomMarking>());
    }

    /// <summary>Turns the tiles to face the way the preview does.</summary>
    private void SetCustomMarkingsDirection(Direction direction)
    {
        _customMarkingList?.SetDirection(direction);
    }

    private void UpdateCustomMarkingsButton()
    {
        CustomMarkingsButton.Text = Loc.GetString("wf-custom-marking-creator-button", ("worn", Profile?.CustomMarkings.Count ?? 0));
    }

    private void OpenCustomMarkings()
    {
        if (Profile == null)
            return;

        if (_customMarkingWindow is { IsOpen: true })
        {
            _customMarkingWindow.FocusLibrary();
            return;
        }

        _customMarkingSlot = CharacterSlot;
        _customMarkingWindow = new CustomMarkingLibraryWindow(() => Profile);
        _customMarkingWindow.SetWorn(Profile.CustomMarkings);
        _customMarkingWindow.OnWornChanged += SetCustomMarkings;
        _customMarkingWindow.OnClose += () => _customMarkingWindow = null;
        _customMarkingWindow.OpenCentered();
    }

    private void SetCustomMarkings(List<CustomMarking> worn)
    {
        if (Profile == null)
            return;

        Profile = Profile.WithCustomMarkings(worn);
        UpdateCustomMarkingsButton();
        // Whichever of the two the change came from, the other shows it.
        _customMarkingList?.SetWorn(worn);
        ReloadProfilePreview();
    }

    private void RefreshCustomMarkingsPreview()
    {
        if (Profile != null && CharacterSlot == _customMarkingSlot)
            _customMarkingWindow?.SetWorn(Profile.CustomMarkings);
    }

    /// <summary>Let a pending save or unsaved drawing veto a user-initiated profile replacement.</summary>
    internal bool TryCloseCustomMarkings()
    {
        _customMarkingWindow?.Close();
        return _customMarkingWindow is not { IsOpen: true };
    }

    private void CloseCustomMarkings()
    {
        _customMarkingWindow?.CloseForProfileChange();
        _customMarkingWindow = null;
    }
}
