using Content.Goobstation.Common.CCVar;
using Content.Goobstation.Shared.Contraband;
using Content.Goobstation.Shared.Security.ContrabandIcons.Components;
using Content.Shared._Pirate.Contraband;
using Content.Shared.Access.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.PDA;
using Robust.Shared.Containers;
using Content.Shared.Contraband;
using Content.Shared.Polymorph.Components;
using Robust.Shared.Network;
using Content.Shared.Hands;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Strip.Components;
using Robust.Shared.Configuration;

namespace Content.Goobstation.Shared.Security.ContrabandIcons;

/// <summary>
/// This handles...
/// </summary>
public abstract partial class SharedContrabandIconsSystem : EntitySystem
{
    [Dependency] private SharedContrabandDetectorSystem _detectorSystem = default!;
    [Dependency] private IConfigurationManager _configuration = default!;
    // Pirate: coalesce inventory changes and scan only outward-facing slots and hands.
    [Dependency] private readonly INetManager _net = default!;
    private readonly HashSet<EntityUid> _pending = new();
    private const SlotFlags VisibleSlots = SlotFlags.HEAD | SlotFlags.MASK | SlotFlags.OUTERCLOTHING
        | SlotFlags.BACK | SlotFlags.BELT | SlotFlags.SUITSTORAGE | SlotFlags.FEET | SlotFlags.GLOVES | SlotFlags.NECK;
    private bool _isEnabled;

    public override void Initialize()
    {
        base.Initialize();
        // Pirate
        Subs.SubscribeWithRelay<ShowContrabandIconsComponent, GetContrabandDetailsEvent>(OnDetails);
        Subs.CVar(_configuration, GoobCVars.ContrabandIconsEnabled, SetEnabled, true);
        if (_net.IsClient)
            return;

        SubscribeLocalEvent<VisibleContrabandComponent, DidEquipEvent>((uid, _, _) => _pending.Add(uid));
        SubscribeLocalEvent<VisibleContrabandComponent, DidUnequipEvent>((uid, _, _) => _pending.Add(uid));
        SubscribeLocalEvent<VisibleContrabandComponent, DidEquipHandEvent>((uid, _, _) => _pending.Add(uid));
        SubscribeLocalEvent<VisibleContrabandComponent, DidUnequipHandEvent>((uid, _, _) => _pending.Add(uid));
        SubscribeLocalEvent<IdCardComponent, HandSelectedEvent>((_, _, ev) => QueueScan(ev.User));
        SubscribeLocalEvent<IdCardComponent, HandDeselectedEvent>((_, _, ev) => QueueScan(ev.User));
        SubscribeLocalEvent<PdaComponent, HandSelectedEvent>((_, _, ev) => QueueScan(ev.User));
        SubscribeLocalEvent<PdaComponent, HandDeselectedEvent>((_, _, ev) => QueueScan(ev.User));
        SubscribeLocalEvent<IdCardComponent, EntGotInsertedIntoContainerMessage>((_, _, ev) => OnIdChanged(ev.Container.Owner));
        SubscribeLocalEvent<IdCardComponent, EntGotRemovedFromContainerMessage>((_, _, ev) => OnIdChanged(ev.Container.Owner));
        SubscribeLocalEvent<ChameleonDisguisedComponent, ComponentStartup>((uid, _, _) => QueueScan(uid));
        SubscribeLocalEvent<ChameleonDisguisedComponent, ComponentShutdown>((uid, _, _) => QueueScan(uid));
    }

    private void OnIdChanged(EntityUid holder)
    {
        if (HasComp<PdaComponent>(holder))
            QueueScan(Transform(holder).ParentUid);
    }

    private bool IsDisguised(EntityUid item) =>
        HasComp<ChameleonClothingComponent>(item) || HasComp<ChameleonDisguiseComponent>(item);

    private void OnDetails(Entity<ShowContrabandIconsComponent> ent, ref GetContrabandDetailsEvent args)
    {
        if (_isEnabled && args.Item is { } item && !IsDisguised(item) && _detectorSystem.IsContraband(item))
            args.CanShowContraband = args.Detector = true;
    }

    private void SetEnabled(bool enabled)
    {
        _isEnabled = enabled;
        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<VisibleContrabandComponent>();
        while (query.MoveNext(out var uid, out _))
            _pending.Add(uid);
    }

    protected void QueueScan(EntityUid uid) => _pending.Add(uid);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        foreach (var uid in _pending)
        {
            if (!TryComp<VisibleContrabandComponent>(uid, out var visible))
                continue;

            var icon = GetGrade(uid) switch
            {
                DetectorGrade.Minor => "ContrabandIconMinor",
                DetectorGrade.Restricted => "ContrabandIconContraband",
                DetectorGrade.Dangerous => "ContrabandIconDangerous",
                _ => "ContrabandIconNone",
            };
            if (visible.StatusIcon.Id == icon)
                continue;

            visible.StatusIcon = icon;
            Dirty(uid, visible);
        }
        _pending.Clear();
    }

    public DetectorGrade GetGrade(EntityUid wearer)
    {
        if (!_isEnabled || HasComp<ThievingComponent>(wearer) || HasComp<ChameleonDisguisedComponent>(wearer))
            return DetectorGrade.None;

        var grade = DetectorGrade.None;
        foreach (var item in _detectorSystem.FindContraband(wearer, false, VisibleSlots))
        {
            if (item == wearer || IsDisguised(item))
                continue;
            var next = DetectorGrades.Grade(Comp<ContrabandComponent>(item).Severity);
            if (next > grade)
                grade = next;
        }
        return grade;
    }
}
