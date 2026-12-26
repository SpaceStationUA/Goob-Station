// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.SubFloor;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Client.SubFloor;

public sealed class TrayScannerSystem : SharedTrayScannerSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly AnimationPlayerSystem _animation = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly TrayScanRevealSystem _trayScanReveal = default!;

    private const string TRayAnimationKey = "trays";
    private const double AnimationLength = 0.3;

    public const LookupFlags Flags = LookupFlags.Static | LookupFlags.Sundries | LookupFlags.Approximate;

    private readonly HashSet<Entity<SubFloorHideComponent>> _inRange = new();
    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<TrayScannerComponent> _scannerQuery;
    private EntityQuery<HandsComponent> _handsQuery;
    private EntityQuery<SubFloorHideComponent> _subfloorQuery;

    public override void Initialize()
    {
        base.Initialize();

        _xformQuery = GetEntityQuery<TransformComponent>();
        _scannerQuery = GetEntityQuery<TrayScannerComponent>();
        _handsQuery = GetEntityQuery<HandsComponent>();
        _subfloorQuery = GetEntityQuery<SubFloorHideComponent>();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;

        // TODO: Multiple viewports or w/e
        var player = _player.LocalEntity;

        if (!_xformQuery.TryGetComponent(player, out var playerXform))
            return;

        var playerPos = _transform.GetWorldPosition(playerXform, _xformQuery);
        var playerMap = playerXform.MapID;
        var range = 0f;

        // TODO: Should probably sub to player attached changes / inventory changes but inventory's
        // API is extremely skrungly. If this ever shows up on dottrace ping me and laugh.
        var canSee = false;

        // TODO: Common iterator for both systems.
        if (_inventory.TryGetContainerSlotEnumerator(player.Value, out var enumerator))
        {
            while (enumerator.MoveNext(out var slot))
            {
                if (slot.ContainedEntity is not { } ent)
                    continue;

                if (!_scannerQuery.TryGetComponent(ent, out var sneakScanner) || !sneakScanner.Enabled)
                    continue;

                if (sneakScanner.RequireWorn && slot.ID != "eyes") // Pirate: tray scanner wear checks
                    continue; // Pirate: tray scanner wear checks

                canSee = true;
                range = MathF.Max(range, sneakScanner.Range);
            }
        }

        if (_handsQuery.TryGetComponent(player, out var hands))
        {
            var activeHandId = hands.ActiveHandId;
            var foundHeldScanner = false;

            if (TryGetHandContainer(player.Value, hands, activeHandId, out var activeContainer) &&
                activeContainer.ContainedEntity is { } heldEntity &&
                _scannerQuery.TryGetComponent(heldEntity, out var heldScanner) &&
                heldScanner.Enabled &&
                !heldScanner.RequireWorn)
            {
                range = MathF.Max(heldScanner.Range, range);
                canSee = true;
                foundHeldScanner = true;
            }

            if (!foundHeldScanner)
            {
                var sortedHands = hands.SortedHands;
                for (var i = 0; i < sortedHands.Count; i++)
                {
                    var hand = sortedHands[i];
                    if (hand == activeHandId)
                        continue;

                    if (!TryGetHandContainer(player.Value, hands, hand, out var handContainer) ||
                        handContainer.ContainedEntity is not { } held ||
                        !_scannerQuery.TryGetComponent(held, out var scanner) ||
                        !scanner.Enabled ||
                        scanner.RequireWorn)
                    {
                        continue;
                    }

                    range = MathF.Max(scanner.Range, range);
                    canSee = true;
                    break;
                }
            }
        }

        _inRange.Clear();

        if (!canSee && Count<TrayRevealedComponent>() == 0)
            return;

        if (canSee)
        {
            _lookup.GetEntitiesInRange(playerMap, playerPos, range, _inRange, flags: Flags);

            foreach (var (uid, comp) in _inRange)
            {
                if (comp.IsUnderCover || _trayScanReveal.IsUnderRevealingEntity(uid))
                    EnsureComp<TrayRevealedComponent>(uid);
            }
        }

        var revealedQuery = AllEntityQuery<TrayRevealedComponent, SpriteComponent>();

        while (revealedQuery.MoveNext(out var uid, out _, out var sprite))
        {
            // Revealing
            // Add buffer range to avoid flickers.
            if (_subfloorQuery.TryGetComponent(uid, out var subfloor) &&
                _inRange.Contains((uid, subfloor)))
            {
                // Due to the fact client is predicting this server states will reset it constantly
                if ((!_appearance.TryGetData(uid, SubFloorVisuals.ScannerRevealed, out bool value) || !value) &&
                    sprite.Color.A > SubfloorRevealAlpha)
                {
                    _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(0f));
                }

                SetRevealed(uid, true);

                if (sprite.Color.A >= SubfloorRevealAlpha || _animation.HasRunningAnimation(uid, TRayAnimationKey))
                    continue;

                _animation.Play(uid, new Animation()
                {
                    Length = TimeSpan.FromSeconds(AnimationLength),
                    AnimationTracks =
                    {
                        new AnimationTrackComponentProperty()
                        {
                            ComponentType = typeof(SpriteComponent),
                            Property = nameof(SpriteComponent.Color),
                            KeyFrames =
                            {
                                new AnimationTrackProperty.KeyFrame(sprite.Color.WithAlpha(0f), 0f),
                                new AnimationTrackProperty.KeyFrame(sprite.Color.WithAlpha(SubfloorRevealAlpha), (float) AnimationLength)
                            }
                        }
                    }
                }, TRayAnimationKey);
            }
            // Hiding
            else
            {
                // Hidden completely so unreveal and reset the alpha.
                if (sprite.Color.A <= 0f)
                {
                    SetRevealed(uid, false);
                    RemCompDeferred<TrayRevealedComponent>(uid);
                    _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(1f));
                    continue;
                }

                SetRevealed(uid, true);

                if (_animation.HasRunningAnimation(uid, TRayAnimationKey))
                    continue;

                _animation.Play(uid, new Animation()
                {
                    Length = TimeSpan.FromSeconds(AnimationLength),
                    AnimationTracks =
                    {
                        new AnimationTrackComponentProperty()
                        {
                            ComponentType = typeof(SpriteComponent),
                            Property = nameof(SpriteComponent.Color),
                            KeyFrames =
                            {
                                new AnimationTrackProperty.KeyFrame(sprite.Color, 0f),
                                new AnimationTrackProperty.KeyFrame(sprite.Color.WithAlpha(0f), (float) AnimationLength)
                            }
                        }
                    }
                }, TRayAnimationKey);
            }
        }
    }

    private bool TryGetHandContainer(EntityUid player, HandsComponent hands, string? handId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ContainerSlot? container)
    {
        container = null;
        if (handId == null || !_hands.TryGetHand((player, hands), handId, out _))
            return false;

        if (!_containers.TryGetContainer(player, handId, out var baseContainer) || baseContainer is not ContainerSlot slot)
            return false;

        container = slot;
        return true;
    }

    private void SetRevealed(EntityUid uid, bool value)
    {
        _appearance.SetData(uid, SubFloorVisuals.ScannerRevealed, value);
    }
}