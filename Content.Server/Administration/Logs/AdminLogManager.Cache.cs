// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Database;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Prometheus;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogManager
{
    private const int MaxRoundsCached = 3;
    private const int LogListInitialSize = 30_000;

    private readonly int _logTypes = Enum.GetValues<LogType>().Length;

    // TODO ADMIN LOGS make this thread safe or remove thread safety from the main partial class
    private readonly Dictionary<int, List<SharedAdminLog>> _roundsLogCache = new(MaxRoundsCached);
    private readonly Queue<int> _roundsLogCacheQueue = new();

    private static readonly Gauge CacheRoundCount = Metrics.CreateGauge(
        "admin_logs_cache_round_count",
        "How many rounds are in cache.");

    private static readonly Gauge CacheLogCount = Metrics.CreateGauge(
        "admin_logs_cache_log_count",
        "How many logs are in cache.");

    // TODO ADMIN LOGS cache previous {MaxRoundsCached} rounds on startup
    public void CacheNewRound()
    {
        // Goob - Fix (thread-safe log cache)
        lock (_roundsLogCache)
        {
            List<SharedAdminLog>? list = null;

            _roundsLogCacheQueue.Enqueue(_currentRoundId);
            if (_roundsLogCacheQueue.Count > MaxRoundsCached)
            {
                var oldestRound = _roundsLogCacheQueue.Dequeue();
                if (_roundsLogCache.Remove(oldestRound, out var oldestList))
                {
                    list = oldestList;
                    list.Clear();
                }
            }

            list ??= new List<SharedAdminLog>(LogListInitialSize);

            _roundsLogCache.Add(_currentRoundId, list);
            CacheRoundCount.Set(_roundsLogCache.Count);
        }
    }

    private void CacheLog(AdminLog log)
    {
        var players = log.Players.Select(player => player.PlayerUserId).ToArray();
        var record = new SharedAdminLog(log.Id, log.Type, log.Impact, log.Date, log.Message, players);

        CacheLog(record);
    }

    private void CacheLog(SharedAdminLog log)
    {
        // TODO ADMIN LOGS remove redundant data and don't do a dictionary lookup per log
        // Goob - Fix (thread-safe log cache)
        lock (_roundsLogCache)
        {
            var cache = _roundsLogCache[_currentRoundId];
            cache.Add(log);
            CacheLogCount.Set(cache.Count);
        }
    }

    private void CacheLogs(IEnumerable<SharedAdminLog> logs)
    {
        // Goob - Fix (thread-safe log cache)
        lock (_roundsLogCache)
        {
            var cache = _roundsLogCache[_currentRoundId];
            cache.AddRange(logs);
            CacheLogCount.Set(cache.Count);
        }
    }

    private bool TryGetCache(int roundId, [NotNullWhen(true)] out List<SharedAdminLog>? cache)
    {
        return _roundsLogCache.TryGetValue(roundId, out cache);
    }

    private bool TrySearchCache(LogFilter? filter, [NotNullWhen(true)] out List<SharedAdminLog>? results)
    {
        // Goob - Fix (search cache snapshot)
        SharedAdminLog[] cache;
        lock (_roundsLogCache)
        {
            if (filter?.Round == null || !TryGetCache(filter.Round.Value, out var cached))
            {
                results = null;
                return false;
            }

            // Pirate: keep the original end of the round's log until the next refresh.
            if (filter.LogsSent == 0 || filter.SnapshotSize == null)
                filter.SnapshotSize = cached.Count;

            var count = Math.Min(filter.SnapshotSize.Value, cached.Count);
            cache = new SharedAdminLog[count];
            cached.CopyTo(0, cache, 0, count);
        }

        // Pirate: read the snapshot directly. Reverse() would buffer a second copy of the round.
        var query = ReadSnapshot(cache, filter);

        if (filter.Search != null)
        {
            query = query.Where(log => log.Message.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.Types != null && filter.Types.Count != _logTypes)
        {
            query = query.Where(log => filter.Types.Contains(log.Type));
        }

        if (filter.Impacts != null)
        {
            query = query.Where(log => filter.Impacts.Contains(log.Impact));
        }

        if (filter.Before != null)
        {
            query = query.Where(log => log.Date < filter.Before);
        }

        if (filter.After != null)
        {
            query = query.Where(log => log.Date > filter.After);
        }

        if (filter.IncludePlayers)
        {
            if (filter.AnyPlayers != null)
            {
                // Pirate: check the few players on each entry against one lookup per request.
                var selected = filter.AnyPlayers.ToHashSet();
                Func<Guid, bool> matches = selected.Contains;
                query = query.Where(log => log.Players.Length == 0
                    ? filter.IncludeNonPlayers
                    : log.Players.Any(matches));
            }

            if (filter.AllPlayers != null)
            {
                query = query.Where(log =>
                    filter.AllPlayers.All(filterPlayer => log.Players.Contains(filterPlayer)) ||
                    log.Players.Length == 0 && filter.IncludeNonPlayers);
            }
        }
        else
        {
            query = query.Where(log => log.Players.Length == 0);
        }

        if (filter.LogsSent != 0)
        {
            query = query.Skip(filter.LogsSent);
        }

        if (filter.Limit != null)
        {
            query = query.Take(filter.Limit.Value);
        }

        // TODO ADMIN LOGS array pool
        results = query.ToList();
        return true;
    }

    // Pirate: allow a new search or closing the log window to stop a long cache scan.
    private static IEnumerable<SharedAdminLog> ReadSnapshot(SharedAdminLog[] cache, LogFilter filter)
    {
        var descending = filter.DateOrder switch
        {
            DateOrder.Ascending => false,
            DateOrder.Descending => true,
            _ => throw new ArgumentOutOfRangeException(nameof(filter), $"Unknown {nameof(DateOrder)} value {filter.DateOrder}"),
        };

        for (var i = 0; i < cache.Length; i++)
        {
            filter.CancellationToken.ThrowIfCancellationRequested();
            yield return cache[descending ? cache.Length - 1 - i : i];
        }
    }
}