using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.MedipenRefiller;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.MedipenRefiller;

public sealed class MedipenRefillerSystem : EntitySystem
{
    [Dependency] private readonly SharedSolutionContainerSystem _solutionContainer = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly UserInterfaceSystem _userInterface = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly AppearanceSystem _appearance = default!;

    public const string InputSlotName = "beakerSlot";
    public const string MedipenSlotName = "medipenSlot";

    public const string MedipenSolutionName = "pen";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedipenRefillerComponent, ComponentStartup>(SubscribeUpdateUiState);
        SubscribeLocalEvent<MedipenRefillerComponent, SolutionContainerChangedEvent>(SubscribeUpdateUiState);
        SubscribeLocalEvent<MedipenRefillerComponent, EntRemovedFromContainerMessage>(SubscribeUpdateUiState);

        SubscribeLocalEvent<MedipenRefillerComponent, EntInsertedIntoContainerMessage>(OnEntityInserted);
        SubscribeLocalEvent<MedipenRefillerComponent, BoundUIOpenedEvent>(OnUiOpen);

        SubscribeLocalEvent<MedipenRefillerComponent, MedipenRefillerApplySettingsMessage>(OnMedipenNewSettings);
        SubscribeLocalEvent<MedipenRefillerComponent, MedipenRefillerFillMedipenMessage>(OnMedipenFill);
    }

    public void OnMedipenNewSettings(Entity<MedipenRefillerComponent> entity, ref MedipenRefillerApplySettingsMessage args)
    {
        var medipenSlot = _itemSlots.GetItemOrNull(entity.Owner, MedipenSlotName);
        if (!this.IsPowered(entity.Owner, EntityManager) || args.Label == null || args.Label.Length > MedipenRefillerComponent.MaxLabelLength ||
            medipenSlot == null || !TryComp<MedipenComponent>(medipenSlot.Value, out var medipenComponent) || medipenComponent.Used ||
            !_solutionContainer.TryGetSolution(medipenSlot.Value, MedipenSolutionName, out _, out var solution) ||
            args.Volume < 1 || args.Volume > solution.MaxVolume.Int())
            return;

        entity.Comp.CurrentLabel = FormattedMessage.RemoveMarkupPermissive(args.Label).Trim();
        entity.Comp.CurrentVolume = args.Volume;
        ClickSound(entity);

        if (entity.Comp.CurrentColor != args.Color || medipenComponent.Color != args.Color)
            _audio.PlayPvs(entity.Comp.RecolorMedipenSound, entity);

        medipenComponent.Color = args.Color;
        entity.Comp.CurrentColor = args.Color;
        Dirty(entity);

        _appearance.SetData(medipenSlot.Value, MedipenColorLayer.Empty, args.Color);
        _appearance.SetData(medipenSlot.Value, MedipenColorLayer.Fill, args.Color);

        if (entity.Comp.CurrentLabel != "")
            _meta.SetEntityName(medipenSlot.Value, $"{Loc.GetString(medipenComponent.DefaultLabel)} ({entity.Comp.CurrentLabel})");
        else
            _meta.SetEntityName(medipenSlot.Value, Loc.GetString(medipenComponent.DefaultLabel));

        UpdateUiState(entity);
    }

    public void OnMedipenFill(Entity<MedipenRefillerComponent> entity, ref MedipenRefillerFillMedipenMessage args)
    {
        var medipenSlot = _itemSlots.GetItemOrNull(entity.Owner, MedipenSlotName);
        if (!this.IsPowered(entity.Owner, EntityManager) || medipenSlot == null || args.Volume <= 0 ||
            !TryComp<MedipenComponent>(medipenSlot.Value, out var medipen) || medipen.Used)
            return;

        var inputContainer = _itemSlots.GetItemOrNull(entity.Owner, InputSlotName);

        if (inputContainer is null)
            return;

        if (!_solutionContainer.TryGetSolution(medipenSlot.Value, MedipenSolutionName, out var medipenSolutionComp, out var medipenSolution))
            return;

        if (medipenSolution.MaxVolume.Int() <= 0)
            return;

        if (medipenSolution.Volume >= medipenSolution.MaxVolume)
            return;

        if (!_solutionContainer.TryGetFitsInDispenser(inputContainer.Value, out var inputContainerComp, out var inputSolution))
            return;

        if (inputSolution.Volume <= 0)
            return;

        entity.Comp.CurrentVolume = Math.Clamp(args.Volume, 1, medipenSolution.MaxVolume.Int());

        var maxInject = (medipenSolution.MaxVolume - medipenSolution.Volume).Int();
        if (maxInject <= 0)
            return;

        var injectVolume = Math.Clamp(entity.Comp.CurrentVolume, 1, maxInject);

        var split = _solutionContainer.SplitSolution(inputContainerComp.Value, injectVolume);
        if (!_solutionContainer.TryAddSolution(medipenSolutionComp.Value, split))
        {
            _solutionContainer.TryAddSolution(inputContainerComp.Value, split);
            return;
        }

        Dirty(entity);
        _audio.PlayPvs(entity.Comp.FillMedipenSound, entity);
        UpdateUiState(entity);
    }

    public void OnUiOpen(Entity<MedipenRefillerComponent> entity, ref BoundUIOpenedEvent args)
    {
        UpdateUiState(entity);
    }

    public void OnEntityInserted(Entity<MedipenRefillerComponent> entity, ref EntInsertedIntoContainerMessage args)
    {
        if (HasComp<MedipenComponent>(args.Entity) && MetaData(args.Entity).EntityPrototype is { } prototype)
        {
            entity.Comp.PreviewPrototype = prototype.ID;
            Dirty(entity);
        }

        UpdateUiState(entity);
    }

    public void SubscribeUpdateUiState<T>(Entity<MedipenRefillerComponent> entity, ref T args)
    {
        UpdateUiState(entity);
    }

    private void UpdateUiState(Entity<MedipenRefillerComponent> entity)
    {
        var inputSlot = _itemSlots.GetItemOrNull(entity.Owner, InputSlotName);
        var medipenSlot = _itemSlots.GetItemOrNull(entity.Owner, MedipenSlotName);

        var state = new MedipenRefillerBoundUserInterfaceState(BuildInputContainerInfo(inputSlot), BuildMedipenContainerInfo(medipenSlot), entity.Comp.PreviewPrototype);

        _userInterface.SetUiState(entity.Owner, MedipenRefillerUiKey.Key, state);
    }

    private ContainerInfo? BuildInputContainerInfo(EntityUid? container)
    {
        if (container is not { Valid: true })
            return null;

        if (!TryComp(container, out FitsInDispenserComponent? fits) || !_solutionContainer.TryGetSolution(container.Value, fits.Solution, out _, out var solution))
            return null;

        return new ContainerInfo(Name(container.Value), solution.Volume, solution.MaxVolume)
        {
            Reagents = solution.Contents
        };
    }

    private ContainerInfo? BuildMedipenContainerInfo(EntityUid? container)
    {
        if (container is not { Valid: true })
            return null;

        if (!_solutionContainer.TryGetSolution(container.Value, MedipenSolutionName, out _, out var solution))
            return null;

        return new ContainerInfo(Name(container.Value), solution.Volume, solution.MaxVolume)
        {
            Reagents = solution.Contents
        };
    }
    private void ClickSound(Entity<MedipenRefillerComponent> entity)
    {
        _audio.PlayPvs(entity.Comp.ClickSound, entity, AudioParams.Default.WithVolume(-2f));
    }
}
