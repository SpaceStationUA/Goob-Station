using Content.Goobstation.Shared.GPS;
using Content.Shared._Pirate.GPS; // Pirate
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Goobstation.Client.GPS;

[UsedImplicitly]
public sealed class GpsBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private GpsWindow? _window;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<GpsWindow>();
        _window.OnClose += Close;
        _window.TrackedEntitySelected += OnTrackedEntitySelected;
        _window.GpsNameChanged += OnGpsNameChanged;
        _window.DistressPressed += OnDistressPressed;
        _window.PartnerSosPressed += () => SendMessage(new GpsPartnerSosMessage()); // Pirate
        _window.EnabledPressed += OnEnabledPressed;
        _window.Waypoints.AddPoint += name => SendMessage(new GpsAddWaypointMessage(name)); // Pirate
        _window.Waypoints.RemovePoint += id => SendMessage(new GpsRemoveWaypointMessage(id)); // Pirate

        UpdateWindow();

        _window.UpdateGpsName(Owner); // Because of shitty logic i have to do that here

        // Pirate: a server-side open can arrive before the client has a window for the reply.
        if (PlayerManager.LocalEntity is { } actor && UiSystem.IsUiOpen(Owner, UiKey, actor))
            SendPredictedMessage(new GpsRequestWaypointsMessage());
    }

    // Pirate: only waypoint edits require rebuilding their rows.
    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is GpsWaypointsMessage waypoints)
            _window?.Waypoints.Populate(waypoints);
    }

    public void UpdateWindow()
    {
        if (_window != null)
            _window.UpdateState(Owner);
    }

    private void OnTrackedEntitySelected(NetEntity? netEntity)
    {
        SendPredictedMessage(new GpsSetTrackedEntityMessage(netEntity));
    }

    private void OnGpsNameChanged(string newName)
    {
        SendPredictedMessage(new GpsSetGpsNameMessage(newName));
    }

    private void OnDistressPressed(bool distressed)
    {
        SendPredictedMessage(new GpsSetInDistressMessage(distressed));
    }

    private void OnEnabledPressed(bool enabled)
    {
        SendPredictedMessage(new GpsSetEnabledMessage(enabled));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _window?.Close();
            _window = null;
        }
    }
}
