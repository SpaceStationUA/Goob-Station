// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.UnderFurniture;
using Content.Shared.Input;
using Content.Shared.Placeable;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Input.Binding;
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
    private readonly Dictionary<EntityUid, float> _originalAlpha = new();
    private bool _lookingUnder;

    public override void Initialize()
    {
        base.Initialize();

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.ToggleUnderFurnitureView,
                InputCmdHandler.FromDelegate(_ => Toggle(), handle: false, outsidePrediction: false))
            .Register<UnderFurnitureVisualsSystem>();

        SubscribeLocalEvent<UnderFurnitureComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<UnderFurnitureComponent, ComponentShutdown>(OnShutdown);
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

        if (_lookingUnder)
            FadeFurniture();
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

        var items = EntityQueryEnumerator<UnderFurnitureComponent, SpriteComponent>();
        while (items.MoveNext(out var uid, out _, out var sprite))
        {
            _sprite.SetDrawDepth((uid, sprite), _lookingUnder ? RevealedDepth : HiddenDepth);
        }

        if (_lookingUnder)
            FadeFurniture();
        else
            RestoreFurniture();
    }

    /// <summary>
    /// Runs every frame while looking under, to catch furniture that comes into view.
    /// </summary>
    private void FadeFurniture()
    {
        var query = EntityQueryEnumerator<PlaceableSurfaceComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            if (sprite.Color.A <= FadedAlpha || !_underFurniture.IsFurniture(uid))
                continue;

            _originalAlpha.TryAdd(uid, sprite.Color.A);
            _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(FadedAlpha));
        }
    }

    private void RestoreFurniture()
    {
        foreach (var (uid, alpha) in _originalAlpha)
        {
            if (TryComp<SpriteComponent>(uid, out var sprite))
                _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(alpha));
        }

        _originalAlpha.Clear();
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
