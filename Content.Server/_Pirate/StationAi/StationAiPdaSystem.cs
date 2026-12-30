// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Access.Components;
using Content.Server.Access.Systems;
using Content.Server.PDA;
using Content.Shared._Pirate.StationAi;
using Content.Shared.PDA;
using Content.Shared.PDA.Ringer;
using Content.Shared.Silicons.StationAi;
using Content.Shared.UserInterface;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.StationAi;

public sealed class StationAiPdaSystem : EntitySystem
{
    [Dependency] private readonly SharedStationAiSystem _ai = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly IdCardSystem _cards = default!;
    [Dependency] private readonly PdaSystem _pdas = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StationAiPdaOwnerComponent, EntGotInsertedIntoContainerMessage>(OnInsert);
        SubscribeLocalEvent<StationAiPdaOwnerComponent, EntGotRemovedFromContainerMessage>(OnRemove);
        SubscribeLocalEvent<StationAiHeldComponent, OpenPDAUIEvent>(OnOpen);
        SubscribeLocalEvent<EntityRenamedEvent>(OnRename);
        SubscribeLocalEvent<StationAiPdaComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<StationAiPdaComponent, BoundUserInterfaceMessageAttempt>(OnMessageAttempt);
        SubscribeLocalEvent<StationAiPdaComponent, ContainerGettingRemovedAttemptEvent>(OnRemovePda);
        SubscribeLocalEvent<StationAiPdaComponent, ContainerIsRemovingAttemptEvent>(OnRemoveCard);
    }

    private void OnInsert(Entity<StationAiPdaOwnerComponent> brain, ref EntGotInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != StationAiHolderComponent.Container ||
            !HasComp<StationAiCoreComponent>(args.Container.Owner) ||
            !_containers.TryGetContainer(brain.Owner, StationAiPdaOwnerComponent.Container, out var slot))
            return;

        // Store the device on the brain so transfers retain the number and private messages.
        // This also lets normal PDA notifications go straight to the AI actor.
        if (slot.Count == 0 && !TrySpawnInContainer(brain.Comp.Device, brain.Owner, slot.ID, out _))
            return;

        SetIdentity(brain.Owner, Name(brain.Owner));
    }

    private void OnRename(ref EntityRenamedEvent args)
    {
        if (HasComp<StationAiPdaOwnerComponent>(args.Uid))
            SetIdentity(args.Uid, args.NewName);
    }

    private void SetIdentity(EntityUid brain, string name)
    {
        if (!TryGetPda(brain, out var device) || !TryComp<PdaComponent>(device, out var pda) ||
            pda.ContainedId is not { } card)
            return;

        // Extended-access setup reruns passenger presets after the AI gets its name.
        RemComp<PresetIdCardComponent>(card);
        _cards.TryChangeFullName(card, name);
        _cards.TryChangeJobTitle(card, Loc.GetString("job-name-station-ai"));
        _pdas.SetOwner(device, pda, brain, name);
    }

    private void OnRemove(Entity<StationAiPdaOwnerComponent> brain, ref EntGotRemovedFromContainerMessage args)
    {
        if (args.Container.ID != StationAiHolderComponent.Container || !TryGetPda(brain.Owner, out var device))
            return;

        _ui.CloseUi(device, PdaUiKey.Key);
        _ui.CloseUi(device, RingerUiKey.Key);
    }

    private void OnOpen(Entity<StationAiHeldComponent> brain, ref OpenPDAUIEvent args)
    {
        if (args.Handled || args.Performer != brain.Owner || !_ai.TryGetCore(brain.Owner, out _) ||
            !TryGetPda(brain.Owner, out var device))
            return;

        _ui.OpenUi(device, PdaUiKey.Key, brain.Owner);
        args.Handled = true;
    }

    private bool TryGetPda(EntityUid brain, out EntityUid device)
    {
        device = default;
        if (!_containers.TryGetContainer(brain, StationAiPdaOwnerComponent.Container, out var slot) || slot.Count != 1)
            return false;

        device = slot.ContainedEntities[0];
        return HasComp<StationAiPdaComponent>(device) && !TerminatingOrDeleted(device);
    }

    private bool IsOwner(EntityUid device, EntityUid actor)
        => HasComp<StationAiHeldComponent>(actor) && _ai.TryGetCore(actor, out _) &&
            TryGetPda(actor, out var owned) && owned == device;

    private void OnOpenAttempt(Entity<StationAiPdaComponent> device, ref ActivatableUIOpenAttemptEvent args)
    {
        if (!IsOwner(device, args.User))
            args.Cancel();
    }

    private void OnMessageAttempt(Entity<StationAiPdaComponent> device, ref BoundUserInterfaceMessageAttempt args)
    {
        if (!IsOwner(device, args.Actor))
            args.Cancel();
    }

    private void OnRemovePda(Entity<StationAiPdaComponent> device, ref ContainerGettingRemovedAttemptEvent args)
    {
        if (args.Container.ID == StationAiPdaOwnerComponent.Container)
            args.Cancel();
    }

    private void OnRemoveCard(Entity<StationAiPdaComponent> device, ref ContainerIsRemovingAttemptEvent args)
    {
        if (args.Container.ID == PdaComponent.PdaIdSlotId)
            args.Cancel();
    }
}
