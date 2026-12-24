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
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is PirateQuantumConsoleState consoleState)
            _window?.UpdateState(consoleState);
    }
}
