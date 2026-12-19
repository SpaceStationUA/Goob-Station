// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.CartridgeLoader;
using Content.Server.Pinpointer;
using Content.Server.Station.Systems;
using Content.Shared._DV.Pager;
using Content.Shared.Access.Components;
using Content.Shared.CartridgeLoader;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.PDA;
using Content.Shared.Popups;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Pager;

[RegisterComponent]
public sealed partial class PagerBellComponent : Component
{
    [DataField]
    public ProtoId<DepartmentPrototype>? Department;

    public TimeSpan NextRing;
    public readonly HashSet<EntityUid> LinkedPdas = new();
}

/// <summary>
/// Delta-V #5799 adapted to existing desk bells. Resolve the current ID on demand so
/// reassignments and late joins don't require rebuilding a network of subscriptions.
/// </summary>
public sealed class PagerBellSystem : EntitySystem
{
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(20);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly NavMapSystem _navMap = default!;
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly CartridgeLoaderSystem _loader = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PagerBellComponent, InteractionSuccessEvent>(OnRing);
        SubscribeLocalEvent<PagerBellComponent, InteractUsingEvent>(OnLink);
        SubscribeLocalEvent<PagerBellComponent, GetVerbsEvent<Verb>>(OnDepartmentVerbs);
        SubscribeLocalEvent<PagerBellComponent, ExaminedEvent>(OnExamine);
    }

    private void OnExamine(Entity<PagerBellComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("pirate-bell-hint"));
        if (_prototypes.Resolve(ent.Comp.Department, out var department))
            args.PushMarkup(Loc.GetString("pirate-bell-department", ("name", Loc.GetString(department.Name))));
    }

    private void OnLink(Entity<PagerBellComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<PdaComponent>(args.Used) || !HasComp<CartridgeLoaderComponent>(args.Used))
            return;

        args.Handled = true;
        var links = ent.Comp.LinkedPdas;
        links.RemoveWhere(uid => !Exists(uid));
        var linked = !links.Remove(args.Used);
        if (linked)
            links.Add(args.Used);

        _popup.PopupEntity(Loc.GetString(linked ? "pirate-bell-linked" : "pirate-bell-unlinked"), ent, args.User);
    }

    private void OnDepartmentVerbs(Entity<PagerBellComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract ||
            !TryComp<PdaComponent>(args.Using, out var pda) ||
            !TryComp<IdCardComponent>(pda.ContainedId, out var card))
            return;

        // Only a member of the configured department can release a bell for reassignment.
        foreach (var id in card.JobDepartments)
        {
            if (id.Id is not ("Cargo" or "Medical" or "Engineering" or "Security" or "Science" or "Service" or "Command") ||
                ent.Comp.Department is { } current && current != id)
                continue;

            var linked = ent.Comp.Department != null;
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString(linked ? "pirate-bell-release" : "pirate-bell-assign",
                    ("name", Loc.GetString(_prototypes.Index(id).Name))),
                Act = () => ent.Comp.Department = linked ? (ProtoId<DepartmentPrototype>?) null : id,
            });
        }
    }

    private void OnRing(Entity<PagerBellComponent> ent, ref InteractionSuccessEvent args)
    {
        var now = _timing.CurTime;
        var grid = Transform(ent).GridUid;
        if (grid == null || ent.Comp.NextRing > now ||
            ent.Comp.Department == null && ent.Comp.LinkedPdas.Count == 0)
            return;

        ent.Comp.NextRing = now + Cooldown;
        var station = _stations.GetOwningStation(grid);
        string? message = null;
        foreach (var uid in ent.Comp.LinkedPdas)
        {
            if (TryComp<CartridgeLoaderComponent>(uid, out var loader))
                Notify(uid, loader, Transform(uid));
        }

        if (ent.Comp.Department is { } department)
        {
            var query = EntityQueryEnumerator<PdaComponent, CartridgeLoaderComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var pda, out var loader, out var transform))
            {
                if (!TryComp<IdCardComponent>(pda.ContainedId, out var card))
                    continue;

                var departments = card.JobDepartments;
                if (departments.Contains(department))
                    Notify(uid, loader, transform);
            }
        }

        if (message != null)
            _popup.PopupEntity(Loc.GetString("pirate-bell-sent"), ent, args.User);

        void Notify(EntityUid uid, CartridgeLoaderComponent loader, TransformComponent transform)
        {
            if (!loader.NotificationsEnabled || !HasComp<ActorComponent>(transform.ParentUid))
                return;

            TryComp<PagerComponent>(uid, out var pager);
            if (pager?.NextPage > now)
                return;

            if (grid != transform.GridUid &&
                (station == null || station != _stations.GetOwningStation(transform.GridUid)))
                return;

            // Rate-limit the recipient as well, even when multiple bells are rung.
            (pager ?? EnsureComp<PagerComponent>(uid)).NextPage = now + Cooldown;
            message ??= Loc.GetString("pirate-bell-call", ("location", _navMap.GetNearestBeaconString(ent.Owner, onlyName: true)));
            _loader.SendNotification(uid, Loc.GetString("pirate-bell-title"), message, loader);
        }
    }
}
