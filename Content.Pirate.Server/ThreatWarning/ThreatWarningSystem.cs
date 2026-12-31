// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.ThreatWarning;
using Content.Server.Chat.Managers;
using Content.Shared.Chat;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.ThreatWarning;

public sealed class ThreatWarningSystem : EntitySystem
{
    private const string GpsComponentName = "GPS";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly IComponentFactory _compFactory = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private TimeSpan _nextCheck;
    private bool _warnedMissingGps;

    private readonly Dictionary<EntityUid, int> _levels = new();
    private readonly HashSet<EntityUid> _holders = new();

    private readonly Dictionary<EntityUid, EntityUid> _gpsOf = new();
    private readonly List<(EntityUid Uid, ThreatSignatureComponent Sig)> _bosses = new();
    private readonly List<EntityUid> _toForget = new();

    private readonly Dictionary<(EntityUid Holder, int Level), TimeSpan> _lastWarned = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        if (curTime < _nextCheck)
            return;

        _nextCheck = curTime + CheckInterval;

        _bosses.Clear();
        var bossQuery = EntityQueryEnumerator<ThreatSignatureComponent>();
        while (bossQuery.MoveNext(out var bossUid, out var sig))
        {
            if (HasComp<MobStateComponent>(bossUid) && _mobState.IsDead(bossUid))
                continue;

            _bosses.Add((bossUid, sig));
        }

        _holders.Clear();
        _gpsOf.Clear();

        if (_bosses.Count > 0)
            CollectGpsHolders();

        foreach (var holder in _holders)
            UpdateHolder(holder);

        _toForget.Clear();
        foreach (var known in _levels.Keys)
        {
            if (!_holders.Contains(known))
                _toForget.Add(known);
        }

        foreach (var gone in _toForget)
        {
            _levels.Remove(gone);

            if (!Exists(gone))
            {
                _lastWarned.Remove((gone, 1));
                _lastWarned.Remove((gone, 2));
            }
        }
    }

    private void CollectGpsHolders()
    {
        if (!_compFactory.TryGetRegistration(GpsComponentName, out var registration))
        {
            if (!_warnedMissingGps)
            {
                _warnedMissingGps = true;
                Log.Warning($"ThreatWarning: компонента '{GpsComponentName}' не існує, попередження вимкнено.");
            }

            return;
        }

        foreach (var (gpsUid, _) in EntityManager.GetAllComponents(registration.Type))
        {
            var holder = GetOutermostOwner(gpsUid);

            if (holder == gpsUid
                || !HasComp<MobStateComponent>(holder)
                || _mobState.IsDead(holder))
                continue;

            _holders.Add(holder);
            _gpsOf.TryAdd(holder, gpsUid);
        }
    }

    private EntityUid GetOutermostOwner(EntityUid item)
    {
        var current = item;

        for (var i = 0; i < 8; i++)
        {
            if (!_container.TryGetContainingContainer(current, out var container))
                break;

            current = container.Owner;

            if (HasComp<MobStateComponent>(current))
                break;
        }

        return current;
    }

    private void UpdateHolder(EntityUid holder)
    {
        var holderXform = Transform(holder);
        var holderPos = _transform.GetWorldPosition(holderXform);

        var enterLevel = 0;
        var enterMega = false;
        var enterCooldown = 0f;
        var keepLevel = 0;

        foreach (var (bossUid, sig) in _bosses)
        {
            var bossXform = Transform(bossUid);
            if (bossXform.MapID != holderXform.MapID)
                continue;

            var distance = (_transform.GetWorldPosition(bossXform) - holderPos).Length();
            var level = LevelFor(distance, sig.WarnRange, sig.DangerRange);

            if (level > enterLevel)
            {
                enterLevel = level;
                enterMega = sig.Mega;
                enterCooldown = sig.Cooldown;
            }
            else if (level == enterLevel)
            {
                enterMega |= sig.Mega;
                enterCooldown = Math.Max(enterCooldown, sig.Cooldown);
            }

            keepLevel = Math.Max(keepLevel, LevelFor(distance, sig.WarnRange + sig.Margin, sig.DangerRange + sig.Margin));
        }

        _levels.TryGetValue(holder, out var stored);

        if (enterLevel > stored)
        {
            _levels[holder] = enterLevel;

            var now = _timing.CurTime;
            var key = (holder, enterLevel);

            if (!_lastWarned.TryGetValue(key, out var last)
                || now - last >= TimeSpan.FromSeconds(enterCooldown))
            {
                _lastWarned[key] = now;
                Warn(holder, enterLevel, enterMega);
            }
        }
        else if (keepLevel < stored)
        {
            _levels[holder] = keepLevel;
        }
        else if (!_levels.ContainsKey(holder))
        {
            _levels[holder] = stored;
        }
    }

    private static int LevelFor(float distance, float warnRange, float dangerRange)
    {
        if (distance <= dangerRange)
            return 2;

        return distance <= warnRange ? 1 : 0;
    }

    private void Warn(EntityUid holder, int level, bool mega)
    {
        string locId;

        if (level >= 2)
            locId = "threat-warning-near";
        else if (level == 1)
            locId = "threat-warning-far";
        else
            return;

        var message = Loc.GetString(locId);
        var color = mega ? Color.Red : Color.Yellow;

        if (!TryComp<ActorComponent>(holder, out var actor))
            return;

        var source = _gpsOf.TryGetValue(holder, out var gps) && Exists(gps) ? gps : holder;
        var text = source == holder ? message : $"{Name(source)}: {message}";

        _chatManager.ChatMessageToOne(
            ChatChannel.Local,
            text,
            text,
            source,
            false,
            actor.PlayerSession.Channel,
            colorOverride: color);
    }
}