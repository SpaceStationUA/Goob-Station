// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from new-frontiers-14/frontier-station-14 b846abd5, public contracts.
using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.CartridgeLoader;
using Content.Server.Popups;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.CartridgeLoader;
using Content.Shared.Access.Systems;
using Content.Shared.CartridgeLoader;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.PDA;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.CartridgeLoader;

[RegisterComponent]
public sealed partial class BountyContractsCartridgeComponent : Component
{
    [DataField]
    public bool NotificationsEnabled = true;
}

[RegisterComponent]
public sealed partial class PublicJobsComponent : Component
{
    public readonly List<(PublicJob Job, NetUserId Owner)> Jobs = new();
    public readonly Dictionary<NetUserId, TimeSpan> NextPost = new();
}

/// <summary>Advertisements only. Payment is arranged by the two players.</summary>
public sealed class PublicJobsSystem : EntitySystem
{
    [Dependency] private readonly CartridgeLoaderSystem _loader = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly IGameTiming _time = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BountyContractsCartridgeComponent, CartridgeUiReadyEvent>(OnReady);
        SubscribeLocalEvent<BountyContractsCartridgeComponent, CartridgeMessageEvent>(OnMessage);
    }

    private void OnReady(Entity<BountyContractsCartridgeComponent> ent, ref CartridgeUiReadyEvent args)
    {
        if (TryComp<CartridgeLoaderComponent>(args.Loader, out var loader) && loader.ActiveProgram == ent.Owner)
            UpdateBoard(args.Loader, ent.Comp);
    }

    private static bool ValidText(string? text, int limit)
        => !string.IsNullOrWhiteSpace(text) && text.Length <= limit && !text.Any(char.IsControl);

    private bool CanModerate(EntityUid actor)
    {
        var tags = _access.FindAccessTags(actor);
        return tags.Contains("HeadOfPersonnel") || tags.Contains("HeadOfSecurity");
    }

    private void OnMessage(Entity<BountyContractsCartridgeComponent> ent, ref CartridgeMessageEvent args)
    {
        if (args is not PublicJobsMessage message || !TryGetEntity(args.LoaderUid, out var pda) ||
            !TryComp<CartridgeLoaderComponent>(pda, out var loader) || loader.ActiveProgram != ent.Owner ||
            !_ui.IsUiOpen(pda.Value, PdaUiKey.Key, args.Actor) || !TryComp<ActorComponent>(args.Actor, out var actor))
            return;

        if (message.Action == PublicJobsAction.Notifications)
        {
            ent.Comp.NotificationsEnabled = !ent.Comp.NotificationsEnabled;
            UpdateBoard(pda.Value, ent.Comp);
            return;
        }

        if (message.Action == PublicJobsAction.Refresh || _station.GetOwningStation(pda) is not { } station)
        {
            UpdateBoard(pda.Value, ent.Comp);
            return;
        }

        var board = EnsureComp<PublicJobsComponent>(station);
        var user = actor.PlayerSession.UserId;
        switch (message.Action)
        {
            case PublicJobsAction.Publish:
                if (message.Category > PublicJobCategory.Other || message.Reward is <= 0 or > PublicJobsMessage.MaxReward ||
                    !ValidText(message.Title, PublicJobsMessage.MaxNameLength) ||
                    !ValidText(message.Description, PublicJobsMessage.MaxDescriptionLength))
                    return;

                if (_time.CurTime < board.NextPost.GetValueOrDefault(user))
                {
                    _popup.PopupEntity(Loc.GetString("pirate-jobs-cooldown"), pda.Value, args.Actor);
                    return;
                }

                if (board.Jobs.Count >= 32 || board.Jobs.Count(j => j.Owner == user) >= 3)
                {
                    _popup.PopupEntity(Loc.GetString("pirate-jobs-full"), pda.Value, args.Actor);
                    return;
                }

                var job = new PublicJob(Guid.NewGuid(), message.Category, message.Title.Trim(),
                    message.Description.Trim(), message.Reward, Identity.Name(args.Actor, EntityManager));
                board.NextPost[user] = _time.CurTime + TimeSpan.FromMinutes(1);
                board.Jobs.Insert(0, (job, user));
                _log.Add(LogType.PdaInteract, LogImpact.Low,
                    $"{ToPrettyString(args.Actor)} posted public job {job.Id}: {job.Title} ({job.Reward}) {job.Description}");
                Broadcast(station, job);
                break;

            case PublicJobsAction.Remove:
                var index = board.Jobs.FindIndex(j => j.Job.Id == message.Id);
                if (index < 0 || board.Jobs[index].Owner != user && !CanModerate(args.Actor))
                    return;

                board.Jobs.RemoveAt(index);
                _log.Add(LogType.PdaInteract, LogImpact.Low, $"{ToPrettyString(args.Actor)} removed public job {message.Id}");
                Broadcast(station, null);
                break;
        }
    }

    private void Broadcast(EntityUid station, PublicJob? job)
    {
        var query = EntityQueryEnumerator<CartridgeLoaderComponent>();
        while (query.MoveNext(out var uid, out var loader))
        {
            if (_station.GetOwningStation(uid) != station ||
                !_loader.TryGetProgram<BountyContractsCartridgeComponent>(uid, out var program, out var cartridge, loader: loader))
                continue;

            if (loader.ActiveProgram == program && _ui.IsUiOpen(uid, PdaUiKey.Key))
                UpdateBoard(uid, cartridge);

            if (job != null && cartridge.NotificationsEnabled)
                _loader.SendNotification(uid, Loc.GetString("pirate-jobs-name"),
                    Loc.GetString("pirate-jobs-announcement", ("title", FormattedMessage.EscapeText(job.Title)), ("reward", job.Reward)), loader);
        }
    }

    private void UpdateBoard(EntityUid pda, BountyContractsCartridgeComponent cartridge)
    {
        var station = _station.GetOwningStation(pda);
        var jobs = new List<PublicJob>();
        var removable = new HashSet<Guid>();
        if (TryComp<PublicJobsComponent>(station, out var board))
        {
            foreach (var (job, _) in board.Jobs)
                jobs.Add(job);

            foreach (var user in _ui.GetActors(pda, PdaUiKey.Key))
            {
                if (!TryComp<ActorComponent>(user, out var actor))
                    continue;

                var moderator = CanModerate(user);
                foreach (var (job, owner) in board.Jobs)
                {
                    if (moderator || actor.PlayerSession.UserId == owner)
                        removable.Add(job.Id);
                }
            }
        }

        _loader.UpdateCartridgeUiState(pda, new PublicJobsUiState(jobs, removable,
            cartridge.NotificationsEnabled, station != null));
    }
}
