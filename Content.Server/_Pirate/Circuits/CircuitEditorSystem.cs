// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Circuits;
using Content.Shared.Administration.Logs;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Popups;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.Circuits;

[RegisterComponent]
public sealed partial class CircuitEditorComponent : Component
{
    [DataField] public string SlotId = "circuit";

    // Swapping boards, replacing a program or deleting a gate invalidates previously sent indices.
    public uint Revision;
}

public sealed class CircuitEditorSystem : EntitySystem
{
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CircuitEditorComponent, EntInsertedIntoContainerMessage>(OnCircuitChanged);
        SubscribeLocalEvent<CircuitEditorComponent, EntRemovedFromContainerMessage>(OnCircuitChanged);
        Subs.BuiEvents<CircuitEditorComponent>(CircuitEditorUiKey.Key, subs =>
        {
            subs.Event<CircuitEditorRequestMessage>(OnRequest);
            subs.Event<CircuitEditorClearMessage>(OnClear);
            subs.Event<CircuitEditorImportMessage>(OnImport);
            subs.Event<CircuitEditorAddGateMessage>(OnAddGate);
            subs.Event<CircuitEditorMoveGateMessage>(OnMoveGate);
            subs.Event<CircuitEditorRemoveGateMessage>(OnRemoveGate);
            subs.Event<CircuitEditorLinkMessage>(OnLink);
            subs.Event<CircuitEditorUnlinkMessage>(OnUnlink);
        });
    }

    private void OnRequest(Entity<CircuitEditorComponent> ent, ref CircuitEditorRequestMessage args)
    {
        _ui.ServerSendUiMessage(ent.Owner, CircuitEditorUiKey.Key, GetState(ent), args.Actor);
    }

    private void OnCircuitChanged(EntityUid uid, CircuitEditorComponent comp, ContainerModifiedMessage args)
    {
        if (args.Container.ID != comp.SlotId)
            return;

        comp.Revision++;
        UpdateUI((uid, comp));
    }

    private void OnClear(Entity<CircuitEditorComponent> ent, ref CircuitEditorClearMessage args)
    {
        if (args.Revision != ent.Comp.Revision || GetCircuit(ent) is not { } circuit)
            return;

        circuit.Comp.Data = new();
        ent.Comp.Revision++;
        _adminLog.Add(LogType.DeviceLinking, LogImpact.Medium, $"{args.Actor} cleared circuit {circuit.Owner} using {ent.Owner}");
        UpdateUI(ent);
    }

    private void OnImport(Entity<CircuitEditorComponent> ent, ref CircuitEditorImportMessage args)
    {
        if (args.Revision != ent.Comp.Revision || GetCircuit(ent) is not { } circuit)
            return;

        if (args.Data == null || !args.Data.Validate())
        {
            _popup.PopupCursor(Loc.GetString("circuit-editor-invalid"), args.Actor, PopupType.MediumCaution);
            return;
        }

        circuit.Comp.Data = args.Data;
        ent.Comp.Revision++;
        _adminLog.Add(LogType.DeviceLinking, LogImpact.Medium,
            $"{args.Actor} imported {args.Data.Gates.Count} gates onto circuit {circuit.Owner} using {ent.Owner}");
        UpdateUI(ent);
    }

    private void OnAddGate(Entity<CircuitEditorComponent> ent, ref CircuitEditorAddGateMessage args)
    {
        if (args.Revision != ent.Comp.Revision || GetCircuit(ent) is not { } circuit || args.Gate == null ||
            args.Gate.Inputs is not { Count: 0 } || !args.Gate.Validate())
            return;

        var data = circuit.Comp.Data;
        if (data.Gates.Count >= CircuitComponent.MaxGates)
        {
            _popup.PopupCursor(Loc.GetString("circuit-editor-full"), args.Actor, PopupType.MediumCaution);
            return;
        }

        data.Gates.Add(args.Gate);
        UpdateUI(ent);
    }

    private void OnMoveGate(Entity<CircuitEditorComponent> ent, ref CircuitEditorMoveGateMessage args)
    {
        if (args.Revision != ent.Comp.Revision || GetCircuit(ent) is not { } circuit ||
            args.Index < 0 || args.Index >= circuit.Comp.Data.Gates.Count ||
            !float.IsFinite(args.Pos.X) || !float.IsFinite(args.Pos.Y))
            return;

        circuit.Comp.Data.Gates[args.Index].Pos = CircuitGate.ClampPosition(args.Pos);
        UpdateUI(ent);
    }

    private void OnRemoveGate(Entity<CircuitEditorComponent> ent, ref CircuitEditorRemoveGateMessage args)
    {
        if (args.Revision != ent.Comp.Revision || GetCircuit(ent) is not { } circuit ||
            args.Index < 0 || args.Index >= circuit.Comp.Data.Gates.Count)
            return;

        circuit.Comp.Data.RemoveGate(args.Index);
        ent.Comp.Revision++;
        UpdateUI(ent);
    }

    private void OnLink(Entity<CircuitEditorComponent> ent, ref CircuitEditorLinkMessage args)
    {
        if (args.Revision == ent.Comp.Revision && GetCircuit(ent) is { } circuit &&
            circuit.Comp.Data.Link(args.Input, args.Index, args.N))
            UpdateUI(ent);
    }

    private void OnUnlink(Entity<CircuitEditorComponent> ent, ref CircuitEditorUnlinkMessage args)
    {
        if (args.Revision == ent.Comp.Revision && GetCircuit(ent) is { } circuit &&
            circuit.Comp.Data.Link(CircuitIndex.Invalid, args.Index, args.N))
            UpdateUI(ent);
    }

    private Entity<CircuitComponent>? GetCircuit(Entity<CircuitEditorComponent> ent)
        => _slots.GetItemOrNull(ent.Owner, ent.Comp.SlotId) is { } uid &&
           TryComp<CircuitComponent>(uid, out var comp) ? (uid, comp) : null;

    private CircuitEditorState GetState(Entity<CircuitEditorComponent> ent)
        => new(GetCircuit(ent)?.Comp.Data, ent.Comp.Revision);

    private void UpdateUI(Entity<CircuitEditorComponent> ent)
    {
        _ui.ServerSendUiMessage(ent.Owner, CircuitEditorUiKey.Key, GetState(ent));
    }
}
