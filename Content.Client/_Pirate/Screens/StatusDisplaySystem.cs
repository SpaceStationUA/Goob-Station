// SPDX-License-Identifier: AGPL-3.0-only

using Content.Client.GameTicking.Managers;
using Content.Client.Interactable.Components;
using Content.Shared._Pirate.Screens;
using Content.Shared.Power.EntitySystems;
using Content.Shared.TextScreen;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Screens;

public sealed class StatusDisplaySystem : EntitySystem
{
    [Dependency] private readonly DisplayTextVisualsSystem _text = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ClientGameTicker _ticker = default!;

    private TimeSpan _nextRefresh;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StatusDisplayComponent, ComponentInit>(OnInit);
    }

    private void OnInit(Entity<StatusDisplayComponent> ent, ref ComponentInit args)
    {
        // Outlining a marquee also outlines the text outside the mask.
        RemComp<InteractionOutlineComponent>(ent);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var now = _timing.CurTime;
        if (now < _nextRefresh)
            return;
        _nextRefresh = now + TimeSpan.FromMilliseconds(200);

        var query = EntityQueryEnumerator<StatusDisplayComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var display, out var sprite))
        {
            var powered = _power.IsPowered(uid);
            var settings = display.Settings;
            _appearance.TryGetData(uid, TextScreenVisuals.TargetTime, out TimeSpan target);
            var mode = display.Arrivals ? StatusDisplayContent.EstimatedTimeOfArrival : settings.GetContent(now, target);
            var text = powered && mode != StatusDisplayContent.AlertLevel;
            _sprite.LayerSetVisible((uid, sprite), StatusDisplayLayers.Line1, text);
            _sprite.LayerSetVisible((uid, sprite), StatusDisplayLayers.Line2, text);
            _sprite.LayerSetVisible((uid, sprite), "alert_status", powered && !text);
            _sprite.LayerSetVisible((uid, sprite), "alert_border", powered && settings.ShowAlertBorder);

            if (!powered)
                continue;

            if (!text || settings.ShowAlertBorder)
                UpdateAlert((uid, sprite), display.AlertLevel);

            switch (mode)
            {
                case StatusDisplayContent.Text:
                    _text.SetText(uid, settings.Line1, settings.Line2);
                    break;
                case StatusDisplayContent.CurrentTime:
                    var elapsed = (now - _ticker.RoundStartTimeSpan).Duration();
                    _text.SetText(uid, Loc.GetString("status-display-time"), elapsed.ToString(@"hh\:mm"));
                    break;
                case StatusDisplayContent.EstimatedTimeOfArrival:
                    if (target <= now)
                    {
                        _text.SetText(uid, string.Empty, string.Empty);
                        break;
                    }

                    _appearance.TryGetData(uid, TextScreenVisuals.ScreenText, out string? label);
                    _appearance.TryGetData(uid, TextScreenVisuals.Color, out Color color);
                    if (color == default)
                        color = Color.FromHex("#22ccff");
                    _sprite.LayerSetColor((uid, sprite), StatusDisplayLayers.Line1, color);
                    _sprite.LayerSetColor((uid, sprite), StatusDisplayLayers.Line2, color);
                    _text.SetText(uid, label ?? string.Empty, (target - now).ToString(@"mm\:ss"));
                    break;
            }

            if (mode != StatusDisplayContent.EstimatedTimeOfArrival)
            {
                _sprite.LayerSetColor((uid, sprite), StatusDisplayLayers.Line1, Color.FromHex("#22ccff"));
                _sprite.LayerSetColor((uid, sprite), StatusDisplayLayers.Line2, Color.FromHex("#22ccff"));
            }
        }
    }

    private void UpdateAlert(Entity<SpriteComponent> sprite, string level)
    {
        // Pirate has additional alert levels. Tint Delta-V's white frame for them.
        var tint = level switch
        {
            "orange" => Color.Orange,
            "amber" => Color.Goldenrod,
            "cyan" => Color.Cyan,
            "omicron" => Color.DarkViolet,
            "honk" => Color.HotPink,
            _ => Color.White,
        };
        var state = level switch
        {
            "green" or "blue" or "red" or "yellow" or "violet" or "delta" or "gamma" or "epsilon" or
                "octarine" or "zeta" or "white" => level,
            _ => "white",
        };
        _sprite.LayerSetRsiState(sprite.AsNullable(), "alert_status", $"status_display_{state}");
        _sprite.LayerSetRsiState(sprite.AsNullable(), "alert_border", $"alert_border_{state}");
        _sprite.LayerSetColor(sprite.AsNullable(), "alert_status", tint);
        _sprite.LayerSetColor(sprite.AsNullable(), "alert_border", tint);
    }
}
