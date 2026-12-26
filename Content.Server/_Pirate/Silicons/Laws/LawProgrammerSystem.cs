// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: MIT

using System.Linq;
using Content.Goobstation.Common.Silicons.Components;
using Content.Goobstation.Shared.CustomLawboard;
using Content.Server._DV.Silicons.Laws;
using Content.Server.Silicons.Laws;
using Content.Shared._CorvaxNext.Silicons.Borgs.Components;
using Content.Shared._DV.Silicons.Laws;
using Content.Shared._Pirate.MalfAI;
using Content.Shared._Pirate.Silicons.LawProgrammer;
using Content.Shared.Administration.Logs;
using Content.Shared.Construction.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Emag.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Mind.Components;
using Content.Shared.Popups;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Wires;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.Silicons.Laws;

/// <summary>
/// Moffstation handheld law programmer. Pirate keeps providers, editable boards and minds server-side.
/// </summary>
public sealed class LawProgrammerSystem : EntitySystem
{
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly EmagSystem _emag = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SiliconLawSystem _laws = default!;
    [Dependency] private readonly LockSystem _lock = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SlavedBorgSystem _slaved = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedWiresSystem _wires = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LawProgrammerComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<LawProgrammerComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<LawProgrammerComponent, BoundUIOpenedEvent>(OnOpen);
        SubscribeLocalEvent<LawProgrammerTargetComponent, InteractUsingEvent>(OnInteract, before: [typeof(ItemSlotsSystem)]);
        SubscribeLocalEvent<LawProgrammerTargetComponent, DoAfterAttemptEvent<ProgramLawsDoAfter>>(OnAttempt);
        SubscribeLocalEvent<LawProgrammerTargetComponent, ProgramLawsDoAfter>(OnProgram);
        SubscribeLocalEvent<LawProgrammerTargetComponent, MindAddedMessage>(OnMindAdded, before: [typeof(SiliconLawSystem)]);
        SubscribeLocalEvent<LawProgrammerTargetComponent, MindRemovedMessage>(OnMindRemoved);
    }

    private void OnInserted(Entity<LawProgrammerComponent> tool, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != tool.Comp.LawBoardSlot)
            return;
        _appearance.SetData(tool.Owner, LawReprogrammerVisuals.Filled, true);
        UpdateUi(tool);
    }

    private void OnRemoved(Entity<LawProgrammerComponent> tool, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != tool.Comp.LawBoardSlot || TerminatingOrDeleted(tool))
            return;
        _appearance.SetData(tool.Owner, LawReprogrammerVisuals.Filled, false);
        UpdateUi(tool);
    }

    private void OnOpen(Entity<LawProgrammerComponent> tool, ref BoundUIOpenedEvent args)
    {
        if (args.UiKey is LawProgrammerUiKey.Key)
            UpdateUi(tool);
    }

    private void UpdateUi(Entity<LawProgrammerComponent> tool)
    {
        if (!_ui.IsUiOpen(tool.Owner, LawProgrammerUiKey.Key))
            return;

        var state = ReadBoard(tool) is { } board
            ? new LawProgrammerBuiState(Name(board.Id).ToUpperInvariant(), board.Laws.Laws)
            : new LawProgrammerBuiState(null, null);
        _ui.SetUiState(tool.Owner, LawProgrammerUiKey.Key, state);
    }

    private (EntityUid Id, SiliconLawset Laws)? ReadBoard(Entity<LawProgrammerComponent> tool)
    {
        if (_slots.GetItemOrNull(tool.Owner, tool.Comp.LawBoardSlot) is not { } board ||
            !HasComp<CircuitboardComponent>(board) || HasComp<ExperimentalLawProviderComponent>(board) ||
            !TryComp<SiliconLawProviderComponent>(board, out var provider))
            return null;

        // Pirate: a custom board uses a placeholder prototype. Copy the actual edited text.
        var laws = _laws.GetLawset(provider.Laws);
        if (TryComp<CustomLawboardComponent>(board, out var custom))
            laws.Laws = custom.Laws.Select(law => law.ShallowClone()).ToList();
        else if (provider.Lawset != null)
            laws = provider.Lawset.Clone();

        return (board, laws);
    }

    private bool IsProtected(Entity<LawProgrammerTargetComponent> target)
    {
        // Pirate: remote AI shells and malfunctioning / emagged silicons have separate control and role state.
        return target.Comp.IsImmune || HasComp<StationAiHeldComponent>(target) ||
               HasComp<AiRemoteControllerComponent>(target) || HasComp<AiRemoteBrainComponent>(target) ||
               HasComp<MalfAiControlledComponent>(target) || _emag.CheckFlag(target, EmagType.Interaction);
    }

    private LocId? CheckTarget(Entity<LawProgrammerTargetComponent> target, EntityUid user, EntityUid tool,
        out EntityUid mind, out EntityUid? brain)
    {
        mind = default;
        brain = null;
        if (target.Owner == user || IsProtected(target))
            return "law-programmer-interaction-failure-target-immune";
        if (_hands.GetActiveItem(user) != tool || !_interaction.InRangeAndAccessible(user, target.Owner))
            return "law-programmer-interaction-failure-interrupted";

        if (TryComp<BorgChassisComponent>(target, out var chassis))
        {
            if (_lock.IsLocked(target.Owner) || !_wires.IsPanelOpen(target.Owner))
                return "law-programmer-interaction-failure-panel";
            if (!HasComp<SiliconLawProviderComponent>(target))
                return "law-programmer-interaction-failure-target-immune";
            brain = chassis.BrainEntity;
            if (brain is { } id && (HasComp<AiRemoteBrainComponent>(id) ||
                TryComp<LawProgrammerTargetComponent>(id, out var installed) && installed.IsImmune))
                return "law-programmer-interaction-failure-target-immune";
        }
        else if (HasComp<BorgBrainComponent>(target))
            brain = target.Owner;
        else
            return "law-programmer-interaction-failure-target-immune";

        if (!TryComp<MindContainerComponent>(target, out var container) || container.Mind is not { } occupant)
            return "law-programmer-interaction-failure-target-absent";

        mind = occupant;
        return null;
    }

    private void OnInteract(Entity<LawProgrammerTargetComponent> target, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<LawProgrammerComponent>(args.Used, out var programmer))
            return;

        args.Handled = true;
        if (CheckTarget(target, args.User, args.Used, out var mind, out var brain) is { } error)
        {
            _popup.PopupEntity(Loc.GetString(error), target.Owner, args.User);
            _audio.PlayPvs(programmer.FailureSound, args.Used);
            return;
        }

        if (ReadBoard((args.Used, programmer)) is not { } board || board.Laws.Laws.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("law-programmer-interaction-failure-board"), target.Owner, args.User);
            _audio.PlayPvs(programmer.FailureSound, args.Used);
            return;
        }

        var ev = new ProgramLawsDoAfter { Board = board.Id, Mind = mind, Brain = brain, Laws = board.Laws };
        var delay = programmer.BaseAttemptDuration * target.Comp.DurationMultiplier;
        var action = new DoAfterArgs(EntityManager, args.User, delay, ev, target, target, args.Used)
        {
            AttemptFrequency = AttemptFrequency.EveryTick,
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
            DuplicateCondition = DuplicateConditions.SameTool,
        };
        if (_doAfter.TryStartDoAfter(action))
            _audio.PlayPvs(programmer.AttemptSound, args.Used);
    }

    private bool CanFinish(Entity<LawProgrammerTargetComponent> target, ProgramLawsDoAfter ev)
    {
        return ev.Used is { } tool && TryComp<LawProgrammerComponent>(tool, out var programmer) &&
               _slots.GetItemOrNull(tool, programmer.LawBoardSlot) == ev.Board &&
               CheckTarget(target, ev.User, tool, out var mind, out var brain) == null &&
               ev.Mind == mind && ev.Brain == brain;
    }

    private void OnAttempt(Entity<LawProgrammerTargetComponent> target, ref DoAfterAttemptEvent<ProgramLawsDoAfter> args)
    {
        if (!CanFinish(target, args.Event))
            args.Cancel();
    }

    private void OnProgram(Entity<LawProgrammerTargetComponent> target, ref ProgramLawsDoAfter args)
    {
        if (args.Handled || args.Used is not { } tool || !TryComp<LawProgrammerComponent>(tool, out var programmer))
            return;

        args.Handled = true;
        if (args.Cancelled || !CanFinish(target, args) || ReadBoard((tool, programmer)) is not { } board ||
            !board.Laws.Laws.SequenceEqual(args.Laws.Laws) || board.Laws.ObeysTo != args.Laws.ObeysTo)
        {
            _popup.PopupEntity(Loc.GetString("law-programmer-interaction-failure-interrupted"), target.Owner, args.User);
            _audio.PlayPvs(programmer.FailureSound, tool);
            return;
        }

        var program = EnsureComp<ProgrammedBorgBrainComponent>(args.Mind);
        program.Brain = args.Brain;
        program.Program = board.Laws;
        program.WrittenChassis = HasComp<BorgChassisComponent>(target) ? target.Owner : null;
        if (program.WrittenChassis is { } chassis)
            ApplyProgram(chassis, program);

        _adminLog.Add(LogType.SiliconLaws, LogImpact.High,
            $"{ToPrettyString(args.User):player} programmed {ToPrettyString(target.Owner)} with {ToPrettyString(board.Id)}: {board.Laws.LoggingString()}");
        _popup.PopupEntity(Loc.GetString("law-programmer-interaction-success"), target.Owner, args.User);
        _audio.PlayPvs(programmer.SuccessSound, tool);
    }

    private void ApplyProgram(EntityUid chassis, ProgrammedBorgBrainComponent program)
    {
        var current = _laws.GetLaws(chassis);
        if (program.Chassis != chassis || !StillInstalled(program, current))
            program.Previous = current.Clone();

        var next = program.Program.Clone();
        if (TryComp<SlavedBorgComponent>(chassis, out var slaved))
        {
            _slaved.RemoveLaw(next, slaved.Law);
            _slaved.AddLaw(next, slaved.Law);
        }

        program.Chassis = chassis;
        program.Installed = next.Clone();
        var provider = Comp<SiliconLawProviderComponent>(chassis);
        provider.Lawset = next;
        _laws.SetLaws(next.Laws, chassis, provider.LawUploadSound);
    }

    private static bool StillInstalled(ProgrammedBorgBrainComponent program, SiliconLawset current)
    {
        return program.Installed is { } installed && current.ObeysTo == installed.ObeysTo &&
               current.Laws.SequenceEqual(installed.Laws);
    }

    private void OnMindAdded(Entity<LawProgrammerTargetComponent> target, ref MindAddedMessage args)
    {
        // Special chassis provide their own laws. Inserting a pre-programmed brain must not bypass their longer write.
        if (!TryComp<ProgrammedBorgBrainComponent>(args.Mind.Owner, out var program) ||
            !TryComp<BorgChassisComponent>(target, out var chassis) || chassis.BrainEntity is not { } brain ||
            program.Brain != brain || !HasComp<SiliconLawProviderComponent>(target) || IsProtected(target) ||
            target.Comp.DurationMultiplier > 1 && program.WrittenChassis != target.Owner)
            return;

        ApplyProgram(target.Owner, program);
    }

    private void OnMindRemoved(Entity<LawProgrammerTargetComponent> target, ref MindRemovedMessage args)
    {
        if (!TryComp<ProgrammedBorgBrainComponent>(args.Mind.Owner, out var program) || program.Chassis != target.Owner)
            return;

        // An intervening upload, ion storm or hostile takeover supersedes the old program.
        if (!TryComp<SiliconLawProviderComponent>(target, out var provider) ||
            provider.Lawset is not { } current || !StillInstalled(program, current) || IsProtected(target))
        {
            RemComp<ProgrammedBorgBrainComponent>(args.Mind.Owner);
            return;
        }

        if (program.Previous is { } previous && !TerminatingOrDeleted(target))
        {
            provider.Lawset = previous;
            _laws.SetLawsSilent(previous.Laws, target.Owner);
        }

        program.Chassis = null;
        program.Previous = null;
        program.Installed = null;
    }
}
