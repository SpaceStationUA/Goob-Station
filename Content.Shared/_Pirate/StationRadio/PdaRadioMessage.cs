// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.CartridgeLoader;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.StationRadio;

[Serializable, NetSerializable]
public sealed class PdaRadioMessage(bool enabled, float volume) : CartridgeMessageEvent
{
    public readonly bool Enabled = enabled;
    public readonly float Volume = volume;
}
