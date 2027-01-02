// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading;
using Timer = Robust.Shared.Timing.Timer;

namespace Content.Shared.Timing
{
    public static class SpawnTimerExtensions
    {
        private static IEntityManager? _entMan;

        private static IEntityManager EntMan => _entMan ??= IoCManager.Resolve<IEntityManager>();

        public static void SpawnTimer(this EntityUid entity, int milliseconds, Action onFired, CancellationToken cancellationToken = default)
        {
            Timer.Spawn(milliseconds, () =>
            {
                if (EntMan.EntityExists(entity))
                    onFired();
            }, cancellationToken);
        }

        public static void SpawnTimer(this EntityUid entity, TimeSpan duration, Action onFired, CancellationToken cancellationToken = default)
        {
            SpawnTimer(entity, (int)duration.TotalMilliseconds, onFired, cancellationToken);
        }
    }
}
