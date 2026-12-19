// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Trauma Station 855662c6, CargoConsoleMenu.Trauma.cs.
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Cargo.UI;

public sealed partial class CargoConsoleMenu
{
    private readonly List<NetEntity> _destinations = new();
    public NetEntity? SelectedDestination { get; private set; }

    private void SelectDestination(OptionButton.ItemSelectedEventArgs args)
    {
        DestinationOptions.SelectId(args.Id);
        SelectedDestination = args.Id == 0 ? null : _destinations[args.Id - 1];
        foreach (var child in Requests.Children)
        {
            if (child is CargoOrderRow row)
                row.Approve.Disabled = SelectedDestination == null;
        }
    }

    public void UpdateDestinations(Dictionary<NetEntity, string> destinations)
    {
        DestinationOptions.Clear();
        DestinationOptions.AddItem(Loc.GetString("pirate-cargo-destination"), 0);
        _destinations.Clear();
        foreach (var (uid, name) in destinations)
        {
            _destinations.Add(uid);
            DestinationOptions.AddItem(name, _destinations.Count);
        }

        // Never substitute another destination for a vanished pad.
        if (SelectedDestination is { } old && !destinations.ContainsKey(old))
            SelectedDestination = null;

        DestinationOptions.SelectId(SelectedDestination is { } selected ? _destinations.IndexOf(selected) + 1 : 0);
    }
}
