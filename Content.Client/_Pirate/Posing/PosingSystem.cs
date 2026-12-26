// SPDX-FileCopyrightText: 2025 _kote
// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from AdventureTimeSS14/space_station_ADT#2315.

using System.Numerics;
using Content.Client._Pirate.ZLevels.Core;
using Content.Shared._Pirate.Input;
using Content.Shared._Pirate.Posing;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;

namespace Content.Client._Pirate.Posing;

public sealed class PosingSystem : SharedPosingSystem
{
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly InputSystem _inputSystem = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    private const string PoseContext = "posing";
    private readonly Dictionary<EntityUid, (Vector2 Offset, Angle Rotation)> _original = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(CEClientZLevelsSystem));
        UpdatesAfter.Add(typeof(AnimationPlayerSystem));
        SubscribeLocalEvent<PosingComponent, ComponentShutdown>(OnShutdown);

        var posing = _input.Contexts.New(PoseContext, "common");
        posing.AddFunction(PosingKeyFunctions.TogglePosing);
        posing.AddFunction(PosingKeyFunctions.PosingOffsetUp);
        posing.AddFunction(PosingKeyFunctions.PosingOffsetDown);
        posing.AddFunction(PosingKeyFunctions.PosingOffsetLeft);
        posing.AddFunction(PosingKeyFunctions.PosingOffsetRight);
        posing.AddFunction(PosingKeyFunctions.PosingRotatePositive);
        posing.AddFunction(PosingKeyFunctions.PosingRotateNegative);
    }

    public override void Shutdown()
    {
        _input.Contexts.Remove(PoseContext);
        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // Pirate: follow the final predicted state, including server corrections and reattachments.
        var active = _input.Contexts.ActiveContext.Name;
        if (TryComp<PosingComponent>(_player.LocalEntity, out var local) && local.Posing)
        {
            if (active == "human")
                _input.Contexts.SetActiveContext(PoseContext);
        }
        else if (active == PoseContext)
            _inputSystem.SetEntityContextActive();

        using var query = EntityQueryEnumerator<PosingComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var pose, out var sprite))
        {
            if (!pose.Posing)
            {
                if (_original.Count != 0)
                    Restore(uid, sprite);
                continue;
            }

            // Pirate: preserve species-specific sprite offsets. The physical body never moves.
            if (!_original.TryGetValue(uid, out var original))
            {
                original = (sprite.Offset, sprite.Rotation);
                _original.Add(uid, original);
            }

            var offset = original.Offset + pose.CurrentOffset;
            var rotation = original.Rotation + pose.CurrentAngle;
            if (sprite.Offset != offset)
                _sprite.SetOffset((uid, sprite), offset);
            if (sprite.Rotation != rotation)
                _sprite.SetRotation((uid, sprite), rotation);
        }
    }

    private void OnShutdown(Entity<PosingComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent.Owner, out var sprite))
            Restore(ent.Owner, sprite);
        else
            _original.Remove(ent.Owner);
    }

    private void Restore(EntityUid uid, SpriteComponent sprite)
    {
        if (!_original.Remove(uid, out var original))
            return;

        _sprite.SetOffset((uid, sprite), original.Offset);
        _sprite.SetRotation((uid, sprite), original.Rotation);
    }
}
