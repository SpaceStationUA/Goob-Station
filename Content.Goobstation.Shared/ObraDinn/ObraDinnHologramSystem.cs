using Content.Shared.Speech;
using Content.Shared.Speech.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Spawners;

namespace Content.Goobstation.Shared.ObraDinn;

/// <summary>
/// Reveals an echo when a nearby player says the witness's name.
/// </summary>
public sealed partial class ObraDinnHologramSystem : EntitySystem
{
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ObraDinnHologramComponent, InsertIntoEntityStorageAttemptEvent>(OnStorage);

        // Pirate: play effects once, never on PVS entry or map cleanup.
        if (_net.IsClient)
            return;

        SubscribeLocalEvent<ObraDinnHologramComponent, ListenEvent>(Chat);
        SubscribeLocalEvent<ObraDinnHologramComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ObraDinnHologramComponent, TimedDespawnEvent>(OnDespawn);
    }

    private void Chat(Entity<ObraDinnHologramComponent> ent, ref ListenEvent arg)
    {
        // ListeningSystem already applies the listener's range.
        if (!string.Equals(arg.Message, ent.Comp.RealName, StringComparison.OrdinalIgnoreCase))
            return;

        _metaData.SetEntityName(ent, ent.Comp.RealName);
        RemCompDeferred<ActiveListenerComponent>(ent);
        PlayEffect(ent);
    }

    private void OnStartup(Entity<ObraDinnHologramComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<ActiveListenerComponent>(ent).Range = ent.Comp.MinDistance;
        PlayEffect(ent);
    }

    private void OnDespawn(Entity<ObraDinnHologramComponent> ent, ref TimedDespawnEvent args)
    {
        PlayEffect(ent);
    }

    private void PlayEffect(Entity<ObraDinnHologramComponent> ent)
    {
        var effect = SpawnAtPosition(ent.Comp.SpawnEffect, Transform(ent).Coordinates);
        _audio.PlayPvs(ent.Comp.Sound, effect);
    }

    private void OnStorage(Entity<ObraDinnHologramComponent> ent, ref InsertIntoEntityStorageAttemptEvent arg)
    {
        arg.Cancelled = true;
    }
}
