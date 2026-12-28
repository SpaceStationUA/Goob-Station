// SPDX-License-Identifier: MIT

using Content.Client.Alerts;
using Content.Shared.Pinpointer;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace Content.Client.Pinpointer;

public sealed class PinpointerSystem : SharedPinpointerSystem
{
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly object ScreenLayerKey = PinpointerLayers.Screen;
    private static readonly RSI.StateId UnknownState = "unknown";
    private static readonly RSI.StateId ReachedState = "reached";
    private static readonly RSI.StateId CloseState = "close";
    private static readonly RSI.StateId MediumState = "medium";
    private static readonly RSI.StateId FarState = "far";

    // WD EDIT START
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PinpointerComponent, UpdateAlertSpriteEvent>(OnUpdateAlertSprite);
    }

    private static bool TryGetScreenLayer(SpriteComponent sprite, out int layerIndex)
    {
#pragma warning disable CS0618 // SpriteComponent's object-key overload avoids boxing the enum key.
        return sprite.LayerMapTryGet(ScreenLayerKey, out layerIndex);
#pragma warning restore CS0618
    }

    private static RSI.StateId GetDistanceState(Distance distance)
    {
        return distance switch
        {
            Distance.Unknown => UnknownState,
            Distance.Reached => ReachedState,
            Distance.Close => CloseState,
            Distance.Medium => MediumState,
            Distance.Far => FarState,
            _ => UnknownState
        };
    }

    private void OnUpdateAlertSprite(EntityUid uid, PinpointerComponent component, ref UpdateAlertSpriteEvent args)
    {
        if (args.Alert.ID != component.Alert)
            return;

        var sprite = args.SpriteViewEnt.Comp;
        if (!TryGetScreenLayer(sprite, out var layerIndex))
            return;

        var eye = _eyeManager.CurrentEye;
        var angle = component.DistanceToTarget switch
        {
            Distance.Close or Distance.Medium or Distance.Far => component.ArrowAngle + eye.Rotation,
            _ => Angle.Zero
        };

        _sprite.LayerSetRotation((args.SpriteViewEnt, sprite), layerIndex, angle);
        _sprite.LayerSetRsiState((args.SpriteViewEnt, sprite), layerIndex, GetDistanceState(component.DistanceToTarget));
    }
    // WD EDIT END

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;

        // we want to show pinpointers arrow direction relative
        // to players eye rotation (like it was in SS13)

        // because eye can change it rotation anytime
        // we need to update this arrow in a update loop
        var query = EntityQueryEnumerator<PinpointerComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var pinpointer, out var sprite))
        {
            // WD EDIT START
            if (!TryGetScreenLayer(sprite, out var layerIndex))
                continue;
            // WD EDIT END

            Angle angle;
            if (!pinpointer.HasTarget)
            {
                angle = Angle.Zero; // Goob edit
            }
            else
            {
                var eye = _eyeManager.CurrentEye;
                angle = pinpointer.DistanceToTarget switch
                {
                    Distance.Close or Distance.Medium or Distance.Far => pinpointer.ArrowAngle + eye.Rotation,
                    _ => Angle.Zero
                };
            }

            if (!sprite[layerIndex].Rotation.EqualsApprox(angle))
                _sprite.LayerSetRotation((uid, sprite), layerIndex, angle);
        }
    }
}
