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

/// <summary>
/// Console window in a "blue CRT" style: dark navy screen, monospace phosphor-blue text,
/// scanlines and a blinking cursor. Built in code (no XAML).
/// Firing needs two clicks (arm, then confirm) so a misclick can't level a department.
///
/// All colours are the constants right below, tweak them freely.
/// </summary>
public sealed class BluespaceArtilleryWindow : DefaultWindow
{
    // ---- CRT palette --------------------------------------------------
    private static readonly Color ScreenBg = Color.FromHex("#04101c");
    private static readonly Color PanelBg = Color.FromHex("#071b2e");
    private static readonly Color Border = Color.FromHex("#2a7fb8");
    private static readonly Color Phosphor = Color.FromHex("#7fd4ff");     // main text
    private static readonly Color PhosphorDim = Color.FromHex("#3d83ad");  // secondary text, rules, disabled text
    private static readonly Color PhosphorOff = Color.FromHex("#1e4a68");  // disabled button border
    private static readonly Color Warn = Color.FromHex("#ffcf6b");         // charging / armed
    private static readonly Color Bad = Color.FromHex("#ff7a8a");          // errors, "not assembled"
    private static readonly Color Scanline = new(0f, 0f, 0f, 0.28f);
    private const int ScanlineStep = 3;   // px between scanlines
    private const int FontSize = 11;

    /// <summary>
    /// Fonts that exist in this fork, in order of preference. Both cover Latin, Cyrillic (including the
    /// Ukrainian letters) and the block cursor. One that fails to load is skipped, so there is always text.
    /// </summary>
    private static readonly string[] FontCandidates =
    {
        "/Fonts/_Goobstation/NotoSansMono/NotoSansMono-Regular.ttf",
        "/Fonts/NotoSans/NotoSans-Regular.ttf",
    };

    public event Action? OnAssemble;
    public event Action<NetEntity, BsaFireMode>? OnFireBeacon;

    private readonly Font? _font;

    private readonly Label _statusLabel = new();
    private readonly Label _cannonLabel = new();
    private readonly Label _cursor = new() { Text = "█" };
    private readonly ProgressBar _progress = new() { MinValue = 0, MaxValue = 1, MinHeight = 16, Visible = false };
    private readonly CrtButton _assembleButton;
    private readonly BoxContainer _beaconList = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly Label _noBeaconsLabel = new();

    /// <summary>One row per target. Rows are updated in place so a click is never lost to a rebuild.</summary>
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
        _assembleButton = new CrtButton(_font);
        _standardButton = new CrtButton(_font);
        _sniperButton = new CrtButton(_font);

        Title = T("bsa-ui-title");
        MinSize = new Vector2(460, 540);

        // Screen: the content panel with the scanline overlay drawn on top of it.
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
        panel.AddChild(root);

        // Header: "> TITLE █"
        var header = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        header.AddChild(Style(new Label { Text = "> " + T("bsa-ui-title") }, Phosphor));
        header.AddChild(Style(_cursor, Phosphor));
        root.AddChild(header);
        root.AddChild(Rule());

        // Status block.
        Style(_statusLabel, Phosphor);
        Style(_cannonLabel, PhosphorDim);
        StyleBar(_progress);

        root.AddChild(_statusLabel);
        root.AddChild(_progress);
        root.AddChild(_cannonLabel);

        _assembleButton.Text = "[ " + T("bsa-ui-assemble") + " ]";
        _assembleButton.OnPressed += _ => OnAssemble?.Invoke();
        root.AddChild(_assembleButton);

        root.AddChild(Rule());

        // Fire mode.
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

        // GPS / beacons.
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

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        // Blinking terminal cursor.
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

        // Status line.
        var statusText = state.Status switch
        {
            BsaStatus.Unassembled => T("bsa-status-unassembled"),
            BsaStatus.Idle => T("bsa-status-idle"),
            BsaStatus.Charging => T("bsa-status-charging", ("percent", (int) (state.ChargeProgress * 100))),
            BsaStatus.Cooldown => T("bsa-status-cooldown", ("seconds", (int) MathF.Ceiling(state.CooldownRemaining))),
            _ => string.Empty,
        };
        _statusLabel.Text = "> " + T("bsa-ui-status", ("status", statusText));
        _statusLabel.FontColorOverride = state.Status switch
        {
            BsaStatus.Unassembled => Bad,
            BsaStatus.Charging => Warn,
            BsaStatus.Cooldown => PhosphorDim,
            _ => Phosphor,
        };

        _progress.Visible = state.Status == BsaStatus.Charging;
        _progress.Value = state.ChargeProgress;

        // Cannon / grid info, so players can orient themselves.
        _cannonLabel.Text = state.Status == BsaStatus.Unassembled
            ? string.Empty
            : "  " + T("bsa-ui-cannon",
                ("x", state.CannonTile.X),
                ("y", state.CannonTile.Y),
                ("dir", Loc.GetString(DirectionKey(state.Direction))));

        var idle = state.Status == BsaStatus.Idle;

        // A pending "confirm" must not survive the cannon leaving the ready state (another console may have
        // started the charge). Routine list updates while idle leave it alone.
        if (!idle)
            _armed = null;

        _assembleButton.Disabled = state.Status != BsaStatus.Unassembled;

        UpdateFireButtonText();
        UpdateBeacons(state, idle);
    }

    // ---- beacons / GPS --------------------------------------------------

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
                OnFireBeacon?.Invoke(entity, _mode);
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

        // Targets that disappeared (GPS switched off, locator destroyed...).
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

    // ---- helpers --------------------------------------------------------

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

    /// <summary>Localized text in capitals, like an old terminal.</summary>
    private static string T(string key) => Loc.GetString(key).ToUpperInvariant();

    private static string T(string key, params (string, object)[] args) =>
        Loc.GetString(key, args).ToUpperInvariant();

    // ---- styling --------------------------------------------------------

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

    /// <summary>
    /// A button that draws its own dark box and text colour for every state (normal, hover, pressed,
    /// disabled). The stock stylesheet tints buttons with a palette colour; tinting one with the same
    /// colour as its text makes the text vanish into the background, so the tint is switched off here.
    /// </summary>
    private sealed class CrtButton : Button
    {
        private readonly Font? _buttonFont;
        private Color _accent = Phosphor;

        // The base ContainerButton constructor calls DrawModeChanged() before our fields and the
        // Label exist, so styling is skipped until the constructor below has run.
        private bool _ready;

        public CrtButton(Font? font)
        {
            _buttonFont = font;
            _ready = true;
            ApplyStyle();
        }

        /// <summary>Border and text colour in the normal state.</summary>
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

            ModulateSelfOverride = Color.White; // no stylesheet tint, our colours are final
            StyleBoxOverride = box;
            Label.FontColorOverride = text;
            if (_buttonFont != null)
                Label.FontOverride = _buttonFont;
        }
    }

    /// <summary>Thin dark horizontal lines over everything, like CRT scanlines.</summary>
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
