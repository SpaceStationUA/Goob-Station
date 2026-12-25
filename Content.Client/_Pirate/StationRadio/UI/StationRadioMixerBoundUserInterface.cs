// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using System.Net;
using System.Net.Sockets;
using Content.Shared._Pirate.StationRadio;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.StationRadio.UI;

[UsedImplicitly]
public sealed partial class StationRadioMixerBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private static readonly TimeSpan _sendInterval = TimeSpan.FromSeconds(0.1);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IClientNetManager _net = default!;
    [Dependency] private IUriOpener _opener = default!;
    private TimeSpan _awaitingLink;

    [ViewVariables]
    private StationRadioMixerWindow? _window;

    private TimeSpan _lastSend;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<StationRadioMixerWindow>();
        _window.OnFaderChanged += OnFaderChanged;
        _window.OnConnect += connect => SendMessage(new StationRadioLiveMessage(connect));
        _window.OnOpenStudio += () =>
        {
            _awaitingLink = _timing.RealTime + TimeSpan.FromSeconds(10);
            SendMessage(new RadioStudioRequest());
        };
        _window.OnTransport += (source, action, slot) => SendMessage(new StationRadioMixerTransportMessage(source, action, slot));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is not RadioStudioLink link || _timing.RealTime >= _awaitingLink)
            return;

        _awaitingLink = TimeSpan.Zero;
        var url = link.Url;
        if (url.Length == 0 && _net.ServerChannel is { } channel)
        {
            var address = channel.RemoteEndPoint.Address;
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            var host = IPAddress.IsLoopback(address) ? "localhost" :
                address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
            url = $"http://{host}:{link.StatusPort}/voice/";
        }

        try
        {
            // IUriOpener validates absolute HTTP(S) URLs inside the engine.
            _opener.OpenUri(url + "studio/#" + link.Ticket);
        }
        catch (ArgumentException)
        {
            Logger.Warning("Invalid radio studio URL.");
        }
    }

    private void OnFaderChanged(StationRadioMixerFader fader, NetEntity? source, float value, bool released)
    {
        var now = _timing.RealTime;
        if (!released && now - _lastSend < _sendInterval)
            return;

        _lastSend = now;
        SendMessage(new StationRadioMixerSetGainMessage(fader, source, value));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is StationRadioMixerState mixerState)
            _window?.UpdateState(mixerState);
    }
}
