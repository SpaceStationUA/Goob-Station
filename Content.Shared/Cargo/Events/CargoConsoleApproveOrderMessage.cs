// SPDX-License-Identifier: MIT

using Robust.Shared.Serialization;

namespace Content.Shared.Cargo.Events;

/// <summary>
///     Set order in database as approved.
/// </summary>
[Serializable, NetSerializable]
public sealed class CargoConsoleApproveOrderMessage : BoundUserInterfaceMessage
{
    public int OrderId;

    public NetEntity Destination; // Pirate: selected by this operator for this order.

    public CargoConsoleApproveOrderMessage(int orderId, NetEntity destination)
    {
        OrderId = orderId;
        Destination = destination;
    }
}