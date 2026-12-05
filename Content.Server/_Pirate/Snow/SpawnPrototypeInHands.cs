// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Construction;
using Content.Shared.Hands.EntitySystems;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Snow;

[UsedImplicitly]
[DataDefinition]
public sealed partial class PirateSpawnPrototypeInHands : IGraphAction
{
    [DataField(required: true)]
    public EntProtoId Prototype;

    [DataField]
    public int Amount = 1;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        var hands = entityManager.System<SharedHandsSystem>();
        var coords = entityManager.GetComponent<TransformComponent>(userUid ?? uid).Coordinates;
        for (var i = 0; i < Amount; i++)
        {
            var spawned = entityManager.SpawnAtPosition(Prototype, coords);
            hands.PickupOrDrop(userUid, spawned, animate: false);
        }
    }
}
