// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Movement.Systems;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.AntagArsenal;

// Adapted from OmuStation's RadiusBuff. A single server pulse per listener keeps
// multiple instruments from multiplying the healing or speed bonus.
[RegisterComponent]
public sealed partial class ShredderAuraComponent : Component
{
    [DataField]
    public DamageSpecifier Heal = new()
    {
        DamageDict =
        {
            { "Blunt", -0.8f },
            { "Slash", -0.8f },
            { "Piercing", -0.8f },
            { "Heat", -0.5f },
            { "Cold", -0.5f },
            { "Shock", -0.5f },
            { "Asphyxiation", -0.8f },
            { "Bloodloss", -0.2f },
        },
    };
}

[RegisterComponent]
public sealed partial class ShredderHeadphonesComponent : Component;

public sealed partial class ShredderSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MovementModStatusSystem _speed = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly EntProtoId Buff = "StatusEffectShredder";
    private static readonly EntProtoId Effect = "EffectShredder";
    private const float Range = 4f;
    private readonly HashSet<EntityUid> _listeners = new();
    private TimeSpan _nextPulse;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextPulse)
            return;

        _nextPulse = _timing.CurTime + TimeSpan.FromSeconds(3);
        _listeners.Clear();
        var query = EntityQueryEnumerator<ShredderAuraComponent, WieldableComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var aura, out var wieldable, out var transform))
        {
            var musician = transform.ParentUid;
            if (!wieldable.Wielded || !_hands.IsHolding(musician, uid))
                continue;

            Apply(musician, aura);
            var center = _transform.GetMapCoordinates(musician);
            foreach (var listener in _lookup.GetEntitiesInRange<InventoryComponent>(center, Range))
            {
                if (center.InRange(_transform.GetMapCoordinates(listener.Owner), Range) &&
                    (HasHeadphones(listener.Owner, "ears") || HasHeadphones(listener.Owner, "neck") || HasHeadphones(listener.Owner, "head")))
                    Apply(listener.Owner, aura);
            }
        }
    }

    private bool HasHeadphones(EntityUid uid, string slot)
    {
        return _inventory.TryGetSlotEntity(uid, slot, out var item) && HasComp<ShredderHeadphonesComponent>(item);
    }

    private void Apply(EntityUid uid, ShredderAuraComponent aura)
    {
        if (!_listeners.Add(uid) || !_speed.TryUpdateMovementSpeedModDuration(uid, Buff, TimeSpan.FromSeconds(5), 1.1f))
            return;

        _damage.TryChangeDamage(uid, aura.Heal, ignoreResistances: true, interruptsDoAfters: false,
            targetPart: TargetBodyPart.All, splitDamage: SplitDamageBehavior.SplitEnsureAll, canMiss: false);
        var effect = SpawnAttachedTo(Effect, Transform(uid).Coordinates);
        _transform.SetParent(effect, uid);
    }
}
