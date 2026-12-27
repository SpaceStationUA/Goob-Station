// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading.Tasks;
using Robust.Shared.Network;

namespace Content.Server.Preferences.Managers;

/// <summary>
/// Serialize character operations before dispatching them to database workers.
/// A reconnect must also wait for any writes from the previous session.
/// </summary>
internal sealed class CharacterSlotQueue
{
    private readonly Dictionary<NetUserId, Task> _tails = new();

    public async Task RunAsync(NetUserId userId, Func<Task> operation)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? previous;
        lock (_tails)
        {
            _tails.TryGetValue(userId, out previous);
            _tails[userId] = done.Task;
        }

        try
        {
            if (previous != null)
                await previous;

            await operation();
        }
        finally
        {
            lock (_tails)
            {
                if (_tails[userId] == done.Task)
                    _tails.Remove(userId);
            }

            // The caller observes its own failure. A failed write must not block later operations.
            done.SetResult();
        }
    }
}
