// SPDX-FileCopyrightText: 2026 Pirate
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Popups;

namespace Content.Shared._Pirate.Bitrunning;

public sealed class PirateGondolaCrateSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateGondolaCrateComponent, PullAttemptEvent>(OnPullAttempt);
    }

    private void OnPullAttempt(Entity<PirateGondolaCrateComponent> ent, ref PullAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        var pullerProto = MetaData(args.PullerUid).EntityPrototype?.ID;
        if (pullerProto is "PirateGondola" or "MobGondola")
            return;

        args.Cancelled = true;
        _popup.PopupPredicted(Loc.GetString("pirate-gondola-crate-immovable"), ent.Owner, args.PullerUid, PopupType.SmallCaution);
    }
}
