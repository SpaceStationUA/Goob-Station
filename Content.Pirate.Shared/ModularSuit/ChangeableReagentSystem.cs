// Adapted from wega-team/ss14-wega, ChangeableReagentSystem.
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.ModularSuit;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ChangeableReagentComponent : Component
{
    [DataField(required: true)]
    public List<ProtoId<ReagentPrototype>> Reagents = new();

    [DataField, AutoNetworkedField]
    public int CurrentReagent = -1;
}

public sealed partial class ChangeableReagentSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private TimeSpan _nextRefill;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ChangeableReagentComponent, UseInHandEvent>(OnUse, before: [typeof(InjectorSystem)]);
        SubscribeLocalEvent<ChangeableReagentComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<ChangeableReagentComponent, ExaminedEvent>(OnExamined);
    }

    private void OnExamined(Entity<ChangeableReagentComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(SelectionMessage(ent.Comp));
    }

    private void OnGetVerbs(Entity<ChangeableReagentComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract)
            return;

        var user = args.User;
        var category = new VerbCategory("modsuit-hypo-select", null);
        for (var i = -1; i < ent.Comp.Reagents.Count; i++)
        {
            var index = i;
            args.Verbs.Add(new Verb
            {
                Category = category,
                Text = ReagentName(ent.Comp, index),
                Disabled = ent.Comp.CurrentReagent == index,
                Act = () => Select(ent, user, index),
            });
        }
    }

    private void OnUse(Entity<ChangeableReagentComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var next = ent.Comp.CurrentReagent + 1;
        Select(ent, args.User, next == ent.Comp.Reagents.Count ? -1 : next);
    }

    private void Select(Entity<ChangeableReagentComponent> ent, EntityUid user, int index)
    {
        ent.Comp.CurrentReagent = index;
        Dirty(ent);
        _popup.PopupPredicted(SelectionMessage(ent.Comp), ent, user);
    }

    private string ReagentName(ChangeableReagentComponent component, int index)
        => index < 0 ? Loc.GetString("modsuit-hypo-off") : _prototypes.Index(component.Reagents[index]).LocalizedName;

    private string SelectionMessage(ChangeableReagentComponent component)
        => Loc.GetString("modsuit-hypo-selected", ("reagent", ReagentName(component, component.CurrentReagent)));

    public override void Update(float frameTime)
    {
        if (_net.IsClient || _timing.CurTime < _nextRefill)
            return;

        _nextRefill = _timing.CurTime + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<ChangeableReagentComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.CurrentReagent < 0 || component.CurrentReagent >= component.Reagents.Count
                || !_hands.IsHolding(Transform(uid).ParentUid, uid)
                || !_solutions.TryGetSolution(uid, "hypospray", out var solution, out var contents)
                || contents.AvailableVolume <= 0)
                continue;

            _solutions.TryAddReagent(solution.Value, component.Reagents[component.CurrentReagent].Id, 1);
        }
    }
}
