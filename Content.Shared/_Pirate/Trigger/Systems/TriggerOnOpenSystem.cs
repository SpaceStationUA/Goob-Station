using Content.Shared.Trigger;
using Content.Shared.Storage.Components;
using Content.Shared._Pirate.Trigger.Components.Triggers;

namespace Content.Shared._Pirate.Trigger.Systems;

public sealed class TriggerOnOpenSystem : TriggerOnXSystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TriggerOnOpenComponent, StorageAfterOpenEvent>(OnStorageOpen);
    }

    private void OnStorageOpen(Entity<TriggerOnOpenComponent> ent, ref StorageAfterOpenEvent args)
    {
        var key = ent.Comp.KeyOut;
        if (ent.Comp.RemoveOnTrigger)
            RemComp<TriggerOnOpenComponent>(ent.Owner);

        Trigger.Trigger(ent.Owner, null, key);
    }
}
