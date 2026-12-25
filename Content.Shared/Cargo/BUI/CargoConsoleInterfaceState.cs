// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.Cargo; // Pirate
using Content.Shared._Pirate.Traitor; // Pirate
using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Cargo.BUI;

[NetSerializable, Serializable]
public sealed class CargoConsoleInterfaceState : BoundUserInterfaceState
{
    public string Name;
    public int Count;
    public int Capacity;
    public NetEntity Station;
    public List<CargoOrderData> Orders;
    public List<RansomData> Ransoms; // Pirate
    public List<ProtoId<CargoProductPrototype>> Products;

    public CargoCategorySurge? Surge; // Pirate
    public Dictionary<NetEntity, string> Destinations = new(); // Pirate

    // Pirate: ransom entries are shown in the cargo console.
    public CargoConsoleInterfaceState(string name, int count, int capacity, NetEntity station, List<CargoOrderData> orders, List<RansomData> ransoms, List<ProtoId<CargoProductPrototype>> products)
    {
        Name = name;
        Count = count;
        Capacity = capacity;
        Station = station;
        Orders = orders;
        Ransoms = ransoms; // Pirate
        Products = products;
    }
}
