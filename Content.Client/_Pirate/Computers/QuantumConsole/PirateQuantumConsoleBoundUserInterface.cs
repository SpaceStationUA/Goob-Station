using Content.Client.UserInterface;
using Content.Shared._Pirate.Bitrunning;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.Computers.QuantumConsole;

public sealed class PirateQuantumConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private PirateQuantumConsoleWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<PirateQuantumConsoleWindow>();
        _window.OnSetDomain += id => SendMessage(new PirateQuantumConsoleSetDomainMessage(id));
        _window.OnStopDomain += () => SendMessage(new PirateQuantumConsoleStopDomainMessage());
        _window.OnRandomize += () => SendMessage(new PirateQuantumConsoleRandomizeMessage());
        _window.OnRefresh += () => SendMessage(new PirateQuantumConsoleRefreshMessage());
        _window.OnToggleBroadcast += enabled => SendMessage(new PirateQuantumConsoleBroadcastMessage(enabled));
        _window.OnWatch += avatar => SendMessage(new PirateQuantumWatchMessage(avatar));
        // The initial private roster can arrive before the client has opened its window.
        SendMessage(new PirateQuantumConsoleRefreshMessage());
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is PirateQuantumCameraMessage camera)
            _window?.SetCamera(camera.Camera, camera.Avatar);
        else if (message is PirateQuantumRosterMessage roster)
            _window?.UpdateRoster(roster);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is PirateQuantumConsoleState consoleState)
            _window?.UpdateState(consoleState);
    }
}
