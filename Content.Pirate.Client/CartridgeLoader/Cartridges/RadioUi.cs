// SPDX-FileCopyrightText: 2026 Pirate Development Team
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.StationRadio.UI;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Fragments;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.CartridgeLoader;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Pirate.Client.CartridgeLoader.Cartridges;

public sealed partial class RadioUi : UIFragment
{
    private Control _root = default!;
    private float _volume = 0.75f;

    public override Control GetUIFragmentRoot() => _root;

    public override void Setup(BoundUserInterface userInterface, EntityUid? fragmentOwner)
    {
        _root = new ReceiverPanel(userInterface, fragmentOwner ?? EntityUid.Invalid, this);
    }

    public override void UpdateState(BoundUserInterfaceState state)
    {
        // The receiver stays on the cartridge when the user closes this program.
    }

    private sealed class ReceiverPanel : BoxContainer
    {
        private readonly IEntityManager _entities = IoCManager.Resolve<IEntityManager>();
        private readonly SharedTransformSystem _transform;
        private readonly IPlayerManager _players = IoCManager.Resolve<IPlayerManager>();
        private readonly IConfigurationManager _cfg = IoCManager.Resolve<IConfigurationManager>();
        private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
        private readonly EntityUid _program;
        private readonly BoundUserInterface _ui;
        private readonly PixelKnob _knob = new();
        private readonly PixelVolumeScale _scale = new();
        private readonly Label _status = new() { HorizontalAlignment = HAlignment.Center, StyleClasses = { StyleClass.FontLarge } };
        private readonly Label _level = new() { HorizontalAlignment = HAlignment.Center };
        private readonly Button _power = new() { MinWidth = 180, HorizontalAlignment = HAlignment.Center };
        private TimeSpan _nextSend;
        private string? _statusKey;
        private bool _enabled;

        public ReceiverPanel(BoundUserInterface ui, EntityUid program, RadioUi app)
        {
            _transform = _entities.System<SharedTransformSystem>();
            _ui = ui;
            _program = program;
            Orientation = LayoutOrientation.Vertical;
            VerticalAlignment = VAlignment.Center;
            HorizontalAlignment = HAlignment.Center;
            SeparationOverride = 14;
            AddChild(_status);

            var dial = new BoxContainer { Orientation = LayoutOrientation.Vertical, VerticalAlignment = VAlignment.Center };
            dial.AddChild(_scale);
            dial.AddChild(_level);
            var row = new BoxContainer { Margin = new Thickness(12), SeparationOverride = 16 };
            row.AddChild(dial);
            row.AddChild(_knob);
            var panel = new PanelContainer
            {
                PanelOverride = new StyleBoxFlat
                {
                    BackgroundColor = Color.FromHex("#2d313a"),
                    BorderColor = Color.FromHex("#16181d"),
                    BorderThickness = new Thickness(2),
                },
            };
            panel.AddChild(row);
            AddChild(panel);
            AddChild(_power);
            AddChild(new Label
            {
                Text = Loc.GetString("pda-radio-hint"),
                HorizontalAlignment = HAlignment.Center,
                StyleClasses = { StyleClass.FontSmall },
            });

            _knob.Value = app._volume;
            _knob.ToolTip = Loc.GetString("station-radio-receiver-knob");
            _knob.OnValueChanged += knob =>
            {
                app._volume = knob.Value;
                UpdateLevel();
                if (_enabled && _timing.RealTime >= _nextSend)
                    Send(true);
            };
            _knob.OnReleased += _ =>
            {
                if (_enabled)
                    Send(true);
            };
            _power.OnPressed += _ => Send(!_enabled);
            UpdateLevel();
            Refresh();
        }

        private void Send(bool enabled)
        {
            _nextSend = _timing.RealTime + TimeSpan.FromMilliseconds(100);
            _ui.SendMessage(new CartridgeUiMessage(new PdaRadioMessage(enabled, _knob.Value)));
        }

        private void UpdateLevel()
        {
            _scale.Value = _knob.Value;
            _level.Text = Loc.GetString("pda-radio-volume", ("level", (int) MathF.Round(_knob.Value * 100)));
        }

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            Refresh();
        }

        private void Refresh()
        {
            var carried = _players.LocalEntity is { } actor && _entities.EntityExists(_program) &&
                _transform.ContainsEntity(actor, _program);
            _power.Disabled = !carried;
            var radio = _entities.GetComponentOrNull<StationRadioReceiverComponent>(_program);
            var enabled = carried && radio?.PersonalListener is { } owner && owner == _players.LocalEntity;
            if (_enabled != enabled || _statusKey == null)
            {
                _enabled = enabled;
                _power.Text = Loc.GetString(enabled ? "pda-radio-stop" : "pda-radio-start");
                _scale.Lit = enabled;
                if (enabled)
                {
                    _knob.Value = radio!.Volume;
                    UpdateLevel();
                }
            }

            var key = !carried ? "pda-radio-carry"
                : !enabled ? "pda-radio-off"
                : _cfg.GetCVar(PirateVars.StationRadioReceiverVolume) <= 0f ? "pda-radio-muted"
                : radio!.StudioStream != 0 || radio.Live != null || radio.Tracks.Count > 0 ? "pda-radio-live"
                : "pda-radio-waiting";
            if (key == _statusKey)
                return;

            _statusKey = key;
            _status.Text = Loc.GetString(key);
            _status.FontColorOverride = Color.FromHex(key == "pda-radio-live" ? "#76db94" : enabled ? "#e3b762" : "#bbc2ce");
        }
    }
}
