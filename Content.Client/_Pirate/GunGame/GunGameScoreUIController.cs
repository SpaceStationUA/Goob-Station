// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Arenas;
using Content.Client.Gameplay;
using Content.Shared._Pirate.GunGame;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Pirate.GunGame;

public sealed class GunGameScoreUIController : UIController, IOnStateChanged<GameplayState>, IOnSystemChanged<GunGameScoreSystem>
{
    private GunGameScoreEvent? _score;
    private GunGameScoreboard? _widget;

    private void OnScore(GunGameScoreEvent score)
    {
        if (score.Leaders.Length == 0)
        {
            Reset();
            return;
        }

        if (_score == null)
            UIManager.OnScreenChanged += OnScreenChanged;

        _score = score;
        if (_widget == null)
            AttachWidget();
        else
            _widget.SetScore(score);
    }

    private void AttachWidget()
    {
        _widget?.Orphan();
        _widget = null;
        if (_score == null || ArenaScoreboard.FindViewport(UIManager) is not { } viewport)
            return;

        _widget = new GunGameScoreboard();
        _widget.SetScore(_score);
        _widget.Attach(viewport);
    }

    private void OnScreenChanged((UIScreen? Old, UIScreen? New) screens) => AttachWidget();

    public void OnStateEntered(GameplayState state)
    {
        if (_score != null && _widget == null)
            AttachWidget();
    }

    public void OnStateExited(GameplayState state) => Reset();

    public void OnSystemLoaded(GunGameScoreSystem system)
    {
        system.ScoreChanged += OnScore;
        system.ScoreClosed += Reset;
    }

    public void OnSystemUnloaded(GunGameScoreSystem system)
    {
        system.ScoreChanged -= OnScore;
        system.ScoreClosed -= Reset;
        Reset();
    }

    private void Reset()
    {
        if (_score == null)
            return;

        UIManager.OnScreenChanged -= OnScreenChanged;
        _score = null;
        _widget?.Orphan();
        _widget = null;
    }
}

internal sealed class GunGameScoreboard : ArenaScoreboard
{
    private readonly Label[] _rows = new Label[GunGameScoreEvent.MaxLeaders];

    public GunGameScoreboard()
    {
        var rows = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(10, 3),
            MouseFilter = MouseFilterMode.Ignore,
        };
        rows.AddChild(new Label
        {
            Text = Loc.GetString("pirate-gun-game-hud-title"),
            HorizontalAlignment = HAlignment.Center,
            FontColorOverride = Color.FromHex("#EBDBC1"),
            MouseFilter = MouseFilterMode.Ignore,
        });

        for (var i = 0; i < _rows.Length; i++)
        {
            _rows[i] = new Label
            {
                FontColorOverride = Color.FromHex(i == 0 ? "#EBDBC1" : "#C1CEDD"),
                MouseFilter = MouseFilterMode.Ignore,
            };
            rows.AddChild(_rows[i]);
        }

        AddChild(rows);
    }

    public void SetScore(GunGameScoreEvent score)
    {
        for (var i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            row.Visible = i < score.Leaders.Length;
            if (!row.Visible)
                continue;

            var leader = score.Leaders[i];
            row.Text = Loc.GetString("pirate-gun-game-hud-leader", ("place", i + 1), ("name", leader.Name),
                ("stage", leader.Stage), ("total", score.StageCount));
        }
    }
}
