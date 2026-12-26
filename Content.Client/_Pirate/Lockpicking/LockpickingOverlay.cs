// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client._Pirate.Input;
using Content.Client.Resources;
using Content.Shared._Pirate.Lockpicking;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client._Pirate.Lockpicking;

public sealed class LockpickingOverlay : ArrowSequenceOverlay
{
    private readonly Font _font;
    private (int Round, int Rounds, int Fumbles, int Seconds) _lastStatus;
    private string _status = string.Empty;

    public LockpickingOverlay()
    {
        _font = Resources.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
    }

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null || Player.LocalEntity is not { } user
            || !Entities.TryGetComponent<LockpickingComponent>(user, out var game) || game.Sequence.Length == 0)
            return;

        var seconds = Math.Max(0, (int) Math.Ceiling((game.Deadline - Timing.CurTime).TotalSeconds));
        var status = (game.Round, game.Rounds, game.Fumbles, seconds);
        if (status != _lastStatus)
        {
            _lastStatus = status;
            _status = Loc.GetString("lockpick-status",
                ("round", game.Round), ("total", game.Rounds),
                ("left", LockpickingComponent.Attempts - game.Fumbles), ("attempts", LockpickingComponent.Attempts),
                ("time", seconds));
        }

        var handle = args.ScreenHandle;
        var scale = UIScale;
        var unit = ScreenUnit(scale);
        var keys = Large.Size(game.Sequence.Length, unit);
        var text = handle.GetDimensions(_font, _status, scale);
        var bounds = args.ViewportBounds;
        var center = new Vector2(bounds.Center.X, bounds.Top + bounds.Height * 0.3f);
        var size = new Vector2(MathF.Max(keys.X, text.X) + 16f * scale, text.Y + keys.Y + 12f * scale);
        var origin = (center - size / 2f).Rounded();
        handle.DrawRect(UIBox2.FromDimensions(origin, size), Color.FromHex("#11131DEE"));
        var label = origin + new Vector2((size.X - text.X) / 2f, 4f * scale);
        handle.DrawString(_font, label.Rounded(), _status, scale, seconds <= 3 ? Color.Orange : Color.White);

        var fumble = FumbleAge(user, game.Fumbles);
        var corner = origin + new Vector2((size.X - keys.X) / 2f + Shake(fumble, unit), text.Y + 8f * scale);
        DrawRow(args, Large, corner.Rounded(), unit, game.Sequence, game.Progress, fumble < 1f);
    }
}
