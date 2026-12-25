// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Pirate.UnderFurniture;
using Content.Shared.Input;
using Content.Shared.Placeable;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Input.Binding;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Pirate.UnderFurniture;

/// <summary>
/// Draws items beneath furniture, and lets the local player look under it.
/// </summary>
public sealed class UnderFurnitureVisualsSystem : EntitySystem
{
    [Dependency] private readonly SharedUnderFurnitureSystem _underFurniture = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float FadedAlpha = 0.3f;

    // Below a crawling player, above the floor.
    private const int HiddenDepth = (int) DrawDepth.BlobTiles;
    private const int RevealedDepth = (int) DrawDepth.BelowMobs;

    private readonly Dictionary<EntityUid, int> _originalDepth = new();
    // Original alpha of each faded layer, per piece of furniture.
    private readonly Dictionary<EntityUid, Dictionary<int, float>> _faded = new();
    private readonly HashSet<EntityUid> _dirty = new();
    private bool _lookingUnder;

    public override void Initialize()
    {
        base.Initialize();

        // The view has to work with client prediction turned off too.
        UpdatesOutsidePrediction = true;

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.ToggleUnderFurnitureView,
                InputCmdHandler.FromDelegate(_ => Toggle()))
            .Register<UnderFurnitureVisualsSystem>();

        SubscribeLocalEvent<UnderFurnitureComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<UnderFurnitureComponent, ComponentShutdown>(OnShutdown);

        SubscribeLocalEvent<PlaceableSurfaceComponent, ComponentStartup>(OnSurfaceStartup);
        SubscribeLocalEvent<PlaceableSurfaceComponent, ComponentShutdown>(OnSurfaceShutdown);
        SubscribeLocalEvent<PlaceableSurfaceComponent, AnchorStateChangedEvent>(OnSurfaceAnchorChanged);
        SubscribeLocalEvent<PlaceableSurfaceComponent, AppearanceChangeEvent>(OnSurfaceAppearanceChanged);
        SubscribeLocalEvent<CollisionChangeEvent>(OnCollisionChanged);
        SubscribeLocalEvent<CollisionLayerChangeEvent>(OnCollisionLayerChanged);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<UnderFurnitureVisualsSystem>();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // The component is the truth, so a new body or a rejected toggle is picked up too.
        if (_timing.IsFirstTimePredicted)
            SetView(HasComp<LookingUnderFurnitureComponent>(_player.LocalEntity));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        ProcessQueue();
    }

    private void Toggle()
    {
        // Key presses are replayed while the client re-predicts; only react to the real one.
        if (!_timing.IsFirstTimePredicted || _player.LocalEntity is not { } player)
            return;

        RaisePredictiveEvent(new SetLookingUnderFurnitureEvent(!HasComp<LookingUnderFurnitureComponent>(player)));
    }

    private void SetView(bool lookingUnder)
    {
        if (_lookingUnder == lookingUnder)
            return;

        _lookingUnder = lookingUnder;

        // Not a component query: that skips detached items, or finds marks whose removal is still
        // pending during prediction, and hiding those again would leave the item stuck under furniture.
        foreach (var uid in _originalDepth.Keys)
        {
            if (TryComp<SpriteComponent>(uid, out var sprite))
                _sprite.SetDrawDepth((uid, sprite), _lookingUnder ? RevealedDepth : HiddenDepth);
        }

        if (_lookingUnder)
        {
            QueueAll();
            ProcessQueue();
        }
        else
        {
            _dirty.Clear();
            RestoreAll();
        }
    }

    private void QueueAll()
    {
        var query = EntityQueryEnumerator<PlaceableSurfaceComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out _))
        {
            _dirty.Add(uid);
        }
    }

    /// <summary>
    /// Surfaces that appear or change while looking under are queued, so nothing is scanned every frame.
    /// </summary>
    private void Queue(EntityUid uid)
    {
        if (_lookingUnder && HasComp<PlaceableSurfaceComponent>(uid))
            _dirty.Add(uid);
    }

    private void ProcessQueue()
    {
        if (_dirty.Count == 0)
            return;

        foreach (var uid in _dirty)
        {
            // Covers furniture that was unanchored or left PVS.
            if (!TerminatingOrDeleted(uid) && _underFurniture.IsFurniture(uid))
                Fade(uid);
            else
                Restore(uid);
        }

        _dirty.Clear();
    }

    /// <summary>
    /// Layers are faded rather than the whole sprite, whose colour belongs to SpriteFadeSystem.
    /// </summary>
    private void Fade(EntityUid uid)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var index = 0;
        foreach (var layer in sprite.AllLayers)
        {
            if (layer is SpriteComponent.Layer { Color.A: > FadedAlpha } faded)
            {
                if (!_faded.TryGetValue(uid, out var original))
                    _faded[uid] = original = new Dictionary<int, float>();

                // A layer brighter than we left it was recoloured by someone else; remember the new alpha.
                original[index] = faded.Color.A;
                _sprite.LayerSetColor((uid, sprite), index, faded.Color.WithAlpha(FadedAlpha));
            }

            index++;
        }
    }

    private void Restore(EntityUid uid)
    {
        if (!_faded.Remove(uid, out var original) || !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var index = 0;
        foreach (var layer in sprite.AllLayers)
        {
            if (layer is SpriteComponent.Layer faded && original.TryGetValue(index, out var alpha))
                _sprite.LayerSetColor((uid, sprite), index, faded.Color.WithAlpha(alpha));

            index++;
        }
    }

    private void RestoreAll()
    {
        foreach (var uid in _faded.Keys.ToArray())
        {
            Restore(uid);
        }
    }

    private void OnSurfaceStartup(Entity<PlaceableSurfaceComponent> ent, ref ComponentStartup args)
    {
        Queue(ent);
    }

    private void OnSurfaceShutdown(Entity<PlaceableSurfaceComponent> ent, ref ComponentShutdown args)
    {
        _dirty.Remove(ent);

        if (TerminatingOrDeleted(ent))
            _faded.Remove(ent);
        else
            Restore(ent);
    }

    private void OnSurfaceAnchorChanged(Entity<PlaceableSurfaceComponent> ent, ref AnchorStateChangedEvent args)
    {
        Queue(ent);
    }

    private void OnSurfaceAppearanceChanged(Entity<PlaceableSurfaceComponent> ent, ref AppearanceChangeEvent args)
    {
        Queue(ent);
    }

    private void OnCollisionChanged(ref CollisionChangeEvent args)
    {
        Queue(args.BodyUid);
    }

    private void OnCollisionLayerChanged(ref CollisionLayerChangeEvent args)
    {
        Queue(args.Body);
    }

    private void OnStartup(Entity<UnderFurnitureComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        _originalDepth[ent] = sprite.DrawDepth;
        _sprite.SetDrawDepth((ent.Owner, sprite), _lookingUnder ? RevealedDepth : HiddenDepth);
    }

    private void OnShutdown(Entity<UnderFurnitureComponent> ent, ref ComponentShutdown args)
    {
        if (_originalDepth.Remove(ent, out var depth) && TryComp<SpriteComponent>(ent, out var sprite))
            _sprite.SetDrawDepth((ent.Owner, sprite), depth);
    }
}
