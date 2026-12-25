// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Server.GameTicking;
using Content.Shared._Pirate.Replay;

namespace Content.Server._Pirate.Replay;

public sealed partial class ReplayRoundStartMetadataSystem : SharedReplayRoundStartMetadataSystem
{
    [Dependency] private readonly GameTicker _ticker = default!;

    protected override bool RoundStarted => _ticker.RunLevel != GameRunLevel.PreRoundLobby;
}
