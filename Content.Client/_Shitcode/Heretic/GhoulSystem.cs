// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Shitcode.Heretic.Components;
using Content.Shared.Heretic;
using Content.Shared.StatusIcon.Components;
using Robust.Client.Player;
using Robust.Shared.Prototypes;

namespace Content.Client._Shitcode.Heretic;

public sealed class GhoulSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IPlayerManager _player = default!;

    private EntityQuery<HereticMinionComponent> _minionQuery;

    public override void Initialize()
    {
        base.Initialize();

        _minionQuery = GetEntityQuery<HereticMinionComponent>();
        SubscribeLocalEvent<GetStatusIconsEvent>(OnGetIcons);
    }

    private void OnGetIcons(ref GetStatusIconsEvent args)
    {
        if (_player.LocalEntity is not { } player)
            return;

        if (_minionQuery.TryComp(player, out var minion) && minion.BoundHeretic == args.Uid)
            args.StatusIcons.Add(_prototype.Index(minion.MasterIcon));
        else if (_minionQuery.TryComp(args.Uid, out minion) && minion.BoundHeretic == player)
            args.StatusIcons.Add(_prototype.Index(minion.GhoulIcon));
    }
}
