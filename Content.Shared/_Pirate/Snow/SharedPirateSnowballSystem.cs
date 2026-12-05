// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;

namespace Content.Shared._Pirate.Snow;

/// <summary>The thrower's client predicts the break to avoid a bounce while waiting for the server.</summary>
public abstract partial class SharedPirateSnowballSystem : EntitySystem
{
    private static readonly SoundSpecifier ImpactSound = new SoundPathSpecifier("/Audio/_Pirate/Snow/tap.ogg");

    [Dependency] private SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateSnowballComponent, ThrowDoHitEvent>(OnHit);
    }

    private void OnHit(Entity<PirateSnowballComponent> ent, ref ThrowDoHitEvent args)
    {
        if (EntityManager.IsQueuedForDeletion(ent))
            return;

        var target = args.Target;
        var thrower = args.Component.Thrower;
        var coords = Transform(ent).Coordinates;
        QueueDel(ent);
        OnBroken(ent, thrower);
        if (TerminatingOrDeleted(target))
            return;

        _audio.PlayPredicted(ImpactSound, target, thrower);
        OnImpact(ent, target, thrower, coords);
    }

    /// <summary>Runs after deletion is queued, even if the target is gone.</summary>
    protected virtual void OnBroken(Entity<PirateSnowballComponent> snowball, EntityUid? thrower)
    {
    }

    protected abstract void OnImpact(Entity<PirateSnowballComponent> snowball, EntityUid target, EntityUid? thrower, EntityCoordinates coords);
}
