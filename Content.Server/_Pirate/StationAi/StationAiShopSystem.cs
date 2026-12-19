// SPDX-License-Identifier: AGPL-3.0-only
// Ported from DeltaV-Station/Delta-v 0d9346c0.
using System.Linq;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Light.EntitySystems;
using Content.Server.Store.Systems;
using Content.Shared._Pirate.MalfAI;
using Content.Shared._Pirate.StationAi;
using Content.Shared.Actions;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Damage.Systems;
using Content.Shared.Holopad;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Store.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Server._Pirate.StationAi;

public sealed class StationAiShopSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedStationAiSystem _ai = default!;
    [Dependency] private readonly StationAiVisionSystem _vision = default!;
    [Dependency] private readonly StoreSystem _store = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly PoweredLightSystem _lights = default!;
    [Dependency] private readonly SmokeSystem _smoke = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StationAiShopComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<StationAiShopComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<StationAiShopComponent, StationAiShopActionEvent>(OnShop);
        SubscribeLocalEvent<StationAiShopComponent, StationAiRgbLightingActionEvent>(OnRgb);
        SubscribeLocalEvent<StationAiShopComponent, StationAiLightSynthesizerActionEvent>(OnReplaceLight);
        SubscribeLocalEvent<StationAiShopComponent, StationAiPlaySoundActionEvent>(OnHorn);
        SubscribeLocalEvent<StationAiShopComponent, StationAiHealthChangeActionEvent>(OnRepair);
        SubscribeLocalEvent<StationAiShopComponent, StationAiSpawnEntityActionEvent>(OnPoint);
        SubscribeLocalEvent<StationAiShopComponent, StationAiSmokeActionEvent>(OnSealant);
    }

    private void OnMapInit(Entity<StationAiShopComponent> ent, ref MapInitEvent args)
    {
        if (!HasComp<MalfAiMarkerComponent>(ent) && HasComp<StoreComponent>(ent))
        {
            _actions.AddAction(ent, ref ent.Comp.ShopAction, ent.Comp.ShopActionId);
            Dirty(ent);
        }
    }

    private void OnShutdown(Entity<StationAiShopComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
            return;

        _actions.RemoveAction(ent.Owner, ent.Comp.ShopAction);
    }

    // Forced conversion may occur after the AI has left its core and lost its shop.
    public void RemovePrograms(EntityUid ai)
    {
        RemComp<StationAiShopComponent>(ai);
        foreach (var action in _actions.GetActions(ai).ToArray())
        {
            if (MetaData(action).EntityPrototype?.ID is "ActionStationAiRgbLighting" or "ActionStationAiHoloPointer"
                or "ActionStationAiLightSynthesizer" or "ActionStationAiBikeHorn"
                or "ActionStationAiRepairNanites" or "ActionStationAiEmergencySealant")
                _actions.RemoveAction(ai, action.Owner);
        }
    }

    private void OnShop(Entity<StationAiShopComponent> ent, ref StationAiShopActionEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || HasComp<MalfAiMarkerComponent>(ent) ||
            !_ai.TryGetCore(ent, out _) || !HasComp<StoreComponent>(ent))
            return;

        _store.ToggleUi(ent, ent);
        args.Handled = true;
    }

    private bool CanTarget(EntityUid ai, EntityUid target)
        => !TerminatingOrDeleted(target) && !_containers.IsEntityInContainer(target)
            && TryGetTarget(ai, Transform(target).Coordinates, out _);

    // The AI eye can move between decks. A target must be visible on the eye's current grid.
    private bool TryGetTarget(EntityUid ai, EntityCoordinates target, out EntityCoordinates position)
    {
        position = default;
        if (HasComp<MalfAiMarkerComponent>(ai) || !_ai.TryGetCore(ai, out var core) ||
            core.Comp is not { Remote: true } source || !target.IsValid(EntityManager))
            return false;

        var coords = _transform.ToMapCoordinates(target);
        var viewer = source.RemoteEntity ?? core.Owner;
        if (!_map.TryFindGridAt(coords, out var uid, out var grid) || Transform(viewer).GridUid != uid ||
            !TryComp<BroadphaseComponent>(uid, out var broadphase) ||
            !_map.TryGetTileRef(uid, grid, coords.Position, out var tile) || tile.Tile.IsEmpty ||
            _turf.IsSpace(tile.Tile) || !_vision.IsAccessible((uid, broadphase, grid), tile.GridIndices))
            return false;

        position = _map.MapToGrid(uid, coords);
        return true;
    }

    private void OnRgb(Entity<StationAiShopComponent> ent, ref StationAiRgbLightingActionEvent args)
    {
        if (args.Handled || !HasComp<PoweredLightComponent>(args.Target) || !CanTarget(ent, args.Target))
            return;

        if (!RemComp<RgbLightControllerComponent>(args.Target))
            AddComp<RgbLightControllerComponent>(args.Target);

        args.Handled = true;
    }

    private void OnReplaceLight(Entity<StationAiShopComponent> ent, ref StationAiLightSynthesizerActionEvent args)
    {
        if (args.Handled || !TryComp<PoweredLightComponent>(args.Target, out var light) || !CanTarget(ent, args.Target))
            return;

        var bulb = Spawn(light.BulbType == LightBulbType.Tube ? args.TubePrototype : args.BulbPrototype);
        if (!_lights.ReplaceBulb(args.Target, bulb, out var previous, light))
        {
            Del(bulb);
            if (previous is { } original)
                _lights.InsertBulb(args.Target, original, light);
            return;
        }

        if (previous is { } old)
            Del(old);
        args.Handled = true;
    }

    private void OnHorn(Entity<StationAiShopComponent> ent, ref StationAiPlaySoundActionEvent args)
    {
        if (args.Handled || !HasComp<HolopadComponent>(args.Target) || !CanTarget(ent, args.Target))
            return;

        _audio.PlayPvs(args.Sound, args.Target);
        args.Handled = true;
    }

    private void OnRepair(Entity<StationAiShopComponent> ent, ref StationAiHealthChangeActionEvent args)
    {
        if (args.Handled || !HasComp<BorgChassisComponent>(args.Target) || !CanTarget(ent, args.Target))
            return;

        args.Handled = _damage.TryChangeDamage(args.Target, args.Damage, origin: ent);
    }

    private void OnPoint(Entity<StationAiShopComponent> ent, ref StationAiSpawnEntityActionEvent args)
    {
        if (args.Handled || !TryGetTarget(ent, args.Target, out var position))
            return;

        Spawn(args.EntityAction, position);
        args.Handled = true;
    }

    private void OnSealant(Entity<StationAiShopComponent> ent, ref StationAiSmokeActionEvent args)
    {
        if (args.Handled || !TryGetTarget(ent, args.Target, out var position))
            return;

        var foam = Spawn(args.SmokePrototype, position.SnapToGrid());
        _smoke.StartSmoke(foam, args.Solution, args.Duration, args.SpreadAmount);
        args.Handled = true;
    }
}
