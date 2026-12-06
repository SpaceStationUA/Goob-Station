// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Numerics;
using Content.Pirate.Shared.BluespaceArtillery;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Pirate.Client.BluespaceArtillery;

public sealed class BluespaceArtilleryWindow : DefaultWindow
{
    private static readonly Color ScreenBg = Color.FromHex("#04101c");
    private static readonly Color PanelBg = Color.FromHex("#071b2e");
    private static readonly Color Border = Color.FromHex("#2a7fb8");
    private static readonly Color Phosphor = Color.FromHex("#7fd4ff");
    private static readonly Color PhosphorDim = Color.FromHex("#3d83ad");
    private static readonly Color PhosphorOff = Color.FromHex("#1e4a68");
    private static readonly Color Warn = Color.FromHex("#ffcf6b");
    private static readonly Color Bad = Color.FromHex("#ff7a8a");
    private static readonly Color Scanline = new(0f, 0f, 0f, 0.28f);
    private const int ScanlineStep = 3;
    private const int FontSize = 11;

    private static readonly string[] FontCandidates =
    {
        "/Fonts/_Goobstation/NotoSansMono/NotoSansMono-Regular.ttf",
        "/Fonts/NotoSans/NotoSans-Regular.ttf",
    };

    public event Action? OnAssemble;

    public event Action<NetEntity, NetEntity, BsaFireMode>? OnFireBeacon;

    public event Action<NetEntity, int, int>? OnSetOffset;

    private readonly Font? _font;

    private readonly Label _offsetX = new();
    private readonly Label _offsetY = new();
    private readonly List<CrtButton> _offsetButtons = new();
    private BsaCannonEntry? _selEntry;

    private readonly Label _statusLabel = new();
    private readonly Label _cannonLabel = new();
    private readonly Label _cursor = new() { Text = "█" };
    private readonly ProgressBar _progress = new() { MinValue = 0, MaxValue = 1, MinHeight = 16, Visible = false };
    private readonly BoxContainer _tabRow = new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
    private readonly CrtButton _addTab;
    private readonly Label _hintLabel = new() { Visible = false };

    private readonly Dictionary<NetEntity, CrtButton> _tabs = new();

    private NetEntity? _selected;
    private int _knownCount = -1;
    private readonly BoxContainer _beaconList = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly Label _noBeaconsLabel = new();

    private readonly Dictionary<NetEntity, BeaconRow> _rows = new();

    private BsaConsoleBoundUserInterfaceState? _last;
    private string? _armed;
    private float _blink;
    private BsaFireMode _mode = BsaFireMode.Standard;
    private readonly CrtButton _standardButton;
    private readonly CrtButton _sniperButton;
    private readonly Label _modeDescription = new();

    public BluespaceArtilleryWindow()
    {
        _font = LoadFont();
        _addTab = new CrtButton(_font);
        _standardButton = new CrtButton(_font);
        _sniperButton = new CrtButton(_font);

        Title = T("bsa-ui-title");
        MinSize = new Vector2(880, 560);

        var screen = new Control();
        var panel = new PanelContainer
        {
            PanelOverride = Box(ScreenBg, Border, 2),
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        screen.AddChild(panel);
        screen.AddChild(new ScanlineOverlay(Scanline, ScanlineStep) { MouseFilter = MouseFilterMode.Ignore });
        Contents.AddChild(screen);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(12),
            SeparationOverride = 6,
        };
        var outer = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        root.HorizontalExpand = true;
        outer.AddChild(root);
        outer.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = PhosphorDim },
            MinWidth = 1,
            VerticalExpand = true,
        });
        outer.AddChild(BuildOffsetPanel());
        panel.AddChild(outer);

        var header = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        header.AddChild(Style(new Label { Text = "> " + T("bsa-ui-title") }, Phosphor));
        header.AddChild(Style(_cursor, Phosphor));
        root.AddChild(header);
        root.AddChild(Rule());

        _addTab.Text = "[ + ]";
        _addTab.OnPressed += _ => OnAssemble?.Invoke();
        _tabRow.AddChild(_addTab);
        root.AddChild(_tabRow);

        _hintLabel.Text = "  " + T("bsa-ui-assemble-hint");
        Style(_hintLabel, PhosphorDim);
        root.AddChild(_hintLabel);
        root.AddChild(Rule());

        Style(_statusLabel, Phosphor);
        Style(_cannonLabel, PhosphorDim);
        StyleBar(_progress);

        root.AddChild(_statusLabel);
        root.AddChild(_progress);
        root.AddChild(_cannonLabel);

        root.AddChild(Rule());

        root.AddChild(Style(new Label { Text = "[ " + T("bsa-ui-mode-header") + " ]" }, Phosphor));
        var modeRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _standardButton.HorizontalExpand = true;
        _sniperButton.HorizontalExpand = true;
        _standardButton.OnPressed += _ => SetMode(BsaFireMode.Standard);
        _sniperButton.OnPressed += _ => SetMode(BsaFireMode.Sniper);
        modeRow.AddChild(_standardButton);
        modeRow.AddChild(_sniperButton);
        root.AddChild(modeRow);
        Style(_modeDescription, PhosphorDim);
        root.AddChild(_modeDescription);

        root.AddChild(Rule());

        root.AddChild(Style(new Label { Text = "[ " + T("bsa-ui-gps-header") + " ]" }, Phosphor));

        _noBeaconsLabel.Text = "  " + T("bsa-ui-gps-empty");
        Style(_noBeaconsLabel, PhosphorDim);

        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false, MinHeight = 140 };
        var scrollBody = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        scrollBody.AddChild(_noBeaconsLabel);
        scrollBody.AddChild(_beaconList);
        scroll.AddChild(scrollBody);
        root.AddChild(scroll);

        UpdateFireButtonText();
    }

    private Control BuildOffsetPanel()
    {
        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(12),
            SeparationOverride = 6,
            SetWidth = 260,
        };

        box.AddChild(Style(new Label { Text = "[ " + T("bsa-ui-offset-header") + " ]" }, Phosphor));
        box.AddChild(Rule());
        box.AddChild(Style(new Label { Text = Wrap(T("bsa-ui-offset-desc", ("max", BsaOffset.Max)), 30) }, PhosphorDim));

        AddOffsetAxis(box, _offsetX, true);
        AddOffsetAxis(box, _offsetY, false);

        var reset = new CrtButton(_font) { Text = "[ " + T("bsa-ui-offset-reset") + " ]" };
        reset.OnPressed += _ =>
        {
            if (_selEntry is { } sel)
            {
                sel.OffsetX = 0;
                sel.OffsetY = 0;
                OnSetOffset?.Invoke(sel.Cannon, 0, 0);
                Refresh();
            }
        };
        _offsetButtons.Add(reset);
        box.AddChild(reset);

        return box;
    }

    private void AddOffsetAxis(BoxContainer box, Label value, bool isX)
    {
        Style(value, Phosphor);
        box.AddChild(value);

        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        foreach (var delta in new[] { -5, -1, 1, 5 })
        {
            var d = delta;
            var button = new CrtButton(_font) { Text = d > 0 ? $"[+{d}]" : $"[{d}]" };
            button.OnPressed += _ => Nudge(isX, d);
            _offsetButtons.Add(button);
            row.AddChild(button);
        }

        box.AddChild(row);
    }

    private void Nudge(bool isX, int delta)
    {
        if (_selEntry is not { } sel)
            return;

        if (isX)
            sel.OffsetX = Math.Clamp(sel.OffsetX + delta, -BsaOffset.Max, BsaOffset.Max);
        else
            sel.OffsetY = Math.Clamp(sel.OffsetY + delta, -BsaOffset.Max, BsaOffset.Max);

        OnSetOffset?.Invoke(sel.Cannon, sel.OffsetX, sel.OffsetY);
        Refresh();
    }

    private static string Wrap(string text, int width)
    {
        var lines = new List<string>();
        var line = "  ";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length + word.Length + 1 > width && line.Trim().Length > 0)
            {
                lines.Add(line);
                line = "  ";
            }

            line += (line.Trim().Length > 0 ? " " : string.Empty) + word;
        }

        lines.Add(line);
        return string.Join("\n", lines);
    }

    private static string Signed(int value) => value > 0 ? "+" + value : value.ToString();

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _blink += args.DeltaSeconds;
        if (_blink >= 0.5f)
        {
            _blink = 0f;
            _cursor.Visible = !_cursor.Visible;
        }
    }

    public void UpdateState(BsaConsoleBoundUserInterfaceState state)
    {
        _last = state;
        var count = state.Cannons.Count;

        if (_knownCount >= 0 && count > _knownCount)
            _selected = state.Cannons[count - 1].Cannon;

        _knownCount = count;

        BsaCannonEntry? sel = null;
        foreach (var entry in state.Cannons)
        {
            if (_selected == entry.Cannon)
                sel = entry;
        }

        if (sel == null && count > 0)
        {
            sel = state.Cannons[0];
            _selected = sel.Cannon;
            _armed = null;
        }
        else if (count == 0)
        {
            _selected = null;
        }

        _selEntry = sel;
        UpdateTabs(state);
        _addTab.Disabled = count >= state.MaxCannons;
        _hintLabel.Visible = count == 0;

        var status = sel?.Status ?? BsaStatus.Unassembled;

        var statusText = status switch
        {
            BsaStatus.Unassembled => T("bsa-status-unassembled"),
            BsaStatus.Idle => T("bsa-status-idle"),
            BsaStatus.Charging => T("bsa-status-charging", ("percent", (int) ((sel?.ChargeProgress ?? 0f) * 100))),
            BsaStatus.Cooldown => T("bsa-status-cooldown", ("seconds", (int) MathF.Ceiling(sel?.CooldownRemaining ?? 0f))),
            _ => string.Empty,
        };
        _statusLabel.Text = "> " + T("bsa-ui-status", ("status", statusText));
        _statusLabel.FontColorOverride = status switch
        {
            BsaStatus.Unassembled => Bad,
            BsaStatus.Charging => Warn,
            BsaStatus.Cooldown => PhosphorDim,
            _ => Phosphor,
        };

        _progress.Visible = status == BsaStatus.Charging;
        _progress.Value = sel?.ChargeProgress ?? 0f;

        _cannonLabel.Text = sel == null
            ? string.Empty
            : "  " + T("bsa-ui-cannon",
                ("x", sel.CannonTile.X),
                ("y", sel.CannonTile.Y),
                ("dir", Loc.GetString(DirectionKey(sel.Direction))));

        var idle = status == BsaStatus.Idle;

        if (!idle)
            _armed = null;

        _offsetX.Text = "  " + T("bsa-ui-offset-x", ("value", Signed(sel?.OffsetX ?? 0)));
        _offsetY.Text = "  " + T("bsa-ui-offset-y", ("value", Signed(sel?.OffsetY ?? 0)));
        foreach (var button in _offsetButtons)
        {
            button.Disabled = !idle;
        }

        UpdateFireButtonText();
        UpdateBeacons(state, idle);
    }

    private void UpdateTabs(BsaConsoleBoundUserInterfaceState state)
    {
        var seen = new HashSet<NetEntity>();
        var index = 0;

        foreach (var entry in state.Cannons)
        {
            seen.Add(entry.Cannon);

            if (!_tabs.TryGetValue(entry.Cannon, out var tab))
            {
                var id = entry.Cannon;
                tab = new CrtButton(_font) { HorizontalExpand = true };
                tab.OnPressed += _ => SelectTab(id);
                _tabs[id] = tab;
                _tabRow.AddChild(tab);
            }

            tab.SetPositionInParent(index);
            index++;

            var selected = _selected == entry.Cannon;
            var label = T("bsa-ui-tab", ("n", index));
            var text = selected ? "[>" + label + "<]" : "[ " + label + " ]";
            if (tab.Text != text)
                tab.Text = text;

            tab.Accent = entry.Status switch
            {
                BsaStatus.Charging => Warn,
                BsaStatus.Cooldown => selected ? PhosphorDim : PhosphorOff,
                _ => selected ? Phosphor : PhosphorDim,
            };
        }

        var gone = new List<NetEntity>();
        foreach (var key in _tabs.Keys)
        {
            if (!seen.Contains(key))
                gone.Add(key);
        }

        foreach (var key in gone)
        {
            _tabRow.RemoveChild(_tabs[key]);
            _tabs.Remove(key);
        }

        _addTab.SetPositionInParent(index);
    }

    private void SelectTab(NetEntity cannon)
    {
        if (_selected == cannon)
            return;

        _selected = cannon;
        _armed = null;
        Refresh();
    }

    private static string BeaconKey(NetEntity entity) => $"beacon:{entity}";

    private BeaconRow CreateBeaconRow(NetEntity entity)
    {
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        var name = Style(new Label { HorizontalExpand = true, ClipText = true }, Phosphor);
        var fire = new CrtButton(_font);

        fire.OnPressed += _ =>
        {
            var key = BeaconKey(entity);
            if (_armed == key)
            {
                _armed = null;
                if (_selected is { } cannon)
                    OnFireBeacon?.Invoke(cannon, entity, _mode);
            }
            else
            {
                _armed = key;
            }

            Refresh();
        };

        root.AddChild(name);
        root.AddChild(fire);
        return new BeaconRow(root, name, fire);
    }

    private void UpdateBeacons(BsaConsoleBoundUserInterfaceState state, bool canFire)
    {
        var seen = new HashSet<NetEntity>();
        var index = 0;

        foreach (var beacon in state.Beacons)
        {
            seen.Add(beacon.Entity);

            if (!_rows.TryGetValue(beacon.Entity, out var row))
            {
                row = CreateBeaconRow(beacon.Entity);
                _rows[beacon.Entity] = row;
                _beaconList.AddChild(row.Root);
            }

            row.Root.SetPositionInParent(index++);

            var text = $"  {beacon.Label} [{beacon.Position}]";
            if (row.Name.Text != text)
                row.Name.Text = text;

            var armed = _armed == BeaconKey(beacon.Entity);
            var fireText = "[ " + T(armed ? "bsa-ui-fire-confirm" : "bsa-ui-fire") + " ]";
            if (row.Fire.Text != fireText)
                row.Fire.Text = fireText;

            row.Fire.Accent = armed ? Warn : Phosphor;
            row.Fire.Disabled = !canFire;
        }

        var gone = new List<NetEntity>();
        foreach (var key in _rows.Keys)
        {
            if (!seen.Contains(key))
                gone.Add(key);
        }

        foreach (var key in gone)
        {
            _beaconList.RemoveChild(_rows[key].Root);
            _rows.Remove(key);

            if (_armed == BeaconKey(key))
                _armed = null;
        }

        _noBeaconsLabel.Visible = state.Beacons.Count == 0;
    }

    private void SetMode(BsaFireMode mode)
    {
        _mode = mode;
        _armed = null;
        Refresh();
    }

    private void UpdateModeButtons()
    {
        var sniper = _mode == BsaFireMode.Sniper;
        _standardButton.Text = (sniper ? "[ " : "[>") + T("bsa-ui-mode-standard") + (sniper ? " ]" : "<]");
        _sniperButton.Text = (sniper ? "[>" : "[ ") + T("bsa-ui-mode-sniper") + (sniper ? "<]" : " ]");
        _standardButton.Accent = sniper ? PhosphorDim : Phosphor;
        _sniperButton.Accent = sniper ? Warn : PhosphorDim;
        _modeDescription.Text = "  " + T(sniper ? "bsa-ui-mode-sniper-desc" : "bsa-ui-mode-standard-desc");
    }

    private void Refresh()
    {
        if (_last != null)
            UpdateState(_last);
        else
            UpdateFireButtonText();
    }

    private void UpdateFireButtonText()
    {
        UpdateModeButtons();
    }

    private static string DirectionKey(Vector2i d) => (d.X, d.Y) switch
    {
        (0, 1) => "bsa-dir-north",
        (0, -1) => "bsa-dir-south",
        (1, 0) => "bsa-dir-east",
        (-1, 0) => "bsa-dir-west",
        _ => "bsa-dir-unknown",
    };

    private static string T(string key) => Loc.GetString(key).ToUpperInvariant();

    private static string T(string key, params (string, object)[] args) =>
        Loc.GetString(key, args).ToUpperInvariant();

    private static Font? LoadFont()
    {
        var cache = IoCManager.Resolve<IResourceCache>();
        foreach (var path in FontCandidates)
        {
            if (cache.TryGetResource<FontResource>(new ResPath(path), out var resource))
                return new VectorFont(resource, FontSize);
        }

        return null;
    }

    private static StyleBoxFlat Box(Color fill, Color border, int borderPx)
    {
        return new StyleBoxFlat
        {
            BackgroundColor = fill,
            BorderColor = border,
            BorderThickness = new Thickness(borderPx),
        };
    }

    private static Color Mix(Color a, Color b, float t)
    {
        return new Color(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, 1f);
    }

    private Label Style(Label label, Color color)
    {
        label.FontColorOverride = color;
        if (_font != null)
            label.FontOverride = _font;
        return label;
    }

    private static void StyleBar(ProgressBar bar)
    {
        bar.BackgroundStyleBoxOverride = Box(PanelBg, PhosphorDim, 1);
        bar.ForegroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = Warn };
    }

    private static Control Rule()
    {
        return new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = PhosphorDim },
            MinHeight = 1,
            HorizontalExpand = true,
        };
    }

    private sealed class BeaconRow
    {
        public readonly BoxContainer Root;
        public readonly Label Name;
        public readonly CrtButton Fire;

        public BeaconRow(BoxContainer root, Label name, CrtButton fire)
        {
            Root = root;
            Name = name;
            Fire = fire;
        }
    }

    private sealed class CrtButton : Button
    {
        private readonly Font? _buttonFont;
        private Color _accent = Phosphor;

        private bool _ready;

        public CrtButton(Font? font)
        {
            _buttonFont = font;
            _ready = true;
            ApplyStyle();
        }

        public Color Accent
        {
            get => _accent;
            set
            {
                if (_accent.Equals(value))
                    return;

                _accent = value;
                ApplyStyle();
            }
        }

        protected override void DrawModeChanged()
        {
            base.DrawModeChanged();
            ApplyStyle();
        }

        private void ApplyStyle()
        {
            if (!_ready)
                return;

            Color fill, border, text;
            switch (DrawMode)
            {
                case DrawModeEnum.Disabled:
                    fill = ScreenBg;
                    border = PhosphorOff;
                    text = PhosphorDim;
                    break;
                case DrawModeEnum.Pressed:
                    fill = Mix(PanelBg, _accent, 0.40f);
                    border = _accent;
                    text = Color.White;
                    break;
                case DrawModeEnum.Hover:
                    fill = Mix(PanelBg, _accent, 0.18f);
                    border = Mix(_accent, Color.White, 0.35f);
                    text = Mix(_accent, Color.White, 0.55f);
                    break;
                default:
                    fill = PanelBg;
                    border = _accent;
                    text = _accent;
                    break;
            }

            var box = Box(fill, border, 1);
            box.SetContentMarginOverride(StyleBox.Margin.Horizontal, 10);
            box.SetContentMarginOverride(StyleBox.Margin.Vertical, 3);

            ModulateSelfOverride = Color.White;
            StyleBoxOverride = box;
            Label.FontColorOverride = text;
            if (_buttonFont != null)
                Label.FontOverride = _buttonFont;
        }
    }

    private sealed class ScanlineOverlay : Control
    {
        private readonly Color _color;
        private readonly int _step;

        public ScanlineOverlay(Color color, int step)
        {
            _color = color;
            _step = step;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            for (var y = 0; y < PixelSize.Y; y += _step)
            {
                handle.DrawRect(new UIBox2(0, y, PixelSize.X, y + 1), _color);
            }
        }
    }
}
