// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Pirate.CustomMarkings.UI;

/// <summary>Editors that can defer closing while waiting for a save or a confirmation.</summary>
public interface IWindowWithClosePrompt
{
    BaseWindow? ClosePrompt { get; }
}
