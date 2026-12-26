// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Preferences;

namespace Content.Client.Lobby;

public sealed partial class ClientPreferencesManager
{
    private uint _nextSaveId;
    private readonly Dictionary<uint, Action<bool>> _pendingSaves = new();

    public void SaveCharacter(HumanoidCharacterProfile profile, int slot, Action<bool> completed)
    {
        // Zero is reserved for creating a slot without waiting for a reply.
        if (++_nextSaveId == 0)
            ++_nextSaveId;

        var id = _nextSaveId;
        try
        {
            if (TrySendSave(id, profile, slot, completed))
                return;
        }
        catch (Exception e)
        {
            // Validation or serialization can fail before the server has a chance to reply.
            _pendingSaves.Remove(id);
            // Incomplete markup is a normal editing error shown to the player.
            if (e is not Pidgin.ParseException<char>)
                Logger.WarningS("prefs", $"Could not send character slot {slot} ({e.GetType().Name}).");
        }

        completed(false);
    }

    private bool TrySendSave(uint id, HumanoidCharacterProfile profile, int slot, Action<bool> completed)
    {
        if (!_netManager.IsConnected || !Preferences.Characters.TryGetValue(slot, out var original))
            return false;

        var copy = profile.Validated(_playerManager.LocalSession!, IoCManager.Instance!);
        if (copy is not HumanoidCharacterProfile validated || !profile.TraitPreferences.SetEquals(validated.TraitPreferences))
            return false;

        _pendingSaves.Add(id, success =>
        {
            // A late reply must not restore a deleted or replaced character.
            if (!success || !Preferences.Characters.TryGetValue(slot, out var current) || !ReferenceEquals(original, current))
            {
                completed(false);
                return;
            }

            CacheCharacter(validated, slot);
            completed(true);
        });
        _netManager.ClientSendMessage(new MsgUpdateCharacter { RequestId = id, Profile = validated, Slot = slot });
        return true;
    }

    private void OnCharacterSaved(MsgCharacterSaveResult result)
    {
        if (_pendingSaves.Remove(result.RequestId, out var completed))
            completed(result.Success);
    }

    private void CacheCharacter(ICharacterProfile profile, int slot)
    {
        var characters = new Dictionary<int, ICharacterProfile>(Preferences.Characters) { [slot] = profile };
        Preferences = new PlayerPreferences(characters, Preferences.SelectedCharacterIndex,
            Preferences.AdminOOCColor, Preferences.ConstructionFavorites);
    }
}
