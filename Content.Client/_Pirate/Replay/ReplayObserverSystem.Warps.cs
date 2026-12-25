// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Client.Replay.Spectator;
using Content.Client.UserInterface.Systems.Ghost.Controls;
using Content.Shared.Follower.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Roles.Jobs;
using Content.Shared.Tag;
using Content.Shared.Warps;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Replay;

public sealed partial class ReplayObserverSystem
{
    private static readonly EntProtoId _adminObserverProto = "AdminObserver";
    private static readonly ProtoId<TagPrototype> _notGhostnadoWarpableTag = "NotGhostnadoWarpable";

    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedJobSystem _jobs = default!;
    [Dependency] private readonly ReplaySpectatorSystem _spectator = default!;

    private GhostTargetWindow? _warpWindow;

    private void OpenWarps()
    {
        if (_warpWindow == null)
        {
            _warpWindow = new GhostTargetWindow();
            _warpWindow.WarpClicked += WarpTo;
            _warpWindow.OnGhostnadoClicked += WarpToMostFollowed;
            _warpWindow.OnClose += () => _warpWindow = null;
        }

        _warpWindow.UpdateWarps(GetReplayWarps());
        _warpWindow.Populate();
        _warpWindow.OpenCentered();
    }

    private List<GhostWarp> GetReplayWarps()
    {
        var warps = new List<GhostWarp>();
        var local = _player.LocalEntity;

        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } ent
                || ent == local
                || !Exists(ent)
                || IsClientSide(ent)
                || HasComp<GhostComponent>(ent))
            {
                continue;
            }

            var name = $"{Name(ent)} · {session.Name}";

            if (_mind.TryGetMind(ent, out var mindId, out _) && _jobs.MindTryGetJobName(mindId, out var job))
                name = $"{name} ({job})";

            warps.Add(new GhostWarp(GetNetEntity(ent), name, false));
        }

        var query = AllEntityQuery<WarpPointComponent>();
        while (query.MoveNext(out var uid, out var warp))
        {
            warps.Add(new GhostWarp(GetNetEntity(uid), warp.Location ?? Name(uid), true));
        }

        return warps;
    }

    private void WarpTo(NetEntity target)
    {
        var uid = GetEntity(target);
        if (!IsReplayActive || !Exists(uid))
            return;

        if (Observer is { } observer)
        {
            // Parenting first handles targets inside containers.
            _transform.SetCoordinates(observer, new EntityCoordinates(uid, default));
            _transform.AttachToGridOrMap(observer);
            return;
        }

        _spectator.SpawnSpectatorGhost(new EntityCoordinates(uid, default), true);
    }

    /// <summary>
    /// Same pick as FollowerSystem.GetMostGhostFollowed. Warps only, since following would edit the target's recorded
    /// FollowedComponent. Admin status isn't recorded, so aghosts are excluded by prototype.
    /// Shows a flyover text when no eligible followed target exists as a fail state.
    /// </summary>
    private void WarpToMostFollowed()
    {
        var counts = new Dictionary<EntityUid, int>();
        var query = AllEntityQuery<FollowerComponent, GhostComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var follower, out _, out var meta))
        {
            if (uid == Observer
                || meta.EntityPrototype?.ID == _adminObserverProto.Id
                || !_player.TryGetSessionByEntity(uid, out _))
            {
                continue;
            }

            var followed = follower.Following;
            if (!Exists(followed) || _tags.HasTag(followed, _notGhostnadoWarpableTag))
                continue;

            counts.TryGetValue(followed, out var count);
            counts[followed] = count + 1;
        }

        EntityUid? target = null;
        var most = 0;
        foreach (var (followed, count) in counts)
        {
            if (count <= most)
                continue;

            most = count;
            target = followed;
        }

        if (target == null)
        {
            if (_player.LocalEntity is { } local)
                _popup.PopupEntity(Loc.GetString("replay-observer-ghostnado-none"), local);

            return;
        }

        WarpTo(GetNetEntity(target.Value));
    }
}
