using Content.Server.Popups;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.DragDrop;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Goobstation.Shared.MisandryBox.Mind;
using Content.Server.Mind;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;
using Robust.Server.Player;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateBitrunningSystem : EntitySystem
{
    [Dependency] private readonly MapLoaderSystem _mapLoader = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly PirateQuantumConsoleSystem _console = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly StationSpawningSystem _stationSpawning = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;

    private EntityUid? _loadedMap;
    private EntityUid? _loadedGrid;
    private string? _loadedDomainId;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateNetpodComponent, GetVerbsEvent<ActivationVerb>>(OnNetpodVerbs);
        SubscribeLocalEvent<PirateNetpodComponent, CanDropTargetEvent>(OnNetpodCanDrop);
        SubscribeLocalEvent<PirateNetpodComponent, DragDropTargetEvent>(OnNetpodDragDrop);
    }

    private void OnNetpodVerbs(Entity<PirateNetpodComponent> ent, ref GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new ActivationVerb
        {
            Text = "enter netpod",
            Act = () => TryEnter(user),
        });
    }

    private void OnNetpodCanDrop(Entity<PirateNetpodComponent> ent, ref CanDropTargetEvent args)
    {
        if (args.Handled)
            return;

        args.CanDrop = HasComp<MobStateComponent>(args.Dragged);
        args.Handled = true;
    }

    private void OnNetpodDragDrop(Entity<PirateNetpodComponent> ent, ref DragDropTargetEvent args)
    {
        TryEnter(args.Dragged);
        args.Handled = true;
    }

    private void TryEnter(EntityUid user)
    {
        if (HasComp<PirateBitrunningSessionComponent>(user))
        {
            _popup.PopupEntity("You are already in a virtual domain.", user, user, PopupType.SmallCaution);
            return;
        }

        if (!_playerManager.TryGetSessionByEntity(user, out var session))
        {
            _popup.PopupEntity("You cannot enter a virtual domain.", user, user, PopupType.SmallCaution);
            return;
        }

        var (console, domainId) = GetActiveDomain();
        if (console == null || domainId == null)
        {
            _popup.PopupEntity("No active virtual domain.", user, user, PopupType.SmallCaution);
            return;
        }

        if (!EnsureMap(domainId))
        {
            _popup.PopupEntity("Failed to load virtual domain.", user, user, PopupType.SmallCaution);
            return;
        }

        var spawnCoords = GetSpawnCoordinates();
        var avatar = _stationSpawning.SpawnPlayerMob(spawnCoords, null, null, null);
        _stationSpawning.EquipStartingGear(avatar, "ThunderdomeBaseGear");

        var bitSession = EnsureComp<PirateBitrunningSessionComponent>(user);
        bitSession.ReturnCoordinates = Transform(user).Coordinates;
        bitSession.DomainId = domainId;
        bitSession.Console = console;
        bitSession.Avatar = avatar;

        if (!TrySwapTempMind(session, user, avatar))
        {
            QueueDel(avatar);
            RemComp<PirateBitrunningSessionComponent>(user);
            _popup.PopupEntity("Failed to enter virtual domain.", user, user, PopupType.SmallCaution);
            return;
        }
    }

    private EntityCoordinates GetSpawnCoordinates()
    {
        var markerQuery = EntityQueryEnumerator<PirateBitrunningSpawnMarkerComponent, TransformComponent>();
        while (markerQuery.MoveNext(out _, out _, out var xform))
        {
            if (_loadedGrid is { } grid && xform.GridUid == grid)
                return xform.Coordinates;
        }

        return new EntityCoordinates(_loadedGrid!.Value, 20f, 20f);
    }

    private (EntityUid? console, string? domainId) GetActiveDomain()
    {
        var query = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.ActiveDomain != null)
                return (uid, comp.ActiveDomain);
        }

        return (null, null);
    }

    private bool EnsureMap(string domainId)
    {
        if (_loadedMap != null && !Deleted(_loadedMap.Value) &&
            _loadedGrid != null && !Deleted(_loadedGrid.Value) &&
            _loadedDomainId == domainId)
        {
            return true;
        }

        if (_loadedMap != null && !Deleted(_loadedMap.Value))
            QueueDel(_loadedMap.Value);

        _loadedGrid = null;

        if (!_mapLoader.TryLoadGrid(
                new ResPath("/Maps/_Pirate/VirtualDomains/gondola_asteroid.yml"),
                out var map,
                out var grid,
                options: new Robust.Shared.EntitySerialization.DeserializationOptions { InitializeMaps = true }))
        {
            if (map != default)
                QueueDel(map!.Value.Owner);
            return false;
        }

        _loadedMap = map!.Value.Owner;
        _loadedGrid = grid!.Value.Owner;
        _loadedDomainId = domainId;

        if (!EntityQueryEnumerator<PirateBitrunningExitMarkerComponent>().MoveNext(out _, out _))
            Spawn("PirateBitrunningExitMarker", new EntityCoordinates(_loadedGrid.Value, 20f, 18f));
        if (!EntityQueryEnumerator<PirateBitrunningDeliveryPointComponent>().MoveNext(out _, out _))
            Spawn("PirateBitrunningDeliveryPoint", new EntityCoordinates(_loadedGrid.Value, 20f, 21f));
        if (!EntityQueryEnumerator<PirateBitrunningSpawnMarkerComponent>().MoveNext(out _, out _))
            Spawn("PirateBitrunningSpawnMarker", new EntityCoordinates(_loadedGrid.Value, 20f, 20f));
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var exitMarkers = new List<EntityUid>();
        var markerQuery = EntityQueryEnumerator<PirateBitrunningExitMarkerComponent>();
        while (markerQuery.MoveNext(out var uid, out _))
            exitMarkers.Add(uid);

        var toLeave = new List<EntityUid>();
        var sessionQuery = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (sessionQuery.MoveNext(out var owner, out var session))
        {
            if (session.Avatar is not { } avatar || Deleted(avatar))
                continue;

            foreach (var marker in exitMarkers)
            {
                var distance = (Transform(avatar).WorldPosition - Transform(marker).WorldPosition).Length();
                if (distance <= 1.5f)
                {
                    toLeave.Add(owner);
                    break;
                }
            }
        }

        foreach (var owner in toLeave)
            LeaveDomain(owner);

        var deliveryPoints = new List<EntityUid>();
        var deliveryQuery = EntityQueryEnumerator<PirateBitrunningDeliveryPointComponent>();
        while (deliveryQuery.MoveNext(out var uid, out _))
            deliveryPoints.Add(uid);

        foreach (var point in deliveryPoints)
        {
            EntityUid? crate = null;
            var crateQuery = EntityQueryEnumerator<PirateBitrunningCrateComponent>();
            while (crateQuery.MoveNext(out var uid, out _))
            {
                var distance = (Transform(uid).WorldPosition - Transform(point).WorldPosition).Length();
                if (distance <= 1.5f)
                {
                    crate = uid;
                    break;
                }
            }

            if (crate is { } found)
                HandleDelivery(found);
        }
    }

    private void LeaveDomain(EntityUid owner)
    {
        if (!TryComp<PirateBitrunningSessionComponent>(owner, out var session))
            return;

        if (session.Avatar is { } avatar && !Deleted(avatar))
        {
            TryRestoreToOriginalBody(avatar);
            QueueDel(avatar);
        }

        RemComp<PirateBitrunningSessionComponent>(owner);
    }

    private void HandleDelivery(EntityUid crate)
    {
        EntityUid? console = null;
        var consoleQuery = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (consoleQuery.MoveNext(out var uid, out var comp))
        {
            if (comp.ActiveDomain == _loadedDomainId)
            {
                console = uid;
                break;
            }
        }

        if (console is { } consoleUid && TryComp<PirateQuantumConsoleComponent>(consoleUid, out var consoleComp))
        {
            consoleComp.Stars += 1;
            consoleComp.ActiveDomain = null;
            _console.UpdateAllConsoles();
        }

        EntityUid? byteforge = null;
        var metaQuery = EntityQueryEnumerator<MetaDataComponent>();
        while (metaQuery.MoveNext(out var uid, out var meta))
        {
            if (meta.EntityPrototype?.ID == "PirateByteforge")
            {
                byteforge = uid;
                break;
            }
        }

        var spawnCoordinates = byteforge != null
            ? Transform(byteforge.Value).Coordinates
            : console != null
                ? Transform(console.Value).Coordinates
                : (EntityCoordinates?)null;

        if (spawnCoordinates is { } coords)
            Spawn("PirateLootCrateDecrypted", coords);

        QueueDel(crate);
    }

    private bool TrySwapTempMind(ICommonSession session, EntityUid originalBody, EntityUid newBody)
    {
        if (session.AttachedEntity is not { Valid: true } currentEntity)
            return false;

        if (!_mind.TryGetMind(currentEntity, out var origMindId, out var origMind))
            return false;

        var userId = origMind.UserId;
        _mind.UnVisit(origMindId, origMind);
        _mind.SetUserId(origMindId, null, origMind);

        var newMind = _mind.CreateMind(userId, origMind.CharacterName);
        _mind.TransferTo(newMind, newBody);
        _playerManager.SetAttachedEntity(session, newBody);

        var comp = EnsureComp<TemporaryMindComponent>(newBody);
        comp.OriginalMind = origMindId;
        comp.DisposableMind = newMind;

        return true;
    }

    private bool TryRestoreToOriginalBody(EntityUid temporaryBody)
    {
        if (!TryComp<TemporaryMindComponent>(temporaryBody, out var temp))
            return false;

        if (!TryComp<MindComponent>(temp.OriginalMind, out var origMind))
            return false;

        var originalBody = origMind.OwnedEntity;
        if (originalBody == null || !Exists(originalBody.Value))
            return false;

        if (Exists(temp.DisposableMind))
        {
            _mind.WipeMind(temp.DisposableMind);
            QueueDel(temp.DisposableMind);
        }

        if (TryComp<MindComponent>(temp.OriginalMind, out var origMind2)
            && origMind2.OriginalOwnerUserId is { } userId)
        {
            _mind.SetUserId(temp.OriginalMind, userId);
        }

        if (origMind.UserId is { } sessionUserId && _playerManager.TryGetSessionById(sessionUserId, out var session))
            _playerManager.SetAttachedEntity(session, originalBody.Value);

        RemComp<TemporaryMindComponent>(temporaryBody);
        return true;
    }
}
