// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Coordinates;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateQuantumConsoleSystem
{
    [Dependency] private readonly SharedViewSubscriberSystem _viewSubscribers = default!;
    [Dependency] private readonly SharedEyeSystem _cameraEyes = default!;
    [Dependency] private readonly SharedInteractionSystem _cameraInteraction = default!;
    [Dependency] private readonly MobStateSystem _cameraMobState = default!;

    private sealed class BodyCamera(EntityUid eye)
    {
        public readonly EntityUid Eye = eye;
        public int Viewers;
    }

    private sealed record Viewer(EntityUid Monitor, EntityUid Avatar, ICommonSession Player, BodyCamera Camera);

    private readonly Dictionary<EntityUid, BodyCamera> _cameras = new();
    private readonly Dictionary<EntityUid, Viewer> _watching = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextSwitch = new();
    private readonly List<EntityUid> _stopped = new();
    private TimeSpan _nextSightCheck;

    private void InitializeCameras()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnCameraCleanup);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnCameraDetached);
        SubscribeLocalEvent<PirateBitrunningCombatantComponent, PlayerAttachedEvent>(OnCameraAttached);
        SubscribeLocalEvent<PirateBitrunningCombatantComponent, EntParentChangedMessage>(OnTargetMoved);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, DamageChangedEvent>(OnHelperDamage);
    }

    private void OnCameraAttached(Entity<PirateBitrunningCombatantComponent> ent, ref PlayerAttachedEvent args)
        => _healthChanged = true;

    private void OnHelperDamage(Entity<PirateBitrunningThreatActorComponent> ent, ref DamageChangedEvent args)
    {
        if (ent.Comp.Role == PirateBitrunningThreatRole.Helper)
            _healthChanged = true;
    }

    private void OnTargetMoved(Entity<PirateBitrunningCombatantComponent> ent, ref EntParentChangedMessage args)
    {
        _healthChanged = true;
        if (_cameras.ContainsKey(ent.Owner))
            UpdateCameras();
    }

    private void OnCameraDetached(PlayerDetachedEvent args)
    {
        StopWatching(args.Entity);
        _nextSwitch.Remove(args.Entity);
        if (_cameras.ContainsKey(args.Entity))
            UpdateCameras();
        if (HasComp<PirateBitrunningCombatantComponent>(args.Entity))
            _healthChanged = true;
    }

    private void OnCameraCleanup(RoundRestartCleanupEvent args)
    {
        StopMonitor(null);
        _nextSwitch.Clear();
        _nextSightCheck = default;
    }

    private void OnWatch(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumWatchMessage args)
    {
        var actor = args.Actor;
        if (!ent.Comp.Monitor || !CanUse(ent, actor))
            return;

        if (args.Avatar == null)
        {
            StopWatching(actor, ent.Owner);
            return;
        }

        if (_timing.CurTime < _nextSwitch.GetValueOrDefault(actor) ||
            !TryComp<ActorComponent>(actor, out var controller))
            return;

        _nextSwitch[actor] = _timing.CurTime + TimeSpan.FromSeconds(1);
        var player = controller.PlayerSession;
        if (!TryGetEntity(args.Avatar, out var avatar) || !_bitrunning.CanBroadcastAvatar(avatar.Value) ||
            !CanWatch(ent.Owner, actor, player, true))
        {
            _popup.PopupEntity(Loc.GetString("pirate-quantum-camera-unavailable"), ent.Owner, actor);
            return;
        }

        if (_watching.TryGetValue(actor, out var current) &&
            current.Monitor == ent.Owner && current.Avatar == avatar)
            return;

        StopWatching(actor);
        if (!_cameras.TryGetValue(avatar.Value, out var camera))
        {
            // A dedicated, ordinary eye keeps this feed independent of the avatar's vision and station cameras.
            var eye = SpawnAttachedTo(null, avatar.Value.ToCoordinates());
            var component = EnsureComp<EyeComponent>(eye);
            _cameraEyes.SetPvsScale((eye, component), 0.5f);
            camera = new BodyCamera(eye);
            _cameras.Add(avatar.Value, camera);
        }

        camera.Viewers++;
        _watching.Add(actor, new Viewer(ent.Owner, avatar.Value, player, camera));
        _viewSubscribers.AddViewSubscriber(camera.Eye, player);
        _ui.ServerSendUiMessage(ent.Owner, Key,
            new PirateQuantumCameraMessage(GetNetEntity(camera.Eye), MetaData(avatar.Value).EntityName), actor);
    }

    private bool CanWatch(EntityUid monitor, EntityUid actor, ICommonSession player, bool checkSight)
    {
        if (player.Status != SessionStatus.InGame || player.AttachedEntity != actor ||
            TerminatingOrDeleted(actor) || !_cameraMobState.IsAlive(actor) ||
            !TryComp<PirateQuantumConsoleComponent>(monitor, out var comp) || !comp.Monitor || !comp.Connected ||
            TerminatingOrDeleted(monitor) || !_ui.IsUiOpen(monitor, Key, actor) ||
            !this.IsPowered(monitor, EntityManager) || !TryGetBroadcast(monitor, out var source) ||
            !this.IsPowered(source.Owner, EntityManager) || source.Comp.Server is not { } server ||
            TerminatingOrDeleted(server) || !this.IsPowered(server, EntityManager) ||
            !_links.Adjacent(server, source.Owner) ||
            !_transform.InRange(actor, monitor, SharedInteractionSystem.InteractionRange) ||
            checkSight && !_cameraInteraction.InRangeUnobstructed(actor, monitor))
            return false;

        // PVS combines all eyes' visibility masks across maps. Never borrow enhanced vision for this feed.
        if (!TryComp<EyeComponent>(actor, out var eye) || eye.VisibilityMask != EyeComponent.DefaultVisibilityMask)
            return false;

        foreach (var other in player.ViewSubscriptions)
        {
            if (TryComp<EyeComponent>(other, out var view) && view.VisibilityMask != EyeComponent.DefaultVisibilityMask)
                return false;
        }

        return true;
    }

    internal void AddCameraViewers(EntityUid grid, Filter recipients)
    {
        foreach (var view in _watching.Values)
        {
            if (!TerminatingOrDeleted(view.Avatar) && Transform(view.Avatar).GridUid == grid)
                recipients.AddPlayer(view.Player);
        }
    }

    private void UpdateCameras()
    {
        if (_watching.Count == 0)
            return;

        var checkSight = _timing.CurTime >= _nextSightCheck;
        if (checkSight)
            _nextSightCheck = _timing.CurTime + TimeSpan.FromMilliseconds(250);

        foreach (var (actor, view) in _watching)
        {
            if (TerminatingOrDeleted(view.Camera.Eye) || Transform(view.Camera.Eye).ParentUid != view.Avatar ||
                !_bitrunning.CanBroadcastAvatar(view.Avatar) || !CanWatch(view.Monitor, actor, view.Player, checkSight))
                _stopped.Add(actor);
        }

        StopExpired();
    }

    private void StopMonitor(EntityUid? monitor)
    {
        foreach (var (actor, view) in _watching)
        {
            if (monitor == null || view.Monitor == monitor)
                _stopped.Add(actor);
        }

        StopExpired();
    }

    private void StopExpired()
    {
        foreach (var actor in _stopped)
            StopWatching(actor);

        _stopped.Clear();
    }

    private void StopWatching(EntityUid actor, EntityUid? monitor = null)
    {
        if (!_watching.TryGetValue(actor, out var view) || monitor != null && view.Monitor != monitor)
            return;

        _watching.Remove(actor);
        var eye = view.Camera.Eye;
        if (!TerminatingOrDeleted(eye))
            _viewSubscribers.RemoveViewSubscriber(eye, view.Player);
        if (--view.Camera.Viewers == 0)
        {
            _cameras.Remove(view.Avatar);
            if (!TerminatingOrDeleted(eye))
                QueueDel(eye);
        }

        if (view.Player.AttachedEntity == actor && !TerminatingOrDeleted(view.Monitor))
            _ui.ServerSendUiMessage(view.Monitor, Key, new PirateQuantumCameraMessage(null), actor);
    }
}
