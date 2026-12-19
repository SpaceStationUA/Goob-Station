// SPDX-License-Identifier: AGPL-3.0-only
// Ported from Impstation #3377.

using System.Linq;
using Content.Server.Chat.Systems;
using Content.Server.Power.EntitySystems;
using Content.Server.Radio.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Service;
using Content.Shared.Access.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Service;

public sealed class ServiceJobBoardSystem : EntitySystem
{
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly RadioSystem _radio = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<ServiceJobBoardConsoleComponent>(ServiceJobBoardUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<ServiceJobBoardSelectMessage>(OnSelect);
        });
    }

    private void OnOpened(Entity<ServiceJobBoardConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (_station.GetOwningStation(ent.Owner) is { } station)
            UpdateUi(ent.Owner, EnsureComp<ServiceJobsDataComponent>(station).Schedule);
        else
            _ui.CloseUi(ent.Owner, ServiceJobBoardUiKey.Key);
    }

    private void OnSelect(Entity<ServiceJobBoardConsoleComponent> ent, ref ServiceJobBoardSelectMessage args)
    {
        if (!this.IsPowered(ent.Owner, EntityManager) || !_access.IsAllowed(args.Actor, ent.Owner)
            || _station.GetOwningStation(ent.Owner) is not { } station
            || !TryComp<ServiceJobsDataComponent>(station, out var data)
            || !_prototype.TryIndex<ServiceJobPrototype>(args.JobId, out var job)
            || !data.Schedule.Select(args.Revision, job.ID, _timing.CurTime, job.Timer))
            return;

        var message = data.Schedule.ActiveJob == null
            ? Loc.GetString("service-job-console-cancel-announce", ("event", Loc.GetString(job.Name)))
            : Loc.GetString("service-job-console-select-announce",
                ("event", Loc.GetString(job.Name)),
                ("timer", job.Timer.ToString()));
        _radio.SendRadioMessage(ent.Owner, message, ent.Comp.AnnounceChannel, ent.Owner);
        UpdateConsoles(station, data.Schedule);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<ServiceJobsDataComponent>();
        var now = _timing.CurTime;
        while (query.MoveNext(out var station, out var data))
        {
            if (!data.Schedule.Advance(now, out var announce))
                continue;

            if (announce != null && _prototype.TryIndex<ServiceJobPrototype>(announce, out var job))
            {
                _chat.DispatchStationAnnouncement(station, Loc.GetString(job.StartAnnounce),
                    Loc.GetString("service-job-console-ui-window-title"), colorOverride: Color.FromHex("#88BE14"));
            }

            UpdateConsoles(station, data.Schedule);
        }
    }

    private void UpdateConsoles(EntityUid station, ServiceEventSchedule schedule)
    {
        var query = EntityQueryEnumerator<ServiceJobBoardConsoleComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_station.GetOwningStation(uid) == station)
                UpdateUi(uid, schedule);
        }
    }

    private void UpdateUi(EntityUid console, ServiceEventSchedule schedule)
    {
        var jobs = _prototype.EnumeratePrototypes<ServiceJobPrototype>()
            .OrderBy(job => job.ID, StringComparer.Ordinal)
            .Select(job => new ProtoId<ServiceJobPrototype>(job.ID)).ToList();
        ProtoId<ServiceJobPrototype>? active = schedule.ActiveJob is { } id ? new ProtoId<ServiceJobPrototype>(id) : null;
        _ui.SetUiState(console, ServiceJobBoardUiKey.Key,
            new ServiceJobBoardConsoleState(jobs, active, schedule.EndTime, schedule.Revision));
    }
}
