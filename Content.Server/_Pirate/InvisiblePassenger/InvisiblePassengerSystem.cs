// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from ArcaneSS14/arcane #310.
using Content.Server.Body.Systems;
using Content.Server.Ghost.Roles.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.InvisiblePassenger;

[RegisterComponent, Access(typeof(InvisiblePassengerSystem))]
public sealed partial class InvisibilityHeartComponent : Component
{
    [DataField]
    public EntProtoId OrganProto = "OrganInvisibilityHeart";
}

public sealed class InvisiblePassengerSystem : EntitySystem
{
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private static readonly SoundSpecifier AppearSound =
        new SoundPathSpecifier("/Audio/_Goobstation/Effects/Slasher/SlasherJauntAppear.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InvisibilityHeartComponent, GhostRoleSpawnerUsedEvent>(OnSpawned);
    }

    private void OnSpawned(EntityUid uid, InvisibilityHeartComponent marker, GhostRoleSpawnerUsedEvent args)
    {
        const string slot = "heart";
        foreach (var (part, component) in _body.GetBodyChildren(uid))
        {
            if (!component.Organs.ContainsKey(slot))
                continue;

            foreach (var (original, organ) in _body.GetPartOrgans(part, component))
            {
                if (organ.SlotId != slot || !_body.RemoveOrgan(original, organ))
                    continue;

                var heart = Spawn(marker.OrganProto);
                _body.TryCreateOrganSlot(part, slot, out _, component);
                if (!_body.InsertOrgan(part, heart, slot, component))
                {
                    _body.InsertOrgan(part, original, slot, component);
                    QueueDel(heart);
                    return;
                }

                QueueDel(original);
                SpawnAttachedTo("EffectSlasherJauntOut", Transform(uid).Coordinates);
                _audio.PlayPvs(AppearSound, uid);
                return;
            }
        }
    }
}
