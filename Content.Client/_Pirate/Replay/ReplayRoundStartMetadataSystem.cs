// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Client.GameTicking.Managers;
using Content.Client.Gameplay;
using Content.Shared._Pirate.Replay;
using Robust.Client.State;

namespace Content.Client._Pirate.Replay;

public sealed partial class ReplayRoundStartMetadataSystem : SharedReplayRoundStartMetadataSystem
{
    [Dependency] private readonly ClientGameTicker _ticker = default!;
    [Dependency] private readonly IStateManager _state = default!;

    // Reconnecting into a round skips the lobby status that sets IsGameStarted, but leaves the client in gameplay.
    // Zero means the server hasn't sent the round start yet.
    protected override bool RoundStarted =>
        _ticker.RoundStartTimeSpan > TimeSpan.Zero && (_ticker.IsGameStarted || _state.CurrentState is GameplayStateBase);
}
