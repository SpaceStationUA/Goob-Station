// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.ArenaConsole.UI;

public sealed class ADTArenaConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private ArenaConsoleWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<ArenaConsoleWindow>();
        _window.SetConsole(Owner, SendMessage);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is ADTArenaAlertMessage alert)
            _window?.Alert(alert.Text);
    }
}

// Pirate: provide only the console services used by ADT's dashboard and tank controls.
public sealed class OsContext(EntityUid owner, Action<BoundUserInterfaceMessage> send)
{
    public readonly IPrototypeManager Prototypes = IoCManager.Resolve<IPrototypeManager>();
    public readonly IResourceCache Cache = IoCManager.Resolve<IResourceCache>();
    public readonly IGameTiming Timing = IoCManager.Resolve<IGameTiming>();
    public readonly IEntityManager Entities = IoCManager.Resolve<IEntityManager>();
    public readonly EntityUid Owner = owner;
    public readonly Action<BoundUserInterfaceMessage> Send = send;
    public readonly Color Accent = Color.FromHex("#4f86d6");
}

public sealed class ArenaConsoleWindow : DefaultWindow
{
    private OsContext? _context;
    private OsConsoleDashboard _dashboard = default!;
    private OsArenaBootScreen _boot = default!;
    private OsArenaTanksView _tanks = default!;
    private readonly OsToastLayer _alerts = new();

    public void SetConsole(EntityUid owner, Action<BoundUserInterfaceMessage> send)
    {
        _context = new OsContext(owner, send);
        Title = _context.Entities.GetComponent<MetaDataComponent>(owner).EntityName;
        MinSize = new Vector2(600, 450);
        SetSize = new Vector2(840, 550);
        Contents.AddChild(_dashboard = new OsConsoleDashboard(_context));
        Contents.AddChild(_tanks = new OsArenaTanksView(_context) { Visible = false });
        Contents.AddChild(_boot = new OsArenaBootScreen(_context));
        Contents.AddChild(_alerts);
    }

    public void Alert(string text)
    {
        if (_context != null)
            _alerts.Add(text, _context.Accent, true);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_context == null ||
            !_context.Entities.TryGetComponent<ADTArenaConsoleComponent>(_context.Owner, out var console))
            return;

        _boot.BootedAt = console.BootedAt;
        var time = (_context.Timing.CurTime - console.BootedAt).TotalSeconds;
        _boot.Visible = time < OsArenaBootTimeline.Total;
        _tanks.Visible = time >= OsArenaBootTimeline.Reveal && _tanks.Playing;
        _dashboard.Visible = time >= OsArenaBootTimeline.Reveal && !_tanks.Visible;
    }
}
