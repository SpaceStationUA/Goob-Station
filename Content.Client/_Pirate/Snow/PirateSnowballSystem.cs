// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Fluids;
using Content.Shared._Pirate.Snow;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Snow;

public sealed partial class PirateSnowballSystem : SharedPirateSnowballSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private LiquidSplashEffectSystem _splash = default!;

    protected override void OnImpact(Entity<PirateSnowballComponent> snowball, EntityUid target, EntityUid? thrower, EntityCoordinates coords)
    {
        // Only the thrower predicts the hit; the server sends the splash to everyone else.
        if (!_timing.IsFirstTimePredicted || thrower == null || thrower != _player.LocalEntity)
            return;

        _splash.ShowSplash(target, Color.White);
    }
}
