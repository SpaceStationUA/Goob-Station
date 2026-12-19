// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server.Administration.Logs;
using Content.Server.Popups;
using Content.Shared._Pirate.Cargo.TamperSeal.Components;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage.Components;

namespace Content.Server._Pirate.AntagTricks;

[RegisterComponent]
public sealed partial class CounterfeitSealComponent : Component;

public sealed class CounterfeitSealSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CounterfeitSealComponent, AfterInteractEvent>(OnApply);
        SubscribeLocalEvent<TamperSealComponent, StorageAfterOpenEvent>(OnOpen);
    }

    private void OnApply(Entity<CounterfeitSealComponent> item, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target ||
            TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) ||
            !_hands.IsHolding(args.User, item))
            return;

        args.Handled = true;
        if (!TryComp<EntityStorageComponent>(target, out var crate) || crate.Open ||
            !TryComp<TamperSealComponent>(target, out var seal) || seal.AppearsSealed ||
            seal.OrderId is not { } order)
        {
            _popup.PopupEntity(Loc.GetString("pirate-seal-invalid"), item, args.User);
            return;
        }

        seal.CounterfeitOrderId = order == int.MaxValue ? 1 : order + 1;
        Dirty(target, seal);
        _log.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.User):user} put a counterfeit seal on {ToPrettyString(target):target}, order {order}.");
        QueueDel(item);
    }

    private void OnOpen(Entity<TamperSealComponent> crate, ref StorageAfterOpenEvent args)
    {
        if (crate.Comp.CounterfeitOrderId == null)
            return;

        crate.Comp.CounterfeitOrderId = null;
        Dirty(crate);
    }
}
