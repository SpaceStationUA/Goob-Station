// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.Eui;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using static Content.Shared.Administration.Logs.AdminLogsEuiMsg;

namespace Content.Server.Administration.Logs;

public sealed class AdminLogsEui : BaseEui
{
    [Dependency] private readonly IAdminLogManager _adminLogs = default!;
    [Dependency] private readonly IAdminManager _adminManager = default!;
    [Dependency] private readonly ILogManager _logManager = default!;
    [Dependency] private readonly IConfigurationManager _configuration = default!;
    [Dependency] private readonly IEntityManager _e = default!;

    private readonly ISawmill _sawmill;

    private int _clientBatchSize;
    private bool _isLoading = true;
    private readonly Dictionary<Guid, string> _players = new();
    private int _roundLogs;
    private CancellationTokenSource _logSendCancellation = new();
    private LogFilter _filter;
    private LogFilter? _readingPage; // Pirate: prevent concurrent requests for the same page.

    private readonly DefaultObjectPool<List<SharedAdminLog>> _adminLogListPool =
        new(new ListPolicy<SharedAdminLog>());

    public AdminLogsEui()
    {
        IoCManager.InjectDependencies(this);

        _sawmill = _logManager.GetSawmill(AdminLogManager.SawmillId);

        _configuration.OnValueChanged(CCVars.AdminLogsClientBatchSize, ClientBatchSizeChanged, true);

        _filter = new LogFilter
        {
            CancellationToken = _logSendCancellation.Token,
            Limit = _clientBatchSize
        };
    }

    public Guid? InitialPlayer { get; init; } // Pirate

    private int CurrentRoundId => _e.System<GameTicker>().RoundId;

    public override async void Opened()
    {
        base.Opened();

        _adminManager.OnPermsChanged += OnPermsChanged;

        var filter = _filter;
        await LoadFromDb(filter.Round ?? CurrentRoundId, filter.CancellationToken); // Pirate
    }

    private void ClientBatchSizeChanged(int value)
    {
        _clientBatchSize = value;
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player == Player && !_adminManager.HasAdminFlag(Player, AdminFlags.Logs))
        {
            Close();
        }
    }

    public override EuiStateBase GetNewState()
    {
        if (_isLoading)
        {
            return new AdminLogsEuiState(CurrentRoundId, new Dictionary<Guid, string>(), 0)
            {
                IsLoading = true
            };
        }

        var state = new AdminLogsEuiState(CurrentRoundId, _players, _roundLogs)
        {
            InitialPlayer = InitialPlayer, // Pirate
        };

        return state;
    }

    public override async void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (!_adminManager.HasAdminFlag(Player, AdminFlags.Logs))
        {
            return;
        }

        switch (msg)
        {
            case LogsRequest request:
            {
                _sawmill.Info($"Admin log request from admin with id {Player.UserId.UserId} and name {Player.Name}");

                _logSendCancellation.Cancel();
                _logSendCancellation.Dispose(); // Pirate
                _logSendCancellation = new CancellationTokenSource();
                var filter = new LogFilter
                {
                    CancellationToken = _logSendCancellation.Token,
                    Round = request.RoundId,
                    Search = request.Search,
                    Types = request.Types,
                    Impacts = request.Impacts,
                    Before = request.Before,
                    After = request.After,
                    IncludePlayers = request.IncludePlayers,
                    AnyPlayers = request.AnyPlayers,
                    AllPlayers = request.AllPlayers,
                    IncludeNonPlayers = request.IncludeNonPlayers,
                    LastLogId = null,
                    Limit = _clientBatchSize
                };

                // Pirate: only this request may publish its round and begin a new batch.
                _filter = filter;
                var roundId = filter.Round ??= CurrentRoundId;
                await LoadFromDb(roundId, filter.CancellationToken);

                if (filter.CancellationToken.IsCancellationRequested)
                    return;

                // Pirate: unrestricted queries already include non-player logs. Without that
                // option, use this round's participants, or only non-player logs in an empty round.
                if (filter.IncludePlayers && filter.AnyPlayers == null && filter.AllPlayers == null &&
                    !filter.IncludeNonPlayers)
                {
                    if (_players.Count == 0)
                        filter.IncludePlayers = false;
                    else
                        filter.AnyPlayers = _players.Keys.ToArray();
                }

                SendLogs(true, filter);
                break;
            }
            case NextLogsRequest when !_isLoading && _filter.Round != null && _readingPage != _filter:
            {
                _sawmill.Info($"Admin log next batch request from admin with id {Player.UserId.UserId} and name {Player.Name}");

                SendLogs(false, _filter);
                break;
            }
        }
    }

    public void SetLogFilter(string? search = null, bool invertTypes = false, HashSet<LogType>? types = null)
    {
        var message = new SetLogFilter(
            search,
            invertTypes,
            types);

        SendMessage(message);
    }

    private async void SendLogs(bool replace, LogFilter filter)
    {
        var stopwatch = new Stopwatch();
        stopwatch.Start();

        // Pirate: changing filters or closing the EUI cancels the pending database read.
        List<SharedAdminLog> logs;
        _readingPage = filter;
        try
        {
            logs = await Task.Run(() => _adminLogs.All(filter, _adminLogListPool.Get),
                filter.CancellationToken);
        }
        catch (OperationCanceledException) when (filter.CancellationToken.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            // A cancelled search may finish after its replacement has already started.
            if (_readingPage == filter)
                _readingPage = null;
        }

        if (filter.CancellationToken.IsCancellationRequested)
        {
            _adminLogListPool.Return(logs);
            return;
        }

        if (logs.Count > 0)
        {
            filter.LogsSent += logs.Count;

            var largestId = filter.DateOrder switch
            {
                DateOrder.Ascending => 0,
                DateOrder.Descending => ^1,
                _ => throw new ArgumentOutOfRangeException(nameof(filter.DateOrder), filter.DateOrder, null)
            };

            filter.LastLogId = logs[largestId].Id;
        }

        var message = new NewLogs(logs, replace, logs.Count >= filter.Limit)
        {
            CurrentRound = filter.Round == CurrentRoundId, // Pirate: use the actual batch, not the round selector.
        };

        SendMessage(message);

        _sawmill.Info($"Sent {logs.Count} logs to {Player.Name} in {stopwatch.Elapsed.TotalMilliseconds} ms");

        _adminLogListPool.Return(logs);
    }

    public override void Closed()
    {
        base.Closed();

        _configuration.UnsubValueChanged(CCVars.AdminLogsClientBatchSize, ClientBatchSizeChanged);
        _adminManager.OnPermsChanged -= OnPermsChanged;

        _logSendCancellation.Cancel();
        _logSendCancellation.Dispose();
    }

    private async Task LoadFromDb(int roundId, CancellationToken cancellationToken)
    {
        _isLoading = true;
        StateDirty();

        var round = _adminLogs.Round(roundId);
        var count = _adminLogs.CountLogs(roundId);
        await Task.WhenAll(round, count);

        // Pirate: the EUI may have closed or switched rounds while the reads ran.
        if (cancellationToken.IsCancellationRequested)
            return;

        // Pirate: populate the existing lookup directly on each refresh.
        _players.Clear();
        foreach (var player in (await round).Players)
            _players.Add(player.UserId, player.LastSeenUserName);

        _roundLogs = await count;

        _isLoading = false;
        StateDirty();
    }
}
