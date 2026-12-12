// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Emag.Components;
using Content.Shared.Popups;
using Content.Shared.UserInterface;

namespace Content.Shared._Pirate.Access.Systems;

public sealed class EmaggableUiAccessSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<EmaggableUiAccessComponent, ActivatableUIOpenAttemptEvent>(OnUiOpenAttempt);
    }

    private void OnUiOpenAttempt(Entity<EmaggableUiAccessComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || HasComp<EmaggedComponent>(ent) || _access.IsAllowed(args.User, ent))
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString(ent.Comp.PopupMessage), ent, args.User);
    }
}
